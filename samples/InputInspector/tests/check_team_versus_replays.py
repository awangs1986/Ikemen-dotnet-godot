"""Verify team selection, ordered leads, match clocks and Turns synchronization in Replay Select."""
import argparse
from dataclasses import dataclass
import gzip
import json
import os
from pathlib import Path
import re
import struct
import tempfile

from check_cooperative_replays import playback, prepare


FIXTURES = Path(__file__).with_name("team-versus-replays")


@dataclass(frozen=True)
class Recording:
    mode: str
    sync: list[tuple[int, int]]
    selection_samples: int
    last_battle_samples: int
    winner: int
    phase_result: str
    frames_per_count: int = 60
    leads: tuple[str, str] = ("chars/kfm_zss/kfm_zss.def (4)", "chars/kfm720/kfm720.def (4)")


CASES = {
    "simul-timeout": Recording("simul", [(356904790, 1002), (1805820444, 4610), (1408723967, 5489)],
                               3609, 854, 1, phase_result="Replay victory: recorded=879 markerNeutral=0"),
    "simul-ordered": Recording("simul", [(2033476425, 526), (618753002, 1034)], 509, 1685, 1,
                               phase_result="Replay victory: recorded=2039 markerNeutral=0",
                               leads=("chars/kfm720/kfm720.def (5)", "chars/kfm_zaxis/kfm_zaxis.def (4)")),
    "tag": Recording("tag", [(1543728718, 1065), (743277569, 4745), (864769392, 6418)],
                     3681, 1672, 0, phase_result="Replay menu: recorded=1725 markerNeutral=0", frames_per_count=120),
    "turns": Recording("turns", [(243652711, 1113), (427023508, 4868), (93750682, 4868), (1562199123, 5594)],
                       3756, 725, 0, phase_result="Replay turns: recorded=1518 markerNeutral=0 intro=207 battle=1310 settlement=1"),
}

STOCK_STATS = {
    "simul-timeout": {"playtime": 4, "clear": 1, "clearcount": {"kfm_zss": 1}},
    "tag": {"playtime": 16, "clear": 0},
}


def verify(godot, original, game, name, *, extracted_linux=False):
    expected = CASES[name]
    before = prepare(game, original, FIXTURES / (name + ".replay.gz"), extracted_linux=extracted_linux)
    run = playback(godot, game, f"versus-{expected.mode}")
    output = run.stdout
    try:
        assert run.returncode == 0 and f"PASS desktop replay (versus-{expected.mode})" in output
        assert "Replay stopped:" not in output
        assert f"Replay match: {expected.leads[0]} vs {expected.leads[1]} at stages/stage1.def" in output
        assert [tuple(map(int, pair)) for pair in re.findall(r"seed=(\d+) pmTime=(\d+)", output)] == expected.sync
        assert re.findall(r"skippedBytes=(-?\d+)", output) == ["0"] * len(expected.sync)
        assert f"Replay selection: recorded={expected.selection_samples} markerNeutral=0" in output
        assert f"Replay battle: recorded={expected.last_battle_samples} markerNeutral=0" in output
        assert f"Replay match complete: winner={expected.winner}" in output
        assert f"timer={4 * expected.frames_per_count} controlTime=50 framesPerCount={expected.frames_per_count}" in output
        assert expected.phase_result in output
        assert {path: path.read_bytes() for path in before} == before
        if name in STOCK_STATS:
            mode = STOCK_STATS[name]
            stats = json.loads((game / "save/stats.json").read_bytes())
            assert stats == {"playtime": mode["playtime"], "modes": {"netplayversus": mode}}, stats
    except AssertionError as error:
        raise AssertionError(f"{name} failed (exit {run.returncode})\n{output}\n{run.stderr}") from error
    print(f"{name}: original lineup, match timing, synchronization and result")


def verify_incomplete(godot, original, folder, *, extracted_linux=False):
    tape = gzip.decompress((FIXTURES / "simul-timeout.replay.gz").read_bytes())
    first_sync = 14 + struct.unpack_from("<I", tape, 10)[0]
    battle_sync = first_sync + 16 + CASES["simul-timeout"].selection_samples * 64
    assert tape[battle_sync:battle_sync + 8] == b"IKRPLSYN"
    # Combat is underway at this cut, but the first round has not reached its outro.
    boundary = battle_sync + 16 + 260 * 64
    folder.mkdir()
    for label, tail in (("aligned-eof", 0), ("torn-frame", 4)):
        recording = folder / (label + ".replay.gz")
        recording.write_bytes(gzip.compress(tape[:boundary + tail]))
        game = folder / label
        before = prepare(game, original, recording, extracted_linux=extracted_linux)
        run = playback(godot, game, "versus-simul")
        try:
            assert run.returncode == 0 and "PASS desktop replay (versus-simul)" in run.stdout
            assert "Replay match:" in run.stdout and "Replay match complete:" not in run.stdout
            assert ("Replay stopped: Truncated replay input frame." in run.stdout) == (tail > 0)
            assert {path: path.read_bytes() for path in before} == before
            stats = json.loads((game / "save/stats.json").read_bytes())
            assert stats == {"playtime": 0, "modes": {"netplayversus": {"playtime": 0, "clear": 0}}}, stats
        except (AssertionError, OSError) as error:
            raise AssertionError(f"{label} failed (exit {run.returncode})\n{run.stdout}\n{run.stderr}") from error
        print(f"{label}: incomplete fight creates the Versus statistics row without time or clear")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    content = parser.add_mutually_exclusive_group(required=True)
    content.add_argument("--original", type=Path, help="Frozen Ikemen_GO-v1.0.0-windows.zip")
    content.add_argument("--extracted-linux", type=Path, help="Already verified release content extracted for Linux.")
    parser.add_argument("--case", choices=(*CASES, "simul-incomplete"))
    args = parser.parse_args()
    original = args.extracted_linux or args.original
    flags = {"extracted_linux": args.extracted_linux is not None}
    with tempfile.TemporaryDirectory(prefix="ikemen-team-versus-replays-") as folder:
        if args.case in (None, "simul-incomplete"):
            verify_incomplete(args.godot, original, Path(folder) / "simul-incomplete", **flags)
        if args.case != "simul-incomplete":
            for name in CASES if args.case is None else (args.case,):
                verify(args.godot, original, Path(folder) / name, name, **flags)


if __name__ == "__main__":
    main()
