"""Locate the two independent divergences and show their surrounding battle ticks."""
import argparse
import json
from pathlib import Path
import subprocess
import sys

REFERENCE = Path(__file__).resolve().parents[1] / "ikemen-reference" / "reference.py"


def read_side(path, detail_path):
    frames = json.loads(path.read_bytes())["frames"]
    if detail_path is None:
        return frames
    details = json.loads(detail_path.read_bytes())
    if len(frames) != len(details):
        raise ValueError(f"{detail_path} has a different frame count from {path}")
    for index, (frame, detail) in enumerate(zip(frames, details)):
        if detail["frame"] != index or detail["tick"] != frame["tick"]:
            raise ValueError(f"{detail_path} has a different clock at frame {index}")
        for slot, actor in enumerate(frame["players"], 1):
            other = detail[f"player{slot}"]
            if (frame["input"][slot - 1] != detail["input"][f"player{slot}"]
                    or actor["state"] != other["state"] or actor["state_time"] != other["state_time"]
                    or actor["position"] != [other["position"][axis] for axis in ("x", "y", "z")]):
                raise ValueError(f"{detail_path} does not describe {path} at frame {index}, player {slot}")
            for key in ("commands", "velocity", "run_order"):
                actor[key] = other[key]
    return frames


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--reference-details", type=Path)
    parser.add_argument("--candidate-details", type=Path)
    parser.add_argument("--require-tick-span", type=int, nargs=2, metavar=("FIRST", "LAST"),
                        help="require both traces to cover this inclusive range of engine ticks")
    parser.add_argument("--radius", type=int, default=1)
    args = parser.parse_args()
    if args.radius < 0:
        parser.error("--radius must be nonnegative")
    command = [sys.executable, str(REFERENCE), "compare", str(args.reference), str(args.candidate)]
    if args.require_tick_span is not None:
        command.extend(["--require-tick-span", *map(str, args.require_tick_span)])
    comparison = subprocess.run(command, text=True, capture_output=True)
    if comparison.returncode not in (0, 1):
        parser.exit(2, comparison.stderr)
    report = json.loads(comparison.stdout)
    try:
        before = read_side(args.reference, args.reference_details)
        after = read_side(args.candidate, args.candidate_details)
        indices = set()
        for divergence in (report["first_input_difference"], report["first_state_difference"]):
            if divergence:
                frame = divergence["frame"]
                indices.update(range(max(0, frame - args.radius), min(max(len(before), len(after)), frame + args.radius + 1)))
        report["context"] = [{"frame": i, "reference": before[i] if i < len(before) else None,
                              "candidate": after[i] if i < len(after) else None} for i in sorted(indices)]
    except (KeyError, ValueError, TypeError, OSError) as error:
        parser.exit(2, f"{error}\n")
    print(json.dumps(report, indent=2, allow_nan=False))
    return comparison.returncode


if __name__ == "__main__":
    sys.exit(main())
