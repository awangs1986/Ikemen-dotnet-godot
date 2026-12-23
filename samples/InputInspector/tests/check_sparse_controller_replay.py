"""Exercise independent slot-3 inputs through the desktop Online Versus replay."""
import argparse
import gzip
from pathlib import Path
import re
import shutil
import struct
import tempfile

from check_cooperative_replays import CONFIG, playback, prepare


FIXTURE = Path(__file__).with_name("team-versus-replays") / "simul-ordered.replay.gz"
# Only the named byte in slot 3 is changed. Digital and analog are separate.
MUTATIONS = {
    "ordinary": None,
    "intro-button": (2, 0, 16),
    "intro-axis": (2, 2, 80),
    "active-button": (330, 0, 16),
}


def recording(case):
    raw = bytearray(gzip.decompress(FIXTURE.read_bytes()))
    initial = 14 + struct.unpack_from("<I", raw, 10)[0]
    combat = initial + 16 + 509 * 64
    assert raw[initial:initial + 8] == raw[combat:combat + 8] == b"IKRPLSYN"
    if change := MUTATIONS[case]:
        tick, slot_byte, value = change
        position = combat + 16 + tick * 64 + 16
        assert raw[position:position + 8] == bytes(8)
        raw[position + slot_byte] = value
    return gzip.compress(raw, mtime=0)


def verify(godot, original, folder, case):
    tape = folder / (case + ".replay.gz")
    tape.write_bytes(recording(case))
    game = folder / case
    if original.is_dir():
        # An already prepared frozen asset tree may be copied on Linux.
        shutil.copytree(original, game, ignore=shutil.ignore_patterns("save", "debug"))
        ini = game / "save/config.ini"
        replay = game / "save/replays/coop-reference.replay"
        replay.parent.mkdir(parents=True)
        ini.write_text(CONFIG, encoding="utf-8")
        replay.write_bytes(gzip.decompress(tape.read_bytes()))
        before = {path: path.read_bytes() for path in (ini, replay)}
    else:
        before = prepare(game, original, tape)
    run = playback(godot, game, "versus-simul")
    output = run.stdout
    try:
        assert run.returncode == 0 and "PASS desktop replay (versus-simul) returns to Replay Select" in output
        assert "Replay stopped:" not in output
        assert re.findall(r"skippedBytes=(-?\d+)", output) == ["0", "0"]
        assert "Replay selection: recorded=509 markerNeutral=0" in output
        assert "Replay match: chars/kfm720/kfm720.def (5) vs chars/kfm_zaxis/kfm_zaxis.def (4)" in output
        battle = re.findall(r"^Replay battle: recorded=(\d+) markerNeutral=0 intro=(\d+)", output, re.M)
        assert battle, output
        if case == "intro-button":
            assert battle[0][1] == "141", battle
        else:
            assert battle == [("1685", "146")], battle
            assert "Replay match complete: winner=1" in output
        assert {path: path.read_bytes() for path in before} == before
    except AssertionError as error:
        raise AssertionError(f"{case}, exit {run.returncode}\n{output}\n{run.stderr}") from error
    print(f"PASS sparse replay ({case})")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--original", required=True, type=Path, help="Frozen original asset ZIP or prepared asset tree")
    parser.add_argument("--case", choices=MUTATIONS)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-sparse-replay-") as folder:
        for case in (args.case,) if args.case is not None else MUTATIONS:
            verify(args.godot, args.original, Path(folder), case)


if __name__ == "__main__":
    main()
