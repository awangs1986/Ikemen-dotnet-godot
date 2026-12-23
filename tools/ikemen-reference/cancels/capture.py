"""Capture command completion, pre-script state and ordered hits from the pinned engine."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from cases import CASES, REF, prepare


def read(value):
    return json.loads(value, parse_int=lambda token: -0.0 if token == "-0" else int(token))


def record(build, game, source, trace):
    proc = subprocess.run([sys.executable, REF / "reference.py", "record", "--build", build, "--fixture", game,
                           "--input", source, "--output", trace], text=True, capture_output=True, timeout=60)
    if proc.returncode:
        raise RuntimeError((proc.stdout + proc.stderr)[-2400:])
    result = read(trace.read_bytes())
    starts, memory, contacts = {}, {}, {}
    for line in proc.stdout.splitlines():
        tag, _, body = line.partition(" ")
        if tag not in ("CANCEL21", "HIT18_PLAYER", "HIT18_CONTACT"):
            continue
        item = read(body)
        tick = item.pop("tick")
        if tag == "CANCEL21":
            starts[tick] = item["players"]
        else:
            (memory if tag == "HIT18_PLAYER" else contacts).setdefault(tick, []).append(item)
    for row in result["frames"]:
        tick = row["tick"]
        row["script_start"] = starts[tick]
        row["hit_memory"], row["contacts"] = memory[tick], contacts.get(tick, [])
    return result


def case_run(build, case):
    with tempfile.TemporaryDirectory() as work:
        base = Path(work)
        tape = prepare(base / "game", case)
        source = base / "input.json"
        source.write_bytes((json.dumps(tape) + "\n").encode())
        return tape, record(build, base / "game", source, base / "trace.json")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--jobs", type=int, default=2)
    parser.add_argument("--case", choices=[case.name for case in CASES], action="append")
    args = parser.parse_args()
    selected = [case for case in CASES if not args.case or case.name in args.case]
    with ThreadPoolExecutor(max_workers=args.jobs) as pool, args.output.open("x", encoding="utf-8", newline="\n") as out:
        for case, (tape, recorded) in zip(selected, pool.map(lambda case: case_run(args.build.resolve(), case), selected)):
            out.write(json.dumps({"case": case.name, "provenance": recorded["provenance"], "tape": tape}, separators=(",", ":")) + "\n")
            for frame in recorded["frames"]:
                out.write(json.dumps({"frame": frame}, separators=(",", ":")) + "\n")
