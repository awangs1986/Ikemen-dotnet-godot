"""Compare Arcade selection observations from the cancel refresh through the next VS refresh."""

import argparse
import json
from pathlib import Path

from check_arcade_mode_refresh import events, require


SELECTION_FIELDS = ("group", "mode", "selected", "selected_stage", "ui_frame_counter")


def ui_end(trace):
    rows = [row for row in trace["observations"]
            if (row["domain"], row["phase"]) == ("ui", "end")]
    by_tick = {row["tick"]: row["values"] for row in rows}
    require(len(by_tick) == len(rows), "Duplicate UI refresh ticks")
    return by_tick


def verify(reference, candidate, cancel_button, previous=None):
    require(reference["completion"] == candidate["completion"] == "complete", "Arcade trace incomplete")
    require(reference["events"] == candidate["events"], "Arcade event sequence changed")
    expected, actual = ui_end(reference), ui_end(candidate)
    require(expected.keys() == actual.keys(), "Arcade UI refresh ticks differ")
    for tick, values in expected.items():
        require(values["session_clock"] == actual[tick]["session_clock"], f"UI session clock differs at {tick}")

    opens = events(reference, "selection-open")
    require(len(opens) == 2, "Reference must open selection twice")
    first_selection, reentered = (row["tick"] for row in opens)
    cancelled = [tick for tick, row in expected.items()
                 if first_selection < tick < reentered and row.get("stage") == "versus"
                 and row["input"][0] == cancel_button]
    require(len(cancelled) == 1, f"Expected one VS cancel refresh, found {cancelled}")
    cancel, = cancelled
    next_versus = next((row["tick"] for row in events(reference, "ui-stage")
                        if row["tick"] > reentered and row["values"]["stage"] == "versus"), None)
    require(next_versus is not None, "Expected a new VS refresh after reselecting")

    window = range(cancel - 1, next_versus + 1)
    for tick in window:
        require(tick in expected, f"Missing UI refresh at {tick}")
        for field in (*SELECTION_FIELDS, "stage", "input", "frame_counter"):
            require(field in expected[tick], f"Reference lacks {field} at UI refresh {tick}")
            require(field in actual[tick], f"Candidate lacks {field} at UI refresh {tick}")
            require(actual[tick][field] == expected[tick][field],
                    f"{field} differs at UI refresh {tick}: {actual[tick][field]!r} != {expected[tick][field]!r}")

    if previous is not None:
        require(previous["completion"] == "complete", "Previous candidate trace incomplete")
        require(previous["events"] == candidate["events"], "Previous candidate's event sequence changed")
        require(ui_end(previous).keys() == actual.keys(), "Previous candidate's UI refresh ticks differ")

        def protected_observations(trace):
            return [row for row in trace["observations"]
                    if (row["domain"], row["phase"]) != ("ui", "end") or row["tick"] not in window]

        require(protected_observations(previous) == protected_observations(candidate),
                "Observations outside the Arcade cancel UI refreshes changed")

    return {"cancel_refresh": cancel, "selection_reopened": reentered, "next_versus_refresh": next_versus,
            "ui_refreshes_compared": len(window)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("reference", type=Path)
    parser.add_argument("candidate", type=Path)
    parser.add_argument("--cancel-button", type=int, required=True, help="Button mask sent by player 1 on cancel")
    parser.add_argument("--previous", type=Path, help="Previous candidate trace for protecting other observations")
    args = parser.parse_args()
    previous = json.loads(args.previous.read_bytes()) if args.previous is not None else None
    result = verify(json.loads(args.reference.read_bytes()), json.loads(args.candidate.read_bytes()),
                    args.cancel_button, previous)
    print(json.dumps(result))
