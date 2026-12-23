"""Exercise post-match file slots without treating fighter partners as raw UI controllers."""
import argparse
from pathlib import Path
import shutil
import tempfile

from check_cooperative_replays import playback
from check_coop_replay_slots import PROFILE
from check_global_replay_menu_slots import edited_tape


CASES = {
    "base": (4, None, 2039),
    "side-1": (4, 1, 1866),
    "mapped-partner-3": (4, 3, 2039),
    "unused-5-local-8": (8, 5, 1866),
    "outside-5-local-4": (4, 5, 2039),
}


def verify(godot, original, root, case):
    n, slot, samples = CASES[case]
    game = root / case
    shutil.copytree(original, game, ignore=shutil.ignore_patterns("save", "debug"))
    ini = game / "save/config.ini"
    tape = game / "save/replays/coop-reference.replay"
    tape.parent.mkdir(parents=True)
    config = PROFILE.replace("Motif = data/ikemen1/netplay-test.def", f"Players = {n}")
    ini.write_text(config, encoding="utf-8")
    wire = bytearray(edited_tape(1, "confirm"))
    assert wire[36586:36594] == b"IKRPLSYN"
    if slot is not None:
        for tick in range(1850, 1854):
            at = 36602 + 64 * tick + 8 * (slot - 1)
            assert wire[at:at + 8] == bytes(8)
            wire[at] = 32
    tape.write_bytes(wire)
    report = playback(godot, game, "versus-simul")
    output = report.stdout
    try:
        assert report.returncode == 0 and "PASS desktop replay (versus-simul) returns to Replay Select" in output
        assert "Replay match complete: winner=1" in output
        assert f"Replay victory: recorded={samples} markerNeutral=0" in output
        assert "controller slot" not in output and "Replay playback returned to Replay Select." in output
        assert "Replay stopped:" not in output
        missing_sync = [line for line in output.splitlines()
                        if line.startswith("Replay synchronization failed:")]
        if samples == 2039:
            assert missing_sync == []
        else:
            # Go searches beyond the early victory cancel, closes the recording when
            # there is no next marker, then unwinds selection and the server menu.
            assert missing_sync == [
                f"Replay synchronization failed: replay sync marker not found from offset {36602 + samples * 64}."
            ]
        assert tape.read_bytes() == wire and ini.read_bytes() == config.encode()
    except AssertionError as error:
        raise AssertionError(f"{case}, exit {report.returncode}\n{output}\n{report.stderr}") from error
    print(f"PASS victory slot {case}: {samples} recorded samples", flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--original", required=True, type=Path, help="Frozen prepared original game asset tree")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-victory-slots-") as directory:
        root = Path(directory)
        for case in CASES:
            verify(args.godot, args.original, root, case)


if __name__ == "__main__":
    main()
