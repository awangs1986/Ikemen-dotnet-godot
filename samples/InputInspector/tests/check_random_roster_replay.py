"""Exercise the original Online Versus random roster picks through Replay Select."""
import argparse
import os
from pathlib import Path
import re
import tempfile

from check_cooperative_replays import playback, prepare


FIXTURES = Path(__file__).with_name("team-versus-replays")
CASES = {
    "char": (
        ["chars/kfm_zaxis/kfm_zaxis.def (4) vs chars/kfm_zss/kfm_zss.def (4) at stages/stageZ.def"],
        [(64247551, 506), (932632211, 891), (399454973, 1645)],
    ),
    "palette": (
        ["chars/kfm720/kfm720.def (6) vs chars/kfm_zss/kfm_zss.def (4) at stages/stage1.def"],
        [(1867450370, 505), (732237618, 882), (1636348416, 1633)],
    ),
    "carry": (
        ["chars/kfm720/kfm720.def (2) vs chars/kfm_zss/kfm_zss.def (4) at stages/kfm.def",
         "chars/kfm720/kfm720.def (3) vs chars/kfm_zss/kfm_zss.def (4) at stages/stageZ.def"],
        [(1863684694, 511), (2068572267, 884), (1321722743, 1631), (165395106, 1901), (951707324, 2656)],
    ),
}


def check(godot, stock, case):
    lineups, markers = CASES[case]
    mode = "versus-random-stage" if len(lineups) > 1 else "versus-random-roster"
    with tempfile.TemporaryDirectory(prefix="ikemen-random-roster-") as directory:
        game = Path(directory) / "game"
        before = prepare(game, stock, FIXTURES / f"random-{case}.replay.gz")
        run = playback(godot, game, mode)
        output = run.stdout
        try:
            assert run.returncode == 0 and f"PASS desktop replay ({mode})" in output
            assert "Replay stopped:" not in output
            assert re.findall(r"Replay match: (.+)", output) == lineups
            assert [tuple(map(int, result)) for result in re.findall(r"seed=(\d+) pmTime=(\d+)", output)] == markers
            assert re.findall(r"skippedBytes=(-?\d+)", output) == ["0"] * len(markers)
            assert re.findall(r"Replay match complete: winner=(\d+)", output) == ["0"] * len(lineups)
            assert {path: path.read_bytes() for path in before} == before
        except AssertionError as error:
            raise AssertionError(f"Original random {case} replay failed (exit {run.returncode})\n{output}\n{run.stderr}") from error
        print(f"Random {case}: lineup, palette, subsequent stage, match result and replay return match the original")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--original", type=Path, required=True)
    parser.add_argument("--case", choices=CASES)
    args = parser.parse_args()
    for case in [args.case] if args.case else CASES:
        check(args.godot, args.original, case)


if __name__ == "__main__":
    main()
