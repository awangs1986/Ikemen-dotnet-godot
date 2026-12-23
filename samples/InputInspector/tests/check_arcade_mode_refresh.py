"""Check the active Arcade mode at the title refresh that consumes confirmation."""

import argparse
import json
from pathlib import Path


CASES = {
    "stock-arcade": (70, 1024, [81]),
    "selection-reenter-confirm": (285, 16, [296, 2278]),
    "selection-no-cancel-control": (285, 16, [296]),
}


def require(condition, message):
    if not condition:
        raise ValueError(message)


def events(trace, key):
    return [row for row in trace["events"] if row["domain"] == "ui" and row["key"] == key]


def confirmation_rows(trace, tick, button):
    rows = [row for row in trace["observations"]
            if (row["domain"], row["phase"]) == ("ui", "end") and row["tick"] in (tick, tick + 1)]
    modes = [(row["tick"], row["values"].get("mode", "")) for row in rows]
    require(modes == [(tick, ""), (tick + 1, "arcade")],
            f"Arcade title refresh at {tick}: unexpected mode samples {modes}")
    require(rows[0]["values"].get("stage") == "title" and rows[0]["values"]["input"] == [button, 0],
            f"UI tick {tick} must still show the title and carry the original confirmation")
    clocks = [row["values"]["session_clock"] for row in rows]
    require(clocks[1] == clocks[0] + 1, f"UI ticks {tick}–{tick + 1} must own consecutive refreshes")
    return clocks


def verify(reference, candidate, case):
    require(reference["completion"] == candidate["completion"] == "complete", "Arcade trace incomplete")
    if case == "submenu-only":
        for trace in (reference, candidate):
            require(not events(trace, "mode_changed") and not events(trace, "selection-open"),
                    "Opening the submenu alone must not commit an Arcade mode or open selection")
        return {"case": case, "mode_changed": [], "selection_open": []}

    tick, button, expected_selection = CASES[case]
    mode_changes = []
    clocks = []
    for trace in (reference, candidate):
        changes = [(row["tick"], row["values"]["mode"]) for row in events(trace, "mode_changed")]
        require([item for item in changes if item[1] == "arcade"] == [(tick + 1, "arcade")],
                f"{case}: early, missing or duplicate Arcade mode commitment {changes}")
        observed_selection = [row["tick"] for row in events(trace, "selection-open")]
        require(observed_selection == expected_selection,
                f"{case}: expected selection at {expected_selection}, got {observed_selection}")
        clocks.append(confirmation_rows(trace, tick, button))
        mode_changes.append(changes)

    if case == "stock-arcade":
        for trace, changes in zip((reference, candidate), mode_changes, strict=True):
            require(changes == [(tick + 1, "arcade"), (216, "")],
                    f"Arcade mode must clear on return to title, got {changes}")
            require([row["tick"] for row in events(trace, "title-return")] == [216],
                    "The original title return must remain at UI tick 216")
    require(clocks[0] == clocks[1], f"Arcade confirmation clocks differ: {clocks}")
    return {"case": case, "confirmation_tick": tick, "first_arcade_refresh": tick + 1,
            "confirmation_and_mode_clocks": clocks[1], "selection_open": expected_selection}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--case", choices=(*CASES, "submenu-only"), required=True)
    args = parser.parse_args()
    print(json.dumps(verify(json.loads(args.reference.read_bytes()), json.loads(args.candidate.read_bytes()), args.case)))
