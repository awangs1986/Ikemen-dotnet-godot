"""Verify high-slot direction and confirmation in a recorded Online Versus stage choice."""
import argparse
from pathlib import Path
import struct
import tempfile

from check_coop_replay_slots import NAVIGATION, PROFILE
from check_global_replay_menu_slots import SAMPLE, edited_tape, run_game


CASES = {
    "ordinary": (),
    "direction-3": ((341, 345, 8),),
    "confirm-3": ((366, 370, 16),),
    "both-3": ((341, 345, 8), (366, 370, 16)),
    "server-and-stage-3": ((341, 345, 8), (366, 370, 16)),
}


def case_tape(case):
    raw = bytearray(edited_tape(3 if case == "server-and-stage-3" else 1, "confirm"))
    sync = 14 + struct.unpack_from("<I", raw, 10)[0]
    assert raw[sync:sync + 8] == b"IKRPLSYN"
    for start, end, action in CASES[case]:
        for tick in range(start, end):
            pos = sync + 16 + tick * 64
            assert raw[pos:pos + 8] == bytes([action, 0, 0, 0, 0, 0, 0, 0])
            assert raw[pos + 16:pos + 24] == bytes(8)
            raw[pos], raw[pos + 16] = 0, action
    return bytes(raw)


def verify(godot, original, root):
    reference = None
    for case in CASES:
        trace, text = run_game(SAMPLE, godot, original, root / case,
                              PROFILE.replace("Motif = data/ikemen1/netplay-test.def", "Players = 4"),
                              case_tape(case), {
            "schema": 1, "id": "stock-versus-stage-" + case, "entry": "game", "seed": 1729,
            "ui_from_startup": True, "limits": {"battle": 1200, "ui": 8500},
            "observe_analog_input": True, "observe_match_lineup": True, "prevent_frame_skip": True,
            "input": [{"domain": "ui", "tick": tick, "players": [button, 0]}
                      for tick, button in NAVIGATION],
            "stop": {"domain": "battle", "tick": 8},
        })
        assert trace["completion"] == "complete" and "Replay stopped:" not in text
        assert "Replay selection: recorded=509 markerNeutral=0" in text
        assert "Replay match: chars/kfm720/kfm720.def (5) vs chars/kfm_zaxis/kfm_zaxis.def (4) at stages/stage1.def" in text
        assert "marker=36586 skippedBytes=0" in text
        battle = [row for row in trace["observations"] if row["domain"] == "battle" and row["phase"] == "end"]
        assert len(battle) == 9 and [row["tick"] for row in battle] == list(range(9))
        if reference is None:
            reference = battle
        else:
            assert reference == battle
        print(f"PASS stage slot {case}: stage1, equal post-sync frame 0–8", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--original", type=Path, required=True, help="Frozen prepared original asset tree")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-stage-slots-") as directory:
        verify(args.godot, args.original, Path(directory))


if __name__ == "__main__":
    main()
