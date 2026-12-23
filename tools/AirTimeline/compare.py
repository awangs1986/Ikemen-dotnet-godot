"""Compare AIR observation JSONL in sample order, preserving the earliest mismatching field."""

import argparse
from itertools import zip_longest
import json
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "ikemen-reference"))
from reference import first_change, MISSING


def observations(path):
    with path.open(encoding="utf-8") as stream:
        seen = False
        for index, line in enumerate(stream, 1):
            row = json.loads(line)
            if not isinstance(row, dict) or not all(type(row.get(key)) is int for key in ("action", "tick")):
                raise ValueError(f"{path}:{index}: missing action or tick")
            phases = [p for p in ("state", "display", "next") if p in row]
            if not phases:
                raise ValueError(f"{path}:{index}: missing samples")
            for phase in phases:
                if isinstance(row[phase], dict):
                    # The C# importer supplies the source location in addition to the Go runtime fields.
                    row[phase].pop("source", None)
                    row[phase].pop("sourceLine", None)
            seen = True
            yield row
        if not seen:
            raise ValueError(f"{path}: empty trace")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("candidate", type=Path)
    args = parser.parse_args()
    try:
        for before, after in zip_longest(observations(args.reference), observations(args.candidate), fillvalue=MISSING):
            mismatch = first_change(before, after, "")
            if mismatch:
                row = after if before is MISSING else before
                print(json.dumps({"action": row["action"], "tick": row["tick"], **mismatch}, allow_nan=False))
                return 1
    except (OSError, ValueError) as error:
        parser.exit(2, f"{error}\n")
    print("null")
    return 0


if __name__ == "__main__":
    sys.exit(main())
