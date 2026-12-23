"""Check which Local VS selection refreshes consume a one-refresh direction pulse."""

import argparse
import json
from pathlib import Path

from check_local_versus_refresh_handoff import require
from check_local_versus_settlement_return import events, verify_positive


CASES = {
    "neutral": (None, None, None),
    "first-31": (31, 0, False),
    "first-32": (32, 0, True),
    "first-late": (40, 0, True),
    "return-163": (163, 1, True),
    "return-164": (164, 1, True),
    "return-late": (175, 1, True),
}
FIGHTER = "chars/hit-confirm/fighter.def"
ALIAS = "chars/hit-confirm/pulse-alias.def"
RIGHT = 8


def observations(trace, domain, phase):
    return [row for row in trace["observations"] if (row["domain"], row["phase"]) == (domain, phase)]


def inputs(trace, domain):
    rows = observations(trace, domain, "input")
    return [(row["tick"], row["values"]["input"]) for row in rows]


def lineups(trace):
    rows = observations(trace, "battle", "match-lineup")
    starts = [row["tick"] for row in events(trace, "battle-start")]
    ends = [row["tick"] for row in events(trace, "match-complete")]
    require(len(rows) == len(starts) == len(ends) == 2 and
            starts[0] <= rows[0]["tick"] <= ends[0] < starts[1] <= rows[1]["tick"] <= ends[1],
            "Expected a distinct actual lineup in each of two settled matches")
    result = [row["values"] for row in rows]
    require(all(row["fighters"] in ([FIGHTER, FIGHTER], [ALIAS, FIGHTER]) for row in result),
            "Probe selected an unknown fighter or changed Player 2")
    return result


def verify(reference, candidate, case):
    tick, match, should_move = CASES[case]
    checks = verify_positive(reference, candidate)
    require(inputs(reference, "ui") == inputs(candidate, "ui"), f"{case}: UI input tape differs")
    require(inputs(reference, "battle") == inputs(candidate, "battle"), f"{case}: battle inputs differ")
    require(events(reference, "match-complete") == events(candidate, "match-complete"),
            f"{case}: match results differ")
    opened = [row["tick"] for row in events(reference, "selection-open")]
    require(opened == [32, 163, 294] and events(reference, "selection-open") == events(candidate, "selection-open"),
            f"{case}: first actual selection refreshes differ")
    expected, actual = lineups(reference), lineups(candidate)
    if tick is None:
        require(all(row["fighters"] == [FIGHTER, FIGHTER] for row in expected), "Neutral CPU probe moved the cursor")
    else:
        ui = dict(inputs(reference, "ui"))
        require(ui.get(tick) == [RIGHT, 0] and all(not ui.get(adjacent, [RIGHT])[0] & RIGHT
                  for adjacent in (tick - 1, tick + 1)), f"{case}: the original did not receive a single right pulse")
        target = ALIAS if should_move else FIGHTER
        require(expected[match]["fighters"][0] == target, f"{case}: frozen CPU input result differs")
        if match == 1:
            require(expected[0]["fighters"] == [FIGHTER, FIGHTER], f"{case}: the earlier lineup changed")
    require(actual == expected, f"{case}: observed lineups differ: expected {expected}, got {actual}")
    return {"case": case, "pulse": tick, "checked_match": None if match is None else match + 1,
            "selection_refreshes": opened, "lineups": actual, **checks}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path, help="Frozen CPU observer trace")
    parser.add_argument("candidate", type=Path, help="Candidate trace for the same scenario")
    parser.add_argument("--case", choices=CASES, required=True)
    args = parser.parse_args()
    result = verify(json.loads(args.reference.read_bytes()), json.loads(args.candidate.read_bytes()), args.case)
    print(json.dumps(result))
