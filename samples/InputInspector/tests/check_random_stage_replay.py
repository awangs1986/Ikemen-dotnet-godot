"""Replay two original Online Versus fights whose stages were both chosen with Random."""
import argparse
import os
from pathlib import Path
import re
import tempfile

from check_cooperative_replays import playback, prepare


FIXTURE = Path(__file__).with_name("team-versus-replays") / "random-stages.replay.gz"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--original", type=Path, required=True, help="Frozen Ikemen_GO-v1.0.0-windows.zip")
    args = parser.parse_args()

    with tempfile.TemporaryDirectory(prefix="ikemen-random-stage-replay-") as folder:
        game = Path(folder) / "game"
        before = prepare(game, args.original, FIXTURE)
        run = playback(args.godot, game, "versus-random-stage")
        output = run.stdout
        try:
            assert run.returncode == 0 and "PASS desktop replay (versus-random-stage)" in output
            assert "Replay stopped:" not in output
            assert re.findall(r"Replay match: (.+)", output) == [
                "chars/kfm_zss/kfm_zss.def (4) vs chars/kfm720/kfm720.def (4) at stages/stage0.def",
                "chars/kfm_zss/kfm_zss.def (4) vs chars/kfm720/kfm720.def (4) at stages/stageZ.def",
            ]
            assert [tuple(map(int, pair)) for pair in re.findall(r"seed=(\d+) pmTime=(\d+)", output)] == [
                (999034990, 530), (2038640081, 887), (322253482, 1636), (204185624, 1891), (68914662, 2645),
            ]
            assert re.findall(r"skippedBytes=(-?\d+)", output) == ["0"] * 5
            assert re.findall(r"Replay selection: recorded=(\d+) markerNeutral=0", output) == ["358", "257"]
            assert re.findall(r"Replay battle: recorded=(\d+) markerNeutral=0", output) == ["748", "753"]
            assert re.findall(r"Replay match complete: winner=(\d+)", output) == ["0", "0"]
            assert {path: path.read_bytes() for path in before} == before
        except AssertionError as error:
            raise AssertionError(f"Online Versus Random failed (exit {run.returncode})\n{output}\n{run.stderr}") from error
    print("Random stages: both fights, recorded stage order, all five sync markers and original files verified")


if __name__ == "__main__":
    main()
