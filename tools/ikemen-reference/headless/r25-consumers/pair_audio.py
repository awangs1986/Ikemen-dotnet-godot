"""Read the original active-voice captures and bind the state clone source excerpt."""
from hashlib import sha256
from pathlib import Path
import json
import os
import re
import shutil
import sys

from audio_matrix import CASES
from audio_witness import candidate_rows, compare_controls, need, original_rows

ROOT = Path(__file__).resolve().parent
OUT = ROOT / "evidence"


def load(path, expected):
    need(path.is_file() and path.resolve(strict=True) == path, f"Unavailable evidence {path}")
    data = path.read_bytes()
    need(sha256(data).hexdigest() == expected, f"Digest mismatch {path}")
    return data


def write(path, value):
    with path.open("x", encoding="utf8", newline="\n") as stream:
        json.dump(value, stream, indent=2, allow_nan=False)
        stream.write("\n")


def source_excerpt(pins):
    prep = ROOT.parent / "goprep01"
    inventory = json.loads(load(prep / "source.json", pins["source_manifest"]))
    records = {}
    patterns = {"state_clone.go": r"func .*\b(?:FightScreen|FightScreenAction)\b.*\bClone\(|\b(?:actions|messages)\b",
                "bytecode.go": r"case modifySnd_freqmul:|\bfreqmul = Max\(0\.01",
                "sound.go": r"func \(s \*SoundChannel\) SetFreqMul|freqmul == 0|func .*\bSetFreqMul"}
    for key, pattern in patterns.items():
        row, = [row for row in inventory if row["path"].replace("\\", "/").endswith("/src/" + key)]
        lines = load(prep / row["path"], row["sha256"]).decode("utf-8-sig").splitlines()
        selected = set()
        for index, line in enumerate(lines):
            if re.search(pattern, line):
                selected.update(range(max(0, index - 5), min(len(lines), index + 8)))
        records[key] = dict(path=row["path"], sha256=row["sha256"], lines=[[i + 1, lines[i]] for i in sorted(selected)])
    write(OUT / "source.json", records)


def capture(base, case, summary, original):
    data = summary["cases"][case]
    off = summary["cases"][case + "-off"]
    folder = base / case
    need(data["status"] == off["status"] == "captured", "Missing switched audio evidence")
    process = json.loads(load(folder / "console.process.json", data["console.process.json"]["sha256"]))
    need(process == data["process"] and process["exit"] == process["session_id"] == 0
         and process["after_exit"]["active"] == 0 and process["job_closed"], "Audio process identity")
    a = load(folder / "trace.json", data["trace_sha256"])
    b = load(base / (case + "-off") / "trace.json", off["trace_sha256"])
    need(a == b and json.loads(a)["completion"] == "complete", "Observation changed the primary trace")
    need(data["initial_sha256"] == off["initial_sha256"] and data["scenario_sha256"] == off["scenario_sha256"],
         "Changed scenario between audio runs")
    if original:
        raw = load(folder / "phases.json", data["phases_sha256"])
        return original_rows(json.loads(raw))
    raw = load(folder / "phases.jsonl", data["phases_sha256"])
    return candidate_rows([json.loads(line) for line in raw.splitlines()])


def main():
    pins = json.loads((ROOT / "approved.json").read_bytes())
    need(ROOT == Path.cwd() == Path(os.environ["PI_JOB_ROOT"]) and sys.platform == "win32"
         and ROOT.name == pins["job"] and shutil.disk_usage(ROOT).free >= 40 * 1024**3, "Wrong audio pairing root")
    OUT.mkdir()
    report = dict(verdict="incomplete", pins=pins, checks={})
    try:
        source_excerpt(pins)
        for side, original in (("go", True), ("gd", False)):
            base = ROOT.parent / pins[side + "_job"] / "evidence"
            summary = json.loads(load(base / "summary.json", pins[side]))
            if original:
                need(summary["runtime"]["ikemen-r25consumeaudio-cpu.exe"] == pins["exe"], "Wrong original audio runtime")
            else:
                need(summary["candidate"]["managed"]["Ikemen.Core.dll"]["sha256"] == pins["core"]
                     and summary["candidate"]["installation"]["sha256"] == pins["installation"], "Wrong candidate audio runtime")
            cases = [capture(base, case, summary, original) for case in CASES]
            write(OUT / (side + ".json"), dict(zip(CASES, cases, strict=True)))
            report["checks"][side] = compare_controls(*cases)
        report["verdict"] = "paired-scope-pass" if all(x["passed"] for x in report["checks"].values()) else "difference"
        return int(report["verdict"] != "paired-scope-pass")
    except (OSError, KeyError, ValueError, TypeError) as exc:
        report["failure"] = f"{type(exc).__name__}: {exc}"
        return 2
    finally:
        write(OUT / "summary.json", report)
        print(report["verdict"], report.get("failure"), flush=True)


if __name__ == "__main__":
    sys.exit(main())
