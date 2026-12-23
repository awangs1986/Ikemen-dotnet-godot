"""Locate round transitions on actor and collision phases in a completed headless trace."""
import argparse
import hashlib
import json
from pathlib import Path


def read_boundaries(path):
    raw = path.read_bytes()
    trace = json.loads(raw)
    if trace.get("completion") != "complete":
        raise ValueError(f"{path}: incomplete headless trace")
    report = {}
    for phase in ("action-end", "end"):
        rows = {}
        for row in trace["observations"]:
            if row.get("domain") != "battle" or row.get("phase") != phase:
                continue
            tick = row["tick"]
            if tick in rows:
                raise ValueError(f"{path}: duplicate row for {phase} at {tick}")
            rows[tick] = row["values"]
        if not rows:
            if phase == "end":
                raise ValueError(f"{path}: no battle/end observations")
            continue

        def first(predicate):
            match = next(((tick, value) for tick, value in sorted(rows.items())
                          if predicate(value)), None)
            if match is None:
                return None
            tick, value = match
            return dict(tick=tick, session_clock=value.get("session_clock"),
                        round_state=value["round_state"], time=value["time"],
                        player1_state=value["players"][0]["state"])

        report[phase] = dict(
            samples=len(rows),
            round_active=first(lambda value: value["round_state"] == 2),
            time_expired=first(lambda value: value["time"] == 0),
            round_resolved=first(lambda value: value["round_state"] == 3),
            post_round=first(lambda value: value["round_state"] == 4),
            losing_pose=first(lambda value: value["players"][0]["state"] == 170),
        )
    return dict(trace_sha256=hashlib.sha256(raw).hexdigest(), phases=report)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("trace", nargs="+", type=Path)
    args = parser.parse_args()
    if len({path.name for path in args.trace}) != len(args.trace):
        parser.error("trace basenames must be distinct")
    print(json.dumps({path.name: read_boundaries(path) for path in args.trace}, indent=2))


if __name__ == "__main__":
    main()
