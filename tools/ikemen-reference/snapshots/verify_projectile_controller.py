"""Compare T54 Go and C# projectile observations at the same character-controller phase."""

import argparse
import hashlib
import json
import re
from pathlib import Path

SHOT = re.compile(r"^SHOT tick=(\d+) id0=(\d+) id56=(\d+) id77=(\d+) x=(-?\d+)$", re.M)
BRANCHES = ("a", "b", "aRepeat")


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def compare(reference, candidate):
    results = {}
    for name in BRANCHES:
        archived = reference["freshGoRuns"][name]
        path = candidate / f"{name}.log"
        log = path.read_text(encoding="utf-8")
        if log.splitlines().count("9: Game state saved") != 1 or log.splitlines().count("9: Game state loaded") != 1:
            raise ValueError(f"{name}: candidate did not confirm a single save and load at the expected boundary")
        rows = [list(map(int, row)) for row in SHOT.findall(log)]
        expected = archived["witnessRows"]
        if len(rows) != 19 or len(expected) != 19:
            raise ValueError(f"{name}: expected 19 rows per engine, got {len(expected)} and {len(rows)}")
        for sample, (left, right) in enumerate(zip(expected, rows, strict=True)):
            if left != right:
                fields = reference["witnessColumns"]
                i = next(index for index, pair in enumerate(zip(left, right, strict=True)) if pair[0] != pair[1])
                raise ValueError(f"{name} sample {sample} {fields[i]}: Go={left[i]}, C#={right[i]}")
        inputs = json.loads((candidate / f"{name}.json").read_text(encoding="utf-8"))
        expected_inputs = [[0, 0] for _ in rows]
        for event in archived["inputs"]:
            expected_inputs[event["tick"]] = event["players"]
        if inputs != {"schema": 1, "seed": 783, "inputs": expected_inputs}:
            raise ValueError(f"{name}: candidate inputs do not match the original seed and tape")
        results[name] = {"samples": len(rows), "firstDifference": None, "candidateLogSha256": sha(path),
                         "candidateInputSha256": sha(candidate / f"{name}.json"),
                         "candidateTraceSha256": sha(candidate / f"{name}-trace.json"),
                         "candidateDetailsSha256": sha(candidate / f"{name}-details.json")}
    return results


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("reference", type=Path)
    p.add_argument("candidate", type=Path)
    p.add_argument("output", type=Path)
    args = p.parse_args()
    reference = json.loads(args.reference.read_text(encoding="utf-8"))
    for name, check in reference["fixtureSha256"].items():
        if sha(args.candidate / "game/chars/hit-confirm" / name) != check:
            raise SystemExit(f"Fixture digest differs for {name}")
    results = compare(reference, args.candidate)
    report = {"scope": "Same character-controller phase only; not public Replay Select, target binding, or physical audio.",
              "goReceiptSha256": sha(args.reference),
              "candidateCoreSha256": sha(args.candidate / "probe/Ikemen.Core.dll"),
              "candidateCliSha256": sha(args.candidate / "probe/MatchTrace.dll"),
              "samples": sum(branch["samples"] for branch in results.values()),
              "branches": results}
    with args.output.open("x", encoding="utf-8") as stream:
        json.dump(report, stream, indent=2)
        stream.write("\n")
