"""Render mirrored life-bar shear at two Fight DEF scales with the existing quick-match tape."""

import argparse
import os
from pathlib import Path
import re
import shutil
import struct
import subprocess
import sys
import tempfile
from zipfile import ZipFile

from check_arcade_flow import SAMPLE
from check_selection_graphics import archive, solid


BASE_STYLE = """[Lifebar]
p1.pos = 80,50
p1.range.x = -11,10
p1.front.spr = 6200,0
p1.front.xshear = 2
p2.pos = 200,50
p2.range.x = -2,14
p2.front.anim = 9650
p2.front.facing = -1
p2.front.xshear = -2
"""
LARGE_STYLE = """[Lifebar]
p1.pos = 160,100
p1.range.x = -22,21
p1.front.spr = 6200,0
p1.front.scale = 2,2
p1.front.xshear = 2
p2.pos = 400,100
p2.range.x = -4,29
p2.front.anim = 9650
p2.front.scale = 2,2
p2.front.facing = -1
p2.front.xshear = -2
"""


def prepare_shear(game, tape, large=False, shear=True):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    fight = game / "reference/fight.def"
    definition = fight.read_text().replace("spr =\n", "sff = life-shear.sff\n", 1)
    style = LARGE_STYLE if large else BASE_STYLE
    if large:
        definition = definition.replace("localcoord = 320,240", "localcoord = 640,480")
    if not shear:
        style = re.sub(r"(?m)^.*\.xshear =.*\n", "", style)
    fight.write_text(definition.replace("[Lifebar]", style, 1) + "\n[Begin Action 9650]\n6200,1,3,-2,-1\n")
    sff = archive([
        solid(6200, 0, 14, 8, (73, 213, 112)),
        solid(6200, 1, 14, 8, (88, 130, 236)),
    ])
    for sprite in range(2):
        struct.pack_into("<hh", sff, 512 + 28 * sprite + 8, 3, 2)
    (fight.parent / "life-shear.sff").write_bytes(sff)
    (game / "keyboard.json").write_bytes(tape)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--negative", action="store_true", help="Omit DEF shear and require the pixel test to reject it.")
    args = parser.parse_args()
    baseline = SAMPLE.parents[1] / ".scratch/ikemen-godot-port/evidence/61/windows-x64/evidence.zip"
    with ZipFile(baseline) as old, tempfile.TemporaryDirectory(prefix="fight-hud-shear-") as temp:
        for large in (False, True):
            game = Path(temp) / ("half" if large else "full")
            prepare_shear(game, old.read("reference/keyboard.json"), large, shear=not args.negative)
            options = ["-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
                       "-p1.ai", "0", "-p2.ai", "0", "-rounds", "2", "-draws", "0", "-time", "99",
                       "-p1.pal", "1", "-p2.pal", "2", "-width", "320", "-height", "240",
                       "-ikemen-input", str(game / "keyboard.json"), "-ikemen-trace", str(game / "battle.json")]
            run = subprocess.run([args.godot, "--rendering-method", "gl_compatibility", "--audio-driver", "Dummy",
                "--path", str(SAMPLE), "--fixed-fps", "60", "res://tests/FightHudCheck.tscn", "--",
                "--ikemen-root", str(game), *options, "--check-life-shear",
                *(["--large-life-layout"] if large else [])], capture_output=True, text=True, timeout=40)
            print(run.stdout, end="")
            print(run.stderr, end="")
            if args.negative:
                if run.returncode != 1 or "P1 lower edge" not in run.stderr:
                    raise AssertionError("Removing DEF shear should fail at the P1 lower edge.")
                print("PASS rejected the missing authored shear")
                return
            run.check_returncode()
            if "PASS mirrored authored life-bar shear" not in run.stdout:
                raise AssertionError("Godot did not validate the HUD pixel checkpoints.")
            if (game / "battle.json").read_bytes() != old.read("raw/final-keys-30/battle.json"):
                raise AssertionError("The graphical case changed the 343-frame fight trace.")
            if args.evidence:
                args.evidence.mkdir(parents=True, exist_ok=True)
                shutil.copy2(game / "000-shear.png", args.evidence / (game.name + ".png"))
            print(f"PASS {game.name} layout shear preserves the 343-frame trace")


if __name__ == "__main__":
    main()
