"""Check ordinary Local VS mode commitment independently of startup group timing."""

import argparse
import json
from pathlib import Path

from check_local_versus_refresh_handoff import require


VERSUS_CASES = {"versus", "versus-fade", "versus-preload", "versus-title-return"}
CONTROL_MODES = {"arcade": "arcade", "demo": "demo", "training": "training"}


def ui(trace, phase):
    return {row["tick"]: row["values"] for row in trace["observations"]
            if (row["domain"], row["phase"]) == ("ui", phase)}


def events(trace, key):
    return [row for row in trace["events"] if row["domain"] == "ui" and row["key"] == key]


def verify(reference, candidate, case):
    require(reference["completion"] == candidate["completion"] == "complete", "UI trace is incomplete")
    expected, actual = ui(reference, "end"), ui(candidate, "end")
    require(expected.keys() == actual.keys(), "UI refresh ticks differ")
    for tick, row in expected.items():
        require(row["session_clock"] == actual[tick]["session_clock"], f"UI refresh clock differs at {tick}")
    expected_inputs, actual_inputs = (ui(trace, "input") for trace in (reference, candidate))
    require({tick: row["input"] for tick, row in expected_inputs.items()} ==
            {tick: row["input"] for tick, row in actual_inputs.items()}, "UI input tapes differ")

    modes = events(reference, "mode_changed")
    revised = events(candidate, "mode_changed")
    require(modes == revised, f"Mode events differ: expected {modes}, got {revised}")
    versus = [row for row in modes if row["values"]["mode"] == "versus"]
    if case not in VERSUS_CASES:
        require(not versus and all(row.get("mode") != "versus" for row in actual.values()),
                f"{case}: emitted a Local VS mode without a Local VS activation")
        if case in CONTROL_MODES:
            require(any(row["values"]["mode"] == CONTROL_MODES[case] for row in modes),
                    f"{case}: the original did not commit the control mode")
        else:
            require(not modes and not events(reference, "selection-open"), "Title-only input left the title menu")
        return {"case": case, "mode_events": revised}

    require(len(versus) == 1 and versus[0]["phase"] == "end", "Expected one Local VS commitment at refresh end")
    commit = versus[0]["tick"]
    opens = events(reference, "selection-open")
    require(opens and opens == events(candidate, "selection-open"), "Selection refresh events differ")
    first_open = opens[0]["tick"]
    require(commit < first_open, "Local VS mode must commit before selection accepts input")
    for rows in (expected, actual):
        require(rows[commit - 1]["mode"] == "", "The preceding refresh must still belong to the title mode")
    for tick in (commit, first_open):
        require(expected[tick]["mode"] == actual[tick]["mode"] == "versus" and
                expected[tick]["group"] == actual[tick]["group"],
                f"Wrong Local VS context at refresh {tick}")
    for tick, row in expected.items():
        if row.get("stage") == "select" and row.get("mode") == "versus":
            require(actual[tick].get("mode") == "versus" and actual[tick].get("group") == row["group"],
                    f"Local VS selection lost its committed mode or group at refresh {tick}")
    if case in {"versus-fade", "versus-preload"}:
        require(first_open > commit + 1, f"{case}: control did not exercise an extended transition")
        for tick in range(commit, first_open):
            require(expected[tick]["mode"] == actual[tick]["mode"] == "versus" and
                    expected[tick]["group"] == actual[tick]["group"],
                    f"{case}: committed mode was lost during the transition at refresh {tick}")
        if case == "versus-preload":
            require(any(actual[tick].get("stage") == "loading" for tick in range(commit, first_open)),
                    "The candidate did not exercise the preload screen")
    if case == "versus-title-return":
        clears = [row["tick"] for row in modes if row["tick"] > first_open and row["values"]["mode"] == ""]
        require(len(clears) == 1, "Expected the original mode to clear on return to title")
        tick = clears[0]
        require(expected[tick]["mode"] == actual[tick]["mode"] == "" and
                expected[tick]["group"] == actual[tick]["group"], "Returned title retained the Local VS mode")
    return {"case": case, "mode_events": revised, "commit_refresh": commit, "selection_refresh": first_open}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--case", choices=sorted(VERSUS_CASES | set(CONTROL_MODES) | {"title-only"}), required=True)
    args = parser.parse_args()
    result = verify(json.loads(args.reference.read_bytes()), json.loads(args.candidate.read_bytes()), args.case)
    print(json.dumps(result))
