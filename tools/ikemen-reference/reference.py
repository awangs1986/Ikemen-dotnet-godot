#!/usr/bin/env python3
"""Build, run and compare a reference fixture against pinned Ikemen GO."""

import argparse
from decimal import Decimal, InvalidOperation
from fractions import Fraction
import hashlib
from itertools import zip_longest
import json
import math
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
from urllib.request import urlopen


ROOT = Path(__file__).resolve().parent
REVISION = "81c6da71d689625e20db79586815b695da00dd6d"
ARCHIVE_URL = f"https://codeload.github.com/ikemen-engine/Ikemen-GO/tar.gz/{REVISION}"
ARCHIVE_SHA256 = "e1afd0b6923f0579ec06c5e81855dfa8e4b45e32f23ccbfb131d02767852d77a"
SCHEMA = 1
MISSING = object()


def sha256(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def read_json(path, **options):
    with path.open(encoding="utf-8") as stream:
        return json.load(stream, **options)


def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, allow_nan=False) + "\n", encoding="utf-8")


def location(value):
    return {"missing": True} if value is MISSING else value


def first_change(before, after, field):
    if type(before) is type(after) and isinstance(before, dict):
        for key in sorted(before.keys() | after.keys()):
            name = f"{field}.{key}" if field else key
            difference = first_change(before.get(key, MISSING), after.get(key, MISSING), name)
            if difference:
                return difference
    elif type(before) is type(after) and isinstance(before, list):
        for index, (a, b) in enumerate(zip_longest(before, after, fillvalue=MISSING)):
            difference = first_change(a, b, f"{field}[{index}]")
            if difference:
                return difference
    elif (type(before) is not type(after) or before != after
          or isinstance(before, float) and math.copysign(1, before) != math.copysign(1, after)):
        return {"field": field, "reference": location(before), "candidate": location(after)}
    return None


class NumberToken(str):
    """An unrounded JSON number, distinct from a JSON string."""


def binary32(token):
    # Convert the decimal written by either engine directly to an IEEE-754
    # significand. A binary64 intermediate can double-round an exact midpoint.
    if type(token) is int and abs(token) <= 1 << 24:
        return float(token)
    value = Decimal(token)
    if not value.is_finite():
        raise ValueError("non-finite binary32")
    magnitude = value.copy_abs()
    if magnitude.is_zero() or magnitude.adjusted() < -46:
        return -0.0 if value.is_signed() else 0.0
    if magnitude.adjusted() > 38:
        raise ValueError("binary32 overflow")
    n, d = magnitude.as_integer_ratio()
    exponent = n.bit_length() - d.bit_length()
    if (n << max(0, -exponent)) < (d << max(0, exponent)):
        exponent -= 1
    # Subnormals share the 2^-149 spacing of the smallest normal number.
    exponent = max(-126, exponent)
    shift = 23 - exponent
    significand = round(Fraction(n << max(0, shift), d << max(0, -shift)))
    bits = ((exponent + 126) << 23) + significand
    if bits >= 0x7f800000:
        raise ValueError("binary32 overflow")
    if value.is_signed():
        bits |= 0x80000000
    return struct.unpack(">f", bits.to_bytes(4, "big"))[0]


def normalize_trace_value(value, path=()):
    if isinstance(value, dict):
        return {k: normalize_trace_value(v, (*path, k)) for k, v in value.items()}
    if isinstance(value, list):
        return [normalize_trace_value(v, (*path, i)) for i, v in enumerate(value)]
    if type(value) is not int and not isinstance(value, NumberToken):
        return value
    player_field = len(path) >= 3 and path[0] == "players" and type(path[1]) is int
    try:
        if player_field and (path[2:] == ("facing",) or
                             len(path) == 4 and path[2] == "position" and type(path[3]) is int):
            return binary32(value)
        if type(value) is int or value == "-0":
            return int(value)
        number = float(value)
        if not math.isfinite(number):
            raise ValueError("non-finite JSON number")
        return number
    except (InvalidOperation, ValueError, OverflowError) as exc:
        location = "".join(f"[{part}]" if type(part) is int else f".{part}" for part in path)
        raise ValueError(f"{location.lstrip('.')}: {exc}") from exc


def load_trace(path):
    trace = read_json(path, parse_int=lambda s: NumberToken(s) if s == "-0" else int(s),
                      parse_float=NumberToken, parse_constant=NumberToken)
    if not isinstance(trace, dict) or type(trace.get("schema")) is not int or trace["schema"] != SCHEMA:
        raise ValueError(f"{path} is not a schema {SCHEMA} trace")
    frames = trace.get("frames")
    if not isinstance(frames, list) or not frames:
        raise ValueError(f"{path} has no frames")
    for index, raw in enumerate(frames):
        try:
            row = normalize_trace_value(raw)
        except ValueError as exc:
            raise ValueError(f"{path}: frame {index} {exc}") from exc
        if not isinstance(row, dict) or type(row.get("frame")) is not int or row["frame"] != index or "input" not in row:
            raise ValueError(f"{path} has an invalid frame at index {index}")
        frames[index] = row
    return frames


def check_tick_span(path, frames, first, last):
    for index, row in enumerate(frames):
        expected = first + index
        if expected > last:
            raise ValueError(f"{path}: frame {index}: unexpected tick {row.get('tick')!r} after tick {last}")
        tick = row.get("tick")
        if type(tick) is not int or tick != expected:
            raise ValueError(f"{path}: frame {index}: expected tick {expected}, got {tick!r}")
    if first + len(frames) <= last:
        raise ValueError(f"{path}: capture ended at frame {len(frames) - 1}; missing tick {first + len(frames)}")


def compare(args):
    paths = (args.reference, args.candidate)
    traces = [load_trace(path) for path in paths]
    if args.require_tick_span is not None:
        first, last = args.require_tick_span
        if first > last:
            raise ValueError("--require-tick-span expects FIRST <= LAST")
        for path, frames in zip(paths, traces):
            check_tick_span(path, frames, first, last)
    first_input = first_state = None
    for frame, (reference, candidate) in enumerate(zip_longest(
        *traces, fillvalue=MISSING,
    )):
        if not first_input:
            difference = first_change(
                reference.get("input") if reference is not MISSING else MISSING,
                candidate.get("input") if candidate is not MISSING else MISSING,
                "input",
            )
            if difference:
                first_input = {"frame": frame, **difference}
        if not first_state:
            before = {k: v for k, v in reference.items() if k != "input"} if reference is not MISSING else MISSING
            after = {k: v for k, v in candidate.items() if k != "input"} if candidate is not MISSING else MISSING
            difference = first_change(before, after, "frame")
            if difference:
                difference["field"] = difference["field"].removeprefix("frame.")
                first_state = {"frame": frame, **difference}
        if first_input and first_state:
            break
    print(json.dumps({
        "first_input_difference": first_input,
        "first_state_difference": first_state,
    }, indent=2, allow_nan=False))
    return int(first_input is not None or first_state is not None)


def build(args):
    destination = args.output.resolve()
    if destination.exists():
        raise ValueError(f"build destination already exists: {destination}")
    destination.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".ikemen-reference-", dir=destination.parent) as temporary:
        work = Path(temporary)
        archive = args.archive or work / "upstream.tar.gz"
        if args.archive is None:
            with urlopen(ARCHIVE_URL, timeout=60) as response, archive.open("wb") as output:
                shutil.copyfileobj(response, output)
        digest = sha256(archive)
        if digest != ARCHIVE_SHA256:
            raise ValueError(f"upstream archive SHA-256 mismatch: {digest}")
        with tarfile.open(archive, "r:gz") as source:
            source.extractall(work, filter="data")
        upstream = work / f"Ikemen-GO-{REVISION}"
        with (ROOT / "observer.patch").open("rb") as patch:
            subprocess.run(["patch", "--batch", "--forward", "-p1"], cwd=upstream, stdin=patch, check=True)
        shutil.copyfile(ROOT / "observer.go", upstream / "src" / "reference_observer.go")

        result = work / "result"
        result.mkdir()
        binary = "reference_ikemen.exe" if os.name == "nt" else "reference_ikemen"
        env = os.environ.copy()
        env["GOEXPERIMENT"] = "arenas"
        version = subprocess.check_output([args.go, "version"], text=True).strip()
        subprocess.run(
            [args.go, "build", "-trimpath", "-o", str(result / binary), "./src"],
            cwd=upstream, env=env, check=True,
        )
        for name in ("data", "external", "font"):
            shutil.copytree(upstream / name, result / name)
        shutil.copyfile(upstream / "LICENCE.txt", result / "LICENSE-IKEMEN.txt")
        write_json(result / "build.json", {
            "upstream_commit": REVISION,
            "source_sha256": digest,
            "observer_patch_sha256": sha256(ROOT / "observer.patch"),
            "observer_shim_sha256": sha256(ROOT / "observer.go"),
            "observer_features": ["analog_axes", "debug_clipboard"],
            "go": version,
            "binary": binary,
            "binary_sha256": sha256(result / binary),
        })
        result.rename(destination)
    return 0


def record(args):
    directory = args.build.resolve()
    build_info = read_json(directory / "build.json")
    binary = directory / build_info["binary"]
    if build_info["upstream_commit"] != REVISION or sha256(binary) != build_info["binary_sha256"]:
        raise ValueError("build metadata does not match the pinned reference executable")
    fixture = args.fixture.resolve()
    tape = args.input.resolve()
    input_frames = read_json(tape)["inputs"]
    with tempfile.TemporaryDirectory(prefix="ikemen-reference-run-") as temporary:
        work = Path(temporary)
        for name in ("data", "external", "font"):
            shutil.copytree(directory / name, work / name)
        shutil.copytree(fixture, work, dirs_exist_ok=True)
        trace_path = work / "trace.json"
        env = os.environ.copy()
        env.setdefault("SDL_AUDIODRIVER", "dummy")
        env["IKEMEN_REFERENCE_INPUT"] = str(tape)
        env["IKEMEN_REFERENCE_OUTPUT"] = str(trace_path)
        subprocess.run(
            [str(binary), "-config", "reference/config.ini"],
            cwd=work, env=env, timeout=30, check=True,
        )
        if not trace_path.is_file():
            error_file = work / "save" / "logs" / "ikemen.log"
            detail = error_file.read_text(errors="replace")[-2000:] if error_file.is_file() else ""
            raise ValueError(f"upstream exited without a trace. {detail}")
        frames = load_trace(trace_path)
        if [frame["input"] for frame in frames] != input_frames:
            raise ValueError("sampled replay inputs do not match the input tape")
        # Go serializes a negative-zero float32 as the integer token -0.
        # Keep its sign when adding provenance and pretty-printing the capture.
        report = read_json(trace_path, parse_int=lambda token: -0.0 if token == "-0" else int(token))
        report["provenance"] = {
            **build_info,
            "input_sha256": sha256(tape),
            "fixture_files": {
                str(path.relative_to(fixture).as_posix()): sha256(path)
                for path in sorted(fixture.rglob("*")) if path.is_file()
            },
            "tick_boundary": "end of System.action on an engine tick, after globalTick and xScreenBound",
            "coordinate_system": "character-local x/y/z in the 320x240 fixture",
            "logic_hz": 60,
        }
        args.output.parent.mkdir(parents=True, exist_ok=True)
        write_json(args.output, report)
    return 0


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="command", required=True)
    compare_parser = commands.add_parser("compare", help="report the first input and state differences")
    compare_parser.add_argument("reference", type=Path)
    compare_parser.add_argument("candidate", type=Path)
    compare_parser.add_argument("--require-tick-span", type=int, nargs=2, metavar=("FIRST", "LAST"),
                                help="require both traces to cover this inclusive range of engine ticks")
    compare_parser.set_defaults(handler=compare)
    build_parser = commands.add_parser("build", help="compile the pinned Go engine with the observation shim")
    build_parser.add_argument("--output", type=Path, required=True)
    build_parser.add_argument("--archive", type=Path, help="optional local copy of the pinned source archive")
    build_parser.add_argument("--go", default="go", help="path to the Go executable")
    build_parser.set_defaults(handler=build)
    record_parser = commands.add_parser("record", help="run an input tape through Ikemen GO and record its frames")
    record_parser.add_argument("--build", type=Path, required=True)
    record_parser.add_argument("--input", type=Path, required=True)
    record_parser.add_argument("--output", type=Path, required=True)
    record_parser.add_argument("--fixture", type=Path, default=ROOT / "fixture")
    record_parser.set_defaults(handler=record)
    args = parser.parse_args()
    try:
        return args.handler(args)
    except (OSError, ValueError, subprocess.SubprocessError) as exc:
        parser.exit(2, f"{parser.prog}: {exc}\n")


if __name__ == "__main__":
    sys.exit(main())
