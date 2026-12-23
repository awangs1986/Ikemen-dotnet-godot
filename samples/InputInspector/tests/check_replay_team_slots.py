"""Check side-specific team controls and the global cancel key in a recorded Versus team chooser."""
import argparse
import json
from pathlib import Path
import tempfile

from check_coop_replay_slots import NAVIGATION, PROFILE
from check_global_replay_menu_slots import SAMPLE, edited_tape, run_game


CASES = {
    "base": None,
    "slot-3-down": (3, 2),
    "slot-3-cancel": (3, 8192),
    "slot-5-cancel": (5, 8192),
}


def verify(godot, original, root, reference=None):
    baseline = None
    for case, edit in CASES.items():
        wire = bytearray(edited_tape(1, "confirm"))
        if edit:
            slot, bits = edit
            for tick in range(100, 104):
                at = 4010 + 64 * tick + 8 * (slot - 1)
                assert wire[at:at + 8] == bytes(8)
                wire[at:at + 2] = bits.to_bytes(2, "little")
        trace, text = run_game(SAMPLE, godot, original, root / case,
                              PROFILE.replace("Motif = data/ikemen1/netplay-test.def", "Players = 4"), bytes(wire), {
            "schema": 1, "id": "stock-versus-team-" + case, "entry": "game", "seed": 1729,
            "ui_from_startup": True, "limits": {"battle": 1200, "ui": 8500},
            "observe_analog_input": True, "observe_match_lineup": True, "prevent_frame_skip": True,
            "input": [{"domain": "ui", "tick": tick, "players": [button, 0]} for tick, button in NAVIGATION],
            "stop": {"domain": "ui", "tick": 1080},
        })
        assert trace["completion"] == "complete" and "Replay input uses controller slot" not in text
        opening = [event["tick"] for event in trace["events"] if event["key"] == "selection-open"]
        if case == "slot-3-cancel":
            assert opening[:2] == [659, 770]
            assert any(e["key"] == "ui-stage" and e["tick"] == 727 and e["values"]["stage"] == "title"
                       for e in trace["events"])
            assert "marker=36586 skippedBytes=7424" in text
            # Re-entering the synchronized title plays the authored track on
            # the same shuffle stream, even if the audio file cannot be opened.
            assert "Replay match: chars/kfm_zss/kfm_zss.def (5) vs chars/kfm_zss/kfm_zss.def (6) at stages/interactivestage.def" in text
            battle = [r for r in trace["observations"] if r["domain"] == "battle" and r["phase"] == "end"]
            start = battle[:8]
            expected = []
            seed = 618753002
            for _ in range(8):
                seed = seed * 16807 % 2147483647
                expected.append(seed)
            assert [r["tick"] for r in start] == list(range(8))
            assert [r["values"]["rng_state"] for r in start] == expected
            resolved = [e for e in trace["events"] if e["key"] == "match-resolved"]
            assert len(resolved) == 1 and resolved[0]["tick"] == 731
            assert resolved[0]["values"] == {"winner": -1, "wins": [1, 1]}
            if reference is not None:
                assert reference["completion"] == "complete"
                expected_battle = [r for r in reference["observations"]
                                   if r["domain"] == "battle" and r["phase"] == "end"]
                assert len(expected_battle) == len(battle) == 733
                for actual, expected_row in zip(battle, expected_battle, strict=True):
                    assert actual == expected_row, ("battle first difference", actual, expected_row)
                expected_lineup = [r for r in reference["observations"] if r["phase"] == "match-lineup"]
                actual_lineup = [r for r in trace["observations"] if r["phase"] == "match-lineup"]
                assert len(expected_lineup) == 1 and actual_lineup == expected_lineup
                print("PASS pinned Go team reentry: lineup and 733 battle-end rows", flush=True)
        else:
            assert opening == [659]
            scoped = [row for row in trace["observations"] if row["domain"] == "ui" and row["tick"] >= 600]
            if baseline is None:
                baseline = scoped
            else:
                assert scoped == baseline
            assert "Replay stopped:" not in text
        print(f"PASS replay team {case}: selection {opening[:2]}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--original", type=Path, required=True, help="Frozen prepared original game asset tree")
    parser.add_argument("--reference-trace", type=Path, help="Pinned Go trace from the same edited reentry tape")
    args = parser.parse_args()
    reference = None if args.reference_trace is None else json.loads(args.reference_trace.read_text(encoding="utf-8"))
    with tempfile.TemporaryDirectory(prefix="ikemen-team-slots-") as directory:
        verify(args.godot, args.original, Path(directory), reference)


if __name__ == "__main__":
    main()
