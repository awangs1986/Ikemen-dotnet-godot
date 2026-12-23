"""Check the once-per-settlement Local VS return on the actual selection refresh."""

import argparse
import json
from pathlib import Path

from check_local_versus_refresh_handoff import require, verify as verify_handoff


EXPECTED = [(58, 163, 221), (117, 294, 410)]


def events(trace, key):
    return [row for row in trace["events"] if row["key"] == key]


def return_samples(trace):
    settlements = events(trace, "match-complete")
    engine_returns = events(trace, "match_complete")
    returns = events(trace, "return_to_ui")
    require(len(settlements) == len(engine_returns) == len(returns) == len(EXPECTED),
            "Expected exactly two real settlements and two return events")
    rows = trace["observations"]
    timeline = trace["events"]
    for (battle_tick, ui_tick, clock), settled, engine, returned in zip(
        EXPECTED, settlements, engine_returns, returns, strict=True
    ):
        require((settled["domain"], settled["phase"], settled["tick"]) == ("battle", "end", battle_tick) and
                (engine["domain"], engine["phase"], engine["tick"]) == ("battle", "end", battle_tick) and
                engine["values"]["mode"] == "versus", f"Battle tick {battle_tick}: missing Local VS settlement")
        require(timeline.index(engine) < timeline.index(settled) < timeline.index(returned),
                f"UI tick {ui_tick}: return must follow the full battle settlement")
        require((returned["domain"], returned["phase"], returned["tick"]) == ("ui", "end", ui_tick),
                f"Expected return on the UI end at tick {ui_tick}")
        require(returned["values"] == {"group": "title_info", "mode": "versus"},
                f"UI tick {ui_tick}: unexpected return context {returned['values']}")
        end_index = next(i for i, row in enumerate(rows) if (row["domain"], row["phase"], row["tick"]) ==
                         ("battle", "end", battle_tick))
        refresh = next(row for row in rows[end_index + 1:] if (row["domain"], row["phase"]) == ("ui", "end"))
        values = refresh["values"]
        require(refresh["tick"] == ui_tick and values.get("stage") == "select" and values["session_clock"] == clock,
                f"UI tick {ui_tick}: the first committed UI refresh must be character select at clock {clock}")
        require({key: values.get(key) for key in ("group", "mode")} == returned["values"],
                f"UI tick {ui_tick}: trace event must use the observed UI context")
        require(not any(row["domain"] == "ui" and row["tick"] == ui_tick and
                        row["key"] in {"mode_changed", "group_changed"} for row in timeline),
                f"UI tick {ui_tick}: returning to Local VS select does not change group or mode")
    return returns


def verify_positive(reference, candidate):
    clocks = verify_handoff(reference, candidate)
    original, revised = return_samples(reference), return_samples(candidate)
    require(original == revised, "Local VS return events differ from the original")
    return {"returns": revised, "clock_control": clocks}


def verify_negative(candidate, case):
    require(candidate["completion"] == "complete", f"{case}: trace did not complete")
    require(not events(candidate, "return_to_ui"), f"{case}: unexpected normal settlement return")
    require(not events(candidate, "match-complete") and not events(candidate, "match_complete"),
            f"{case}: an actual settlement invalidates this negative control")
    battle = [row for row in candidate["observations"] if row["domain"] == "battle"]
    if case == "cancel":
        confirm = next((row for row in candidate["observations"] if
                        (row["domain"], row["phase"], row["tick"]) == ("ui", "input", 162)), None)
        require(confirm is not None and confirm["values"]["input"] == [0, 32] and not battle,
                "Cancel control did not consume its authored cancel or unexpectedly started battle")
    else:
        opened = events(candidate, "pause-open")
        closed = events(candidate, "pause-close")
        require(battle and len(opened) == len(closed) == 1 and candidate["events"].index(opened[0]) <
                candidate["events"].index(closed[0]), "Pause control lacks an actual open and close")
    return {"case": case, "return_events": 0}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    subcommands = parser.add_subparsers(dest="command", required=True)
    positive = subcommands.add_parser("settled")
    positive.add_argument("reference", type=Path)
    positive.add_argument("candidate", type=Path)
    negative = subcommands.add_parser("negative")
    negative.add_argument("case", choices=("cancel", "pause"))
    negative.add_argument("candidate", type=Path)
    args = parser.parse_args()
    candidate_trace = json.loads(args.candidate.read_bytes())
    result = (verify_positive(json.loads(args.reference.read_bytes()), candidate_trace) if args.command == "settled"
              else verify_negative(candidate_trace, args.case))
    print(json.dumps(result))
