"""Check the native Local VS refresh handoff against the original engine trace."""

import argparse
import json
from pathlib import Path


def require(condition, message):
    if not condition:
        raise ValueError(message)


def compare_clocks(reference, candidate, domain, phase, fields):
    def samples(trace):
        return [(row["tick"], *(row["values"][field] for field in fields))
                for row in trace["observations"] if (row["domain"], row["phase"]) == (domain, phase)]

    left, right = samples(reference), samples(candidate)
    require(left and len(left) == len(right), f"{domain}/{phase}: expected matching populated streams")
    for expected, actual in zip(left, right, strict=True):
        require(expected == actual, f"{domain}/{phase} {fields}: expected {expected}, got {actual}")
    return len(left)


def match_handoffs(trace):
    finished = [row["tick"] for row in trace["events"]
                if row["domain"] == "battle" and row["key"] == "match-complete"]
    require(len(finished) >= 2, "A Local VS reselect and a completed second match are required")
    rows = trace["observations"]
    handoffs = []
    for start in (0, *(end + 1 for end in finished[:-1])):
        first_fight = next(i for i, row in enumerate(rows)
                          if (row["domain"], row["phase"], row["tick"]) == ("battle", "input", start))
        prior_ui = next(row for row in reversed(rows[:first_fight])
                        if (row["domain"], row["phase"]) == ("ui", "input"))
        ui_tick = prior_ui["tick"]
        ui_end = next(i for i, row in enumerate(rows)
                      if (row["domain"], row["phase"], row["tick"]) == ("ui", "end", ui_tick))
        ui_clock = rows[ui_end]["values"]["session_clock"]
        fight = rows[first_fight]["values"]
        require(ui_end < first_fight,
                f"UI tick {ui_tick}: the VS refresh must commit before battle input {start}")
        require(fight["session_clock"] == fight["game_time"] == ui_clock + 1,
                f"Battle input {start}: both clocks must follow the last VS refresh")
        handoffs.append((ui_tick, ui_clock, start, fight["session_clock"]))
    return handoffs


def verify(reference, candidate):
    require(reference["completion"] == candidate["completion"] == "complete", "Local VS trace is incomplete")
    battle = compare_clocks(reference, candidate, "battle", "input", ("session_clock", "game_time"))
    menu = compare_clocks(reference, candidate, "ui", "end", ("session_clock",))
    expected, actual = match_handoffs(reference), match_handoffs(candidate)
    require(actual == expected, f"Local VS handoffs differ: expected {expected}, got {actual}")
    return {"battle_clocks": battle, "ui_refresh_clocks": menu, "handoffs": actual}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path, help="Retained original Windows observer trace")
    parser.add_argument("candidate", type=Path, help="Trace from the same two-match input tape")
    args = parser.parse_args()
    print(json.dumps(verify(json.loads(args.reference.read_bytes()), json.loads(args.candidate.read_bytes()))))
