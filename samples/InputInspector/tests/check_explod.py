"""Check authored character and FightFX Explods through the 2D quick-match entry."""

import argparse
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys
import tempfile

from check_arcade_flow import SAMPLE
from check_arcade_palette_menu import indexed_archive, rgba_palette
from check_selection_graphics import archive, solid


STATES = """
[Statedef -3]
[State -3, Character effect]
type = Explod
triggerall = RoundState = 2
trigger1 = Time = 4
trigger1 = AnimElemTime(1) = 4
id = 72
anim = 900
postype = p1
pos = 18, -22
velocity = 2, -1
accel = 0, 1
removetime = 4

[State -3, Shared screen spark]
type = Explod
triggerall = RoundState = 2
trigger1 = Time = 4
trigger1 = Facing = 1
id = 73
anim = F901
postype = back
pos = 32, floor(screenpos y) - 80
sprpriority = 3

[State -3, Rotating screen effect]
type = Explod
trigger1 = RoundState = 2 && Time = 4 && Facing = 1
id = 74
anim = GO 904
postype = none
space = screen
pos = 55, 135
removetime = 2

[State -3, Turn the same effect around its axis]
type = ModifyExplod
trigger1 = RoundState = 2 && Time = 5 && Facing = 1
id = 74
angle = 90
scale = 2,1
sprpriority = 4

[State -3, Interpolated screen effect]
type = Explod
trigger1 = RoundState = 2 && Time = 4 && Facing = 1
id = 75
anim = F905
postype = none
space = screen
pos = 95, 105
sprpriority = 5

[State -3, Persistent effect]
type = Explod
triggerall = RoundState = 2
trigger1 = Time = 4
id = 77
anim = 902
postype = p1
removetime = -1

[State -3, Clear persistent effect]
type = RemoveExplod
triggerall = RoundState = 2
triggerall = NumExplod(77) = 1
trigger1 = Time = 6
trigger1 = Facing = 1
trigger2 = Time = 7
trigger2 = Facing = -1
id = 77
"""

SHADOWS = """
[State -3, Isolate effect masks]
type = AssertSpecial
trigger1 = 1
flag = noshadow

[State -3, stage shadow]
type = Explod
trigger1 = RoundState = 2 && Time = 4 && Facing = 1
id = 80
anim = F930
postype = none
pos = -28, -60
sprpriority = SprPriority + 1
removetime = 4
shadow = -1

[State -3, colored shadow]
type = Explod
trigger1 = RoundState = 2 && Time = 4 && Facing = 1
id = 81
anim = F930
postype = none
pos = 18, -60
removetime = 4
shadow = 32, 16, 8

[State -3, disabled shadow]
type = Explod
trigger1 = RoundState = 2 && Time = 4 && Facing = 1
id = 82
anim = F930
postype = none
pos = 40, -60
removetime = 4
shadow = 0
"""


def prepare_palettes(fighter):
    sprite_keys = set(re.findall(r"^\s*(\d+),\s*(\d+),", (fighter / "robot.air").read_text(), re.MULTILINE))
    sprites = [(int(group), int(number), 16, 16, bytes([1]) * 256) for group, number in sorted(sprite_keys)]
    palettes = [(1, 1, rgba_palette((180, 70, 110))), (1, 2, rgba_palette((24, 126, 200)))]
    (fighter / "robot.sff").write_bytes(indexed_archive(sprites, palettes))
    with (fighter / "round.cns").open("a", encoding="utf-8") as states:
        for index, x in enumerate((220, 248)):
            states.write(f"""
[State -3, Observe the effect palette after the character changes color]
type = Explod
trigger1 = RoundState = 2 && Time = 4 && Facing = 1
id = {93 + index}
anim = 900
ownpal = {index}
postype = none
space = screen
pos = {x}, 95
removetime = 4
""")
        states.write("""
[State -3, Remap the owner after both effects have spawned]
type = RemapPal
trigger1 = RoundState = 2 && Time = 5 && Facing = 1
source = 1,1
dest = 1,2

[State -3, Also change the shared palette effect for this frame]
type = PalFX
trigger1 = RoundState = 2 && Time = 5 && Facing = 1
time = 1
add = 40,0,0
""")


def prepare(game, shortened=False, shadows=False, own_palette=False):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    fighter = game / "chars/hit-confirm"
    with (fighter / "round.cns").open("a", encoding="utf-8") as states:
        states.write(STATES.replace("removetime = 4", "removetime = 3") if shortened else STATES)
        if shadows:
            states.write(SHADOWS)
    with (fighter / "robot.air").open("a", encoding="utf-8") as air:
        air.write("\n[Begin Action 900]\n0,0,0,0,2\n0,1,0,0,2\n[Begin Action 902]\n-1,0,0,0,-1\n")
    if own_palette:
        prepare_palettes(fighter)

    reference = game / "reference"
    fight = reference / "fight.def"
    definition = fight.read_text(encoding="utf-8").replace("[Files]\n", "[Files]\nfightfx.air = atlas.air\n"
                                                        "fightfx.sff = atlas.sff\n", 1)
    fight.write_text(definition, encoding="utf-8")
    air = """[Begin Action 901]
900,0,0,0,1
900,1,0,0,1

[Begin Action 905]
905,0,0,0,2, ,AS255D0
Interpolate Offset
Interpolate Scale
Interpolate Blend
905,0,16,0,1, ,AS127D0,3,1
"""
    (reference / "go.def").write_text(
        "[Info]\nprefix = GO\nfx.scale = 3\nlocalcoord = 640,480\n"
        "[Files]\nair = go.air\nsff = go.sff\n", encoding="utf-8")
    (reference / "go.air").write_text("[Begin Action 904]\n904,0,0,0,-1\n", encoding="utf-8")
    (reference / "go.sff").write_bytes(archive([solid(904, 0, 9, 7, (147, 235, 92))]))
    config = reference / "config.ini"
    config.write_text(config.read_text(encoding="utf-8").replace("Fx =\n", "Fx = go.def\n"), encoding="utf-8")
    config = game / "save/config.ini"
    config.write_text(config.read_text(encoding="utf-8").replace("Fx =\n", "Fx = go.def\n"), encoding="utf-8")
    sprites = [
        solid(900, 0, 9, 7, (196, 70, 211)),
        solid(900, 1, 9, 7, (57, 198, 177)),
        solid(904, 0, 9, 7, (217, 104, 52)),
        solid(905, 0, 9, 7, (208, 160, 100)),
    ]
    if shadows:
        air += "\n[Begin Action 930]\n930,0,0,0,-1\n"
        pixels = b"".join(bytes((250, 228, 174, 255)) * 8 + bytes(4 * 4) for _ in range(12))
        sprites.append((930, 0, 12, 12, pixels))
        stage = game / "stages/robot-duel.def"
        stage.write_text(stage.read_text().replace("[Shadow]\nintensity = 0", "[Shadow]\n"
                         "intensity = 128\ncolor = 0,0,0\nyscale = 0.5\nfade.range = -100,-20")
                         .replace("[BGDef]\ndebugbg = 0", "[BGdef]\nbgclearcolor = 35,51,56"))
    (reference / "atlas.air").write_text(air, encoding="utf-8")
    (reference / "atlas.sff").write_bytes(archive(sprites))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--negative", action="store_true")
    parser.add_argument("--shadows", action="store_true")
    parser.add_argument("--own-palette", action="store_true")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-explod-check-") as temporary:
        game = Path(temporary)
        prepare(game, args.negative, args.shadows, args.own_palette)
        try:
            cmd = [args.godot, "--path", str(SAMPLE), "--fixed-fps", "60",
                   "res://tests/FightExplodCheck.tscn", "--", "--ikemen-root", str(game),
                   "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
                   "-width", "320", "-height", "240", "-ikemen-seed", "783"]
            if args.shadows:
                cmd.append("--shadow-check")
            if args.own_palette:
                cmd.append("--own-palette-check")
            result = subprocess.run(cmd, capture_output=True, text=True, timeout=40)
            print(result.stdout, end="")
            print(result.stderr, end="")
            if args.negative:
                if result.returncode != 1 or "frame 3: expected 2 character effects, got 0" not in result.stderr:
                    raise SystemExit("Shortening remover time did not fail its expected frame.")
                print("PASS rejected the shortened authored Explod lifetime on frame 3")
            elif result.returncode or "PASS Explod ownership, timing, removal and rendered FightFX" not in result.stdout:
                raise SystemExit("Explod graph and runtime checks did not finish.")
        finally:
            if args.evidence:
                args.evidence.mkdir(parents=True, exist_ok=True)
                for frame in sorted(game.glob("explod-*")):
                    shutil.copy2(frame, args.evidence / frame.name)


if __name__ == "__main__":
    main()
