"""Check a bounded Windows MP3 probe against the source and actual read lengths."""

import argparse
import json
from pathlib import Path


TAIL_PATHS = ("tail.mp3", "tails.zip/tail.mp3")
CONTROL_PATHS = ("whole.mp3", "tagged.mp3", "tails.zip/whole.mp3", "tails.zip/tagged.mp3")


def by_path(rows):
    indexed = {}
    for row in rows:
        path = row["path"]
        if path in indexed:
            raise ValueError(f"Duplicate MP3 evidence row: {path}")
        indexed[path] = row
    return indexed


def check(original, repaired, *, tail_only=False):
    source_rows = by_path(original)
    rows = by_path(repaired["rows"])
    required = TAIL_PATHS if tail_only else TAIL_PATHS + CONTROL_PATHS
    if not all(path in source_rows for path in TAIL_PATHS):
        raise ValueError("Both original MP3 tail rows are required")
    if not all(path in rows for path in required):
        raise ValueError("Candidate evidence is missing an MP3 tail or required control")
    issues = []
    for path in TAIL_PATHS:
        source = source_rows[path]
        if not (source["opened"] and source["end"] == "end" and 0 < source["frames"] < source["declared"]):
            raise ValueError(f"Original sample did not witness a truncated MP3 playback: {path}")
        actual = rows[path]
        expected = (True, source["declared"], source["frames"], "end", True)
        observed = (actual["accepted"], (actual["Transport"] or {}).get("Length"), actual["frames"],
                    actual["final"], actual["reopened"])
        if observed != expected:
            issues.append({"path": path, "expected": expected, "observed": observed})
    if not tail_only:
        for path in CONTROL_PATHS:
            control = rows[path]
            original_tail = "tails.zip/tail.mp3" if path.startswith("tails.zip/") else "tail.mp3"
            expected = source_rows[original_tail]["declared"]
            if (not control["accepted"] or control["frames"] != expected
                    or (control["Transport"] or {}).get("Length") != expected or control["final"] != "end"
                    or not control["reopened"]):
                issues.append({"path": path, "expected_frames": expected, "observed": control})
    return issues


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("original", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--tail-only", action="store_true", help="Use the historical red run without whole-file controls.")
    args = parser.parse_args()
    source = [json.loads(row) for row in args.original.read_bytes().splitlines()]
    candidate = json.loads(args.candidate.read_bytes())
    differences = check(source, candidate, tail_only=args.tail_only)
    print(json.dumps(differences, indent=2))
    raise SystemExit(bool(differences))
