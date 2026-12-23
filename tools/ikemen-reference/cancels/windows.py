"""Prepare native Windows inputs or compare downloaded Windows output with the original Go frames."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import shutil
import zipfile

from verify import cases, hits, metrics, observed, read_reference


def prepare(directory, keyboard):
    directory.mkdir(parents=True, exist_ok=False)
    for case in cases.CASES:
        target = directory / case.name
        target.mkdir()
        tape = cases.prepare(target / "game", case)
        (target / "input.json").write_bytes((json.dumps(tape) + "\n").encode())
    (directory / "manifest.json").write_text(json.dumps({"cases": [c.name for c in cases.CASES]}))
    shutil.copyfile(keyboard, directory / "keyboard.replay.json")


def validate(result, keyboard, evidence, export, source):
    evidence.mkdir(parents=True, exist_ok=False)
    original = read_reference()
    fingerprints = hits.read(result / "native-fixture-hashes.json")
    windows = hits.read(result / "processes.json")
    if not windows["os_64bit"] or windows["pe_machine"] != "0x8664" or len(windows["runs"]) != len(cases.CASES)+2:
        raise ValueError("Expected a native AMD64 Windows export and all runs")
    if any(run["exit_code"] or run["process_machine"] != 0 or run["native_machine"] != 0x8664 for run in windows["runs"]):
        raise ValueError("A game process did not complete as a native x64 Windows process")
    with zipfile.ZipFile(export) as archive:
        exe = archive.read("HitConfirm.exe")
    if hashlib.sha256(exe).hexdigest() != windows["exe_sha256"]:
        raise ValueError("Executed file does not match the shipped Windows executable")
    actual = []
    matrix = []
    for case in cases.CASES:
        provenance = original[case.name]["provenance"]
        if fingerprints[case.name] != {"files": provenance["fixture_files"], "tape": provenance["input_sha256"]}:
            raise ValueError(f"{case.name}: native fixture or tape differs from original")
        base = hits.read(result / f"{case.name}.json")["frames"]
        extra = hits.read(result / f"{case.name}-detail.json")
        frames = [observed(row, detail) for row, detail in zip(base, extra, strict=True)]
        hits.compare(original[case.name]["frames"], frames, case.name)
        matrix.append(metrics(case, frames))
        actual.extend(json.dumps({"case": case.name, **row}, separators=(",", ":")) + "\n" for row in frames)
    if (result / "embedded-gpu.json").read_bytes() != (result / "hit-8.json").read_bytes() or (
            result / "embedded-gpu-detail.json").read_bytes() != (result / "hit-8-detail.json").read_bytes():
        raise ValueError("Default rendered scene and external hit-8 fixture differ")
    live = [json.loads(line, parse_int=lambda t: -0.0 if t == "-0" else int(t))
            for line in (keyboard / "keyboard-frames.jsonl").read_bytes().splitlines()]
    base = hits.read(result / "keyboard-replay.json")["frames"]
    extra = hits.read(result / "keyboard-replay-detail.json")
    fresh = [observed(row, detail) for row, detail in zip(base, extra, strict=True)]
    hits.compare(live, fresh, "native keyboard replay")
    data = evidence / "native-frames.jsonl.gz"
    data.write_bytes(gzip.compress("".join(actual).encode(), mtime=0))
    frozen_inputs = evidence / "native-inputs.json.gz"
    frozen_inputs.write_bytes(gzip.compress((result / "native-fixture-hashes.json").read_bytes(), mtime=0))
    for name in ("processes.json", "embedded-gpu.log", "special-frame.png"):
        shutil.copyfile(result / name, evidence / name)
    report = {"source_commit": source, "export_sha256": hits.digest(export), "exe_sha256": windows["exe_sha256"],
              "platform": windows["os"], "pe_machine": windows["pe_machine"], "original_sha256": hits.digest(cases.HERE / "original.jsonl"),
              "native_input_fingerprints": frozen_inputs.name, "native_input_fingerprints_sha256": hits.digest(frozen_inputs),
              "native_frames_sha256": hits.digest(data), "native_evidence": data.name, "embedded_gpu_case": "hit-8",
              "gpu_log": "embedded-gpu.log", "gpu_frame": "special-frame.png", "keyboard_replay_frames": len(fresh),
              "keyboard_replay_sha256": hits.digest(keyboard / "keyboard.replay.json"), "cases": matrix}
    (evidence / "native-windows.json").write_text(json.dumps(report, indent=2) + "\n")


if __name__ == "__main__":
    args = argparse.ArgumentParser(description=__doc__)
    subs = args.add_subparsers(dest="mode", required=True)
    prep = subs.add_parser("prepare")
    prep.add_argument("--output", type=Path, required=True)
    prep.add_argument("--replay", type=Path, required=True)
    check = subs.add_parser("validate")
    for name in ("results", "keyboard", "evidence", "export"):
        check.add_argument("--" + name, type=Path, required=True)
    check.add_argument("--source", required=True)
    a = args.parse_args()
    if a.mode == "prepare":
        prepare(a.output, a.replay)
    else:
        validate(a.results, a.keyboard, a.evidence, a.export, a.source)
