"""Replay original Windows input through Watch Mode and check the campaign boundaries."""
import argparse
import gzip
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile


SAMPLE = Path(__file__).resolve().parents[1]
FIXTURES = Path(__file__).with_name("cooperative-replays")
CONFIG = """[Config]
FirstRun = 0
Language = en
PreloadSmallPortraits = 1
[Options]
Time = 99
Match.Wins = 1
Match.MaxDrawGames = 0
[Video]
GameWidth = 768
GameHeight = 432
WindowWidth = 768
WindowHeight = 432
Fullscreen = 0
VSync = 0
"""

ARCADE_SYNC = [(783470624, 1046), (736589498, 7442)]
CONTINUE_SYNC = [(1840584294, 1748), (787157246, 7197), (1076564228, 11434)]
ARCADE_TURNS_VS_SYNC = [(1601640194, 1321), (1771092980, 6893)]
ARCADE_TURNS_SKIP_SYNC = [(909621683, 1374), (616496972, 5685)]
ARCADE_TURNS_HANDOFFS = {"arcade-turns-vs": 5572, "arcade-turns-skip": 4311}
SURVIVAL_SYNC = [(82764584, 1648), (2114025745, 5644), (784804788, 7167)]
NEXT_SYNC = [(1274320676, 2080), (1954220110, 5962), (173427100, 6941), (653960721, 6941), (1930027960, 8695)]
CASES = {
    "arcade": ("arcade-stock", ARCADE_SYNC, [2], [(1980, 0)]),
    "continue": ("arcade-continue", CONTINUE_SYNC, [2], [(2744, 0)]),
    "arcade-turns-vs": ("arcade-turns-vs", ARCADE_TURNS_VS_SYNC, [], [(0, 0)]),
    "arcade-turns-skip": ("arcade-turns-skip", ARCADE_TURNS_SKIP_SYNC, [], [(0, 0)]),
    "survival": ("survival-loss", SURVIVAL_SYNC, [2], [(1157, 0)]),
    "survival-next": ("survival-next", NEXT_SYNC, [1, 2], [(978, 0), (1754, 56)]),
    "escape": ("survival-loss", SURVIVAL_SYNC[:2], [2], [(1157, 0)]),
}


def prepare(game, original, recording, *, disable_demo=False, motif_name="netplay-test.def",
            extracted_linux=False):
    if extracted_linux:
        required = ("data/ikemen1/system.def", "chars/kfm_zss/kfm_zss.def", "stages/stage0.def")
        if not all((original / member).is_file() for member in required):
            raise ValueError("Expected verified, extracted Linux release content.")
        shutil.copytree(original, game)
    else:
        subprocess.run([sys.executable, str(SAMPLE / "prepare_official.py"), str(original), str(game)],
                       check=True, capture_output=True, text=True)
    config = CONFIG
    if disable_demo:
        motif = game / "data/ikemen1/system.def"
        text = motif.read_text(encoding="utf-8")
        before = "[Demo Mode]\nenabled = 1"
        assert text.count(before) == 1
        motif.with_name(motif_name).write_text(text.replace(before, "[Demo Mode]\nenabled = 0"), encoding="utf-8")
        config = config.replace("Language = en\n", f"Language = en\nMotif = data/ikemen1/{motif_name}\n")
    replay = game / "save/replays/coop-reference.replay"
    replay.parent.mkdir(parents=True)
    replay.write_bytes(gzip.decompress(recording.read_bytes()))
    ini = game / "save/config.ini"
    ini.write_text(config, encoding="utf-8")
    files = (ini, replay)
    return {path: path.read_bytes() for path in files}


def playback(godot, game, case):
    return subprocess.run([godot, "--headless", "--fixed-fps", "60", "--path", str(SAMPLE),
                           "res://tests/DesktopReplayCheck.tscn", "--", "--ikemen-root", str(game), "-nojoy"],
                          env={**os.environ, "IKEMEN_DESKTOP_REPLAY_CASE": case},
                          capture_output=True, text=True, timeout=45)


def verify(godot, original, game, case, *, extracted_linux=False):
    fixture, sync, winners, battle_samples = CASES[case]
    turns_handoff = ARCADE_TURNS_HANDOFFS.get(case)
    motif_name = "survival-oracle.def" if turns_handoff is not None else "netplay-test.def"
    before = prepare(game, original, FIXTURES / (fixture + ".replay.gz"), disable_demo=case != "arcade",
                     motif_name=motif_name, extracted_linux=extracted_linux)
    if turns_handoff is not None:
        (game / "data/select.def").write_text("""[Characters]
kfm_zss, stages/kfm.def, order=0, ordersurvival=0
kfm720, stages/kfm.def, order=0, ordersurvival=0
kfm, stages/kfm.def, order=1, ordersurvival=1
kfm_zaxis, stages/kfm.def, order=1, ordersurvival=1

[ExtraStages]
stages/kfm.def

[Options]
arcade.maxmatches = 1,0,0,0,0,0,0,0,0,0
""", encoding="utf-8")
    run = playback(godot, game, case)
    output = run.stdout
    try:
        assert run.returncode == 0
        assert f"PASS desktop replay ({case}) returns to Replay Select" in output
        assert "Replay stopped:" not in output
        assert re.findall(r"skippedBytes=(-?\d+)", output) == ["0"] * len(sync)
        assert [tuple(map(int, pair)) for pair in re.findall(r"seed=(\d+) pmTime=(\d+)", output)] == sync
        assert [int(winner) for winner in re.findall(r"Replay match complete: winner=(\d+)", output)] == winners
        assert [tuple(map(int, pair)) for pair in re.findall(r"Replay battle: recorded=(\d+) markerNeutral=(\d+)", output)] == battle_samples
        mode = "netplayteamcoop" if case.startswith("arcade") or case == "continue" else "netplaysurvivalcoop"
        rules = re.findall(r"Replay battle rules: (.+)", output)
        timer = 240 if turns_handoff is not None else 420
        assert rules == [f"mode={mode} match={number} timer={timer} controlTime=50 framesPerCount=60"
                         for number in range(1, len(battle_samples) + 1)]
        if case == "arcade":
            assert "Replay selection: recorded=6397 markerNeutral=0" in output
        if turns_handoff is not None:
            assert f"Replay selection: recorded={turns_handoff} markerNeutral=0" in output
        if case == "arcade-turns-skip":
            assert re.findall(r"Replay match: .* vs (\S+) \(", output) == ["chars/kfm_zaxis/kfm_zaxis.def"]
        if case == "survival-next":
            assert "Replay campaign: recorded=1754 markerNeutral=422" in output
        assert {path: path.read_bytes() for path in before} == before
    except AssertionError as error:
        raise AssertionError(f"{case} failed (exit {run.returncode})\n{output}\n{run.stderr}") from error
    print(f"{case}: {len(winners)} matches, synchronized round settings and result, original INI and replay preserved")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    content = parser.add_mutually_exclusive_group(required=True)
    content.add_argument("--original", type=Path, help="Frozen Ikemen_GO-v1.0.0-windows.zip")
    content.add_argument("--extracted-linux", type=Path, help="Already verified Linux release content.")
    parser.add_argument("--case", choices=CASES)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-cooperative-replays-") as folder:
        for case in (args.case,) if args.case else CASES:
            verify(args.godot, args.extracted_linux or args.original, Path(folder) / case, case,
                   extracted_linux=args.extracted_linux is not None)


if __name__ == "__main__":
    main()
