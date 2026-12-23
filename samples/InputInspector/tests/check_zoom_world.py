"""Measure stage, world, and screen sprite geometry in a zoomed desktop fight."""

import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile

from check_arcade_flow import SAMPLE
from check_offset import prepare as prepare_markers
from check_selection_graphics import archive, solid

COLORS = {
    "fixed background": (39, 213, 93),
    "full-delta background": (211, 91, 63),
    "half-delta foreground": (61, 169, 239),
    "explicit zoom delta": (200, 133, 43),
    "left fighter": (229, 86, 177),
    "right fighter": (229, 86, 177),
    "stage Explod": (174, 242, 143),
    "screen Explod": (253, 148, 33),
    "lifebar": (141, 103, 240),
}

STATES = """[Statedef -3]
if RoundState = 2 && var(55) = 0 {
    ChangeAnim { value: 990; }
    if TeamSide = 1 {
        Explod { id: 60; anim: 991; space: stage; postype: p1; pos: -11, -60; removetime: -1; }
        Explod { id: 61; anim: 992; space: screen; postype: none; pos: 29, 132; removetime: -1; }
    }
    var(55) := 1;
}
"""


def prepare(game):
    tape = prepare_markers(game)
    stage = game / "stages/robot-duel.def"
    stage.write_text(stage.read_text().replace("startx = 0", "startx = 24").replace("tension = 50", "tension = 0")
                     .replace("startzoom = 1\nzoomout = 1\nzoomin = 1",
                              "startzoom = .75\nzoomout = .75\nzoomin = .75\nzoomanchor = bottom") + """
[BG fixed]
type = normal
spriteno = 1,0
start = -135,60
delta = 0,0

[BG full]
type = normal
spriteno = 2,0
start = -70,75
delta = 1,1

[BG foreground]
type = normal
spriteno = 3,0
start = 60,65
delta = .5,.5
layerno = 1

[BG explicit zoom delta]
type = normal
spriteno = 4,0
start = 115,85
delta = .25,.25
zoomdelta = 0,1
""")
    stage.with_name("offset-stage.sff").write_bytes(archive([
        solid(0, 0, 1, 1, (17, 31, 49)),
        solid(1, 0, 16, 12, COLORS["fixed background"]),
        solid(2, 0, 16, 12, COLORS["full-delta background"]),
        solid(3, 0, 16, 16, COLORS["half-delta foreground"]),
        solid(4, 0, 16, 16, COLORS["explicit zoom delta"]),
    ]))
    fighters = game / "chars/hit-confirm"
    (fighters / "offset.zss").write_text(STATES)
    with (fighters / "robot.air").open("a") as air:
        air.write("\n[Begin Action 991]\n991,0,0,0,-1\n[Begin Action 992]\n992,0,0,0,-1\n")
    (fighters / "robot.sff").write_bytes(archive([
        solid(990, 0, 16, 12, COLORS["left fighter"]),
        solid(991, 0, 16, 12, COLORS["stage Explod"]),
        solid(992, 0, 16, 12, COLORS["screen Explod"]),
    ]))
    fight = game / "reference/fight.def"
    fight.write_text(fight.read_text().replace("spr =\n", "sff = zoom-hud.sff\n", 1).replace(
        "[Lifebar]\n", "[Lifebar]\np1.pos = 35,20\np1.range.x = 0,16\np1.bg0.spr = 6000,0\n", 1))
    fight.with_name("zoom-hud.sff").write_bytes(archive([solid(6000, 0, 16, 12, COLORS["lifebar"])]))
    settings = game / "save/config.ini"
    settings.write_text(settings.read_text().replace("ZoomActive = 0", "ZoomActive = 1"))
    tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * 70}) + "\n")
    return tape


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--fixture", type=Path)
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args()
    if args.fixture:
        prepare(args.fixture)
        return
    args.evidence.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="fight-zoom-world-") as temporary:
        game = Path(temporary)
        tape = prepare(game)
        screen = args.evidence.resolve() / "world.png"
        result = subprocess.run([args.godot, "--path", SAMPLE, "--fixed-fps", "60", "--audio-driver", "Dummy",
                                 "res://tests/FightStageCheck.tscn", "--", "--ikemen-root", game,
                                 "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def",
                                 "-s", "stages/robot-duel.def", "-p1.ai", "0", "-p2.ai", "0",
                                 "-width", "320", "-height", "240", "-ikemen-input", tape,
                                 "--zoom-world-check", screen],
                                capture_output=True, text=True, timeout=40)
        print(result.stdout, end="")
        if result.returncode or "PASS non-unit zoom matches Go world geometry" not in result.stdout:
            raise SystemExit(result.stderr or "The zoomed fight did not finish the pixel check.")


if __name__ == "__main__":
    main()
