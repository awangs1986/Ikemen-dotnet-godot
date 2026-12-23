"""Replay the Online Versus VS page with raw partner and independent controller slots."""
import argparse
from pathlib import Path
import tempfile

from check_coop_replay_slots import NAVIGATION, PROFILE
from check_global_replay_menu_slots import SAMPLE, edited_tape, run_game


CASES = {
    "base": (4, None, 0),
    "cancel-side-1": (4, 1, 8192),
    "cancel-partner-3": (4, 3, 8192),
    "skip-side-1": (4, 1, 1024),
    "skip-partner-3": (4, 3, 1024),
    "cancel-outside-5": (4, 5, 8192),
    "base-eight": (8, None, 0),
    "cancel-independent-5": (8, 5, 8192),
    "skip-independent-5": (8, 5, 1024),
}


def versus_tape(slot, buttons):
    raw = bytearray(edited_tape(1, "confirm")[:36602 + 64 * 12])
    assert raw[3994:4002] == b"IKRPLSYN" and raw[36586:36594] == b"IKRPLSYN"
    if slot is not None:
        for n in range(447, 451):
            at = 4010 + 64 * n + 8 * (slot - 1)
            assert raw[at:at + 8] == bytes(8)
            raw[at:at + 2] = buttons.to_bytes(2, "little")
    return bytes(raw)


def verify(godot, reference, scratch):
    baseline = {}
    cancelled = None
    for case, (controllers, slot, buttons) in CASES.items():
        cancel_active = case in ("cancel-side-1", "cancel-independent-5")
        wire = versus_tape(slot, buttons)
        # A successful cancel never reaches the original match marker. Use a clean
        # frame-aligned EOF after its next recorded server action, not a stale sync.
        if cancel_active:
            wire = wire[:36586]
        trace, log = run_game(SAMPLE, godot, reference, scratch / case,
                              PROFILE.replace("Motif = data/ikemen1/netplay-test.def", f"Players = {controllers}"),
                              wire, {
            "schema": 1, "id": "replay-vs-slots-" + case, "entry": "game", "seed": 1729,
            "ui_from_startup": True, "limits": {"battle": 1200, "ui": 8500},
            "observe_match_lineup": True, "prevent_frame_skip": True,
            "input": [{"domain": "ui", "tick": tick, "players": [button, 0]} for tick, button in NAVIGATION],
            "stop": {"domain": "ui", "tick": 1400},
        })
        battle = [row for row in trace["observations"] if row["domain"] == "battle" and row["phase"] == "end"]
        returns = [event["tick"] for event in trace["events"]
                   if event["domain"] == "ui" and event["values"].get("stage") == "replay-select" and event["tick"] > 800]
        assert trace["completion"] == "complete" and "Replay stopped:" not in log, (case, log)
        assert returns and "Replay playback returned to Replay Select." in log, (case, returns, log)
        if cancel_active:
            assert not battle and "marker=36586" not in log
            assert "Replay menu: recorded=509 markerNeutral=0" in log
            openings = [event["tick"] for event in trace["events"] if event["key"] == "selection-open"]
            assert openings == [659, 1109]
            assert any(e["key"] == "ui-stage" and e["tick"] == 1089 and e["values"]["stage"] == "title"
                       for e in trace["events"])
            assert any(e["key"] == "replay-return" and e["tick"] == returns[-1] for e in trace["events"])
            if cancelled is None:
                cancelled = returns[-1]
            else:
                assert returns[-1] == cancelled
        else:
            assert [row["tick"] for row in battle] == list(range(12)), (case, battle)
            expected_skip = 2240 if case == "skip-side-1" else 0
            assert f"marker=36586 skippedBytes={expected_skip}" in log
            assert "Replay match: chars/kfm720/kfm720.def (5) vs chars/kfm_zaxis/kfm_zaxis.def (4) at stages/stage1.def" in log
            if case in ("base", "base-eight"):
                baseline[controllers] = (battle, returns[-1])
            else:
                assert battle == baseline[controllers][0]
                if case != "skip-side-1":
                    assert returns[-1] == baseline[controllers][1]
                else:
                    assert returns[-1] < baseline[controllers][1]
        print(f"PASS replay VS {case}: {len(battle)} battle frames, list {returns[-1]}", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--original", type=Path, required=True, help="Frozen Go stock asset directory")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-vs-slots-") as scratch:
        verify(args.godot, args.original, Path(scratch))


if __name__ == "__main__":
    main()
