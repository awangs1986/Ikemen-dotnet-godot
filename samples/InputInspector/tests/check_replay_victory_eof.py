"""A recorded victory's EOF interrupts return without discarding its settled score."""
import argparse
import hashlib
import json
from pathlib import Path
import tempfile

from replay_analog_consumption import check_victory_axes, negative_controls
from check_coop_replay_slots import NAVIGATION, PROFILE
from check_global_replay_menu_slots import SAMPLE, edited_tape, run_game

TAPE_SHA256 = "9e8874185ead20247c3491fc6bc3fc2133f6ab23d5443e026845ccd3a4b0a0f2"
STATS = {"playtime": 8, "modes": {"netplayversus": {"playtime": 8, "clear": 1, "clearcount": {"kfm720": 1}}}}
EVENT_KEYS = {"battle-start", "match-resolved", "match_complete", "match-complete", "match_interrupted",
              "replay-return", "selection-open"}


def combat_rows(trace):
    return [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == "end"]


def outcomes(trace):
    return [r for r in trace["events"] if r["key"] in EVENT_KEYS]


def verify(godot, stock, root, go_trace=None, written_tape=None):
    expected = edited_tape(1, "confirm")
    wire = expected if written_tape is None else written_tape.read_bytes()
    assert wire == expected and hashlib.sha256(wire).hexdigest() == TAPE_SHA256
    trace, text = run_game(SAMPLE, godot, stock, root / "victory-eof",
                         PROFILE.replace("Motif = data/ikemen1/netplay-test.def", "Players = 4"), wire, {
            "schema": 1, "id": "current-writer-original-simul", "entry": "game", "seed": 1729,
            "arguments": ["-nojoy", "-nosound"],
            "ui_from_startup": True, "observe_match_lineup": True, "observe_analog_input": True,
            "prevent_frame_skip": True, "limits": {"battle": 3000, "ui": 8500},
            "input": [{"domain": "ui", "tick": t, "players": [b, 0]} for t, b in NAVIGATION],
            "stop": {"domain": "ui", "event": "replay-return"},
        })
    assert trace["completion"] == "complete" and "Replay stopped:" not in text
    stats = json.loads((root / "victory-eof/game/save/stats.json").read_text(encoding="utf-8"))
    assert stats == STATS
    rows = combat_rows(trace)
    assert len(rows) == 2039
    check_victory_axes(trace, wire)
    assert negative_controls() == 12
    events = outcomes(trace)
    assert [(e["tick"], e["key"]) for e in events] == [(659, "selection-open"), (146, "battle-start"),
        (1684, "match-resolved"), (2038, "match_interrupted"), (1124, "selection-open"), (1137, "replay-return")]
    assert events[2]["values"] == {"winner": 1, "wins": [2, 0]}
    assert events[3]["values"] == {"winner": -1, "match_time": 2039, "mode": "netplayversus"}
    if go_trace is not None:
        reference = json.loads(go_trace.read_text(encoding="utf-8"))
        assert reference["completion"] == "complete"
        check_victory_axes(reference, wire)
        assert outcomes(reference) == events
        expected_rows = combat_rows(reference)
        for a, b in zip(expected_rows, rows, strict=True):
            assert a == b, ("first battle row difference", a, b)
    print("PASS victory EOF: 2039 battle samples; interruption, return tick and settled statistics", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--original", type=Path, required=True, help="Frozen stock asset tree")
    parser.add_argument("--go-trace", type=Path, help="Pinned Go replay trace for this same fixture")
    parser.add_argument("--written-tape", type=Path, help="File re-encoded by the production replay writer")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-victory-eof-") as temp:
        verify(args.godot, args.original, Path(temp), args.go_trace, args.written_tape)


if __name__ == "__main__":
    main()
