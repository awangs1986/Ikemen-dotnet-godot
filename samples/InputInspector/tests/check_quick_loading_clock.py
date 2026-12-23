"""Audit -loadmotif startup: IKEMEN_STARTUP_PROBE TSV and ui_from_startup acceptance trace."""
import argparse
import csv
import json
from pathlib import Path


def checkpoint_count(path):
    with path.open(encoding="utf-8-sig", newline="") as source:
        rows = list(csv.DictReader(source, delimiter="\t"))
    if not rows or rows[0]["phase"] != "motif-fight":
        raise ValueError("missing initial fight-screen checkpoint")
    elapsed = 0
    deadline = None
    for index, row in enumerate(rows):
        if index and (row["phase"] != "roster" or int(row["ordinal"]) != index):
            raise ValueError(f"unexpected or out-of-order checkpoint: {row}")
        now, due_at, following = (int(row[key]) for key in ("timer_us", "deadline_us", "next_deadline_us"))
        if deadline is not None and deadline != due_at:
            raise ValueError(f"loading deadline changed between checkpoints: {row}")
        due = int(now >= due_at)
        if (int(row["due"]) != due or int(row["refreshes_before"]) != elapsed or
                int(row["refreshes_after"]) != elapsed + due or
                (following < now + 20_000 if due else following != due_at)):
            raise ValueError(f"invalid 20 ms refresh gate: {row}")
        deadline = following
        elapsed += due
    return elapsed


def check(path, elapsed, players):
    trace = json.loads(path.read_text(encoding="utf-8"))
    if trace["completion"] != "complete":
        raise ValueError("incomplete Quick VS capture")
    end = []
    for sample in trace["observations"]:
        if sample["domain"] == "ui" and sample["phase"] == "end":
            end.append(sample)
        if sample["domain"] == "battle" and sample["phase"] == "input":
            first = sample["values"]
            break
    else:
        raise ValueError("no first battle input")
    total = elapsed + players
    if len(end) != total or first["game_time"] != total or first["session_clock"] != total:
        raise ValueError(f"expected {elapsed} loading + {players} player ticks; UI={len(end)}, first={first}")
    for tick, sample in enumerate(end):
        row = sample["values"]
        if sample["tick"] != tick or row["session_clock"] != tick or row["frame_counter"] != tick:
            raise ValueError(f"non-contiguous startup clock at {tick}: {row}")
        if tick < elapsed:
            if row.get("stage") != "loading":
                raise ValueError(f"missing loading presentation at {tick}")
        elif row.get("group") != "title_info" or row.get("mode") != "quickvs":
            raise ValueError(f"expected title_info/quickvs at {tick}: {row}")
    return {"loadingRefreshes": elapsed, "playerRefreshes": players, "firstGameTime": total}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("probe", type=Path)
    parser.add_argument("trace", type=Path)
    parser.add_argument("--players", type=int, default=2)
    args = parser.parse_args()
    print(json.dumps(check(args.trace, checkpoint_count(args.probe), args.players)))
