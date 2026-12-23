"""Exercise DEF and SFF stage art through the desktop quick-match entrance."""

import argparse
from pathlib import Path
import os
import subprocess
import sys
import tempfile
from zipfile import ZipFile

from check_arcade_flow import SAMPLE
from check_selection_graphics import archive, solid


BACKGROUND = """
[Reflection]
intensity = 128

[BGdef]
spr = stage-art.sff

[BG scenic background]
type = normal
spriteno = 0, 0
start = -160, 0

[BG parallax floor]
type = parallax
spriteno = 1, 0
start = 0, 140
width = 24, 48

[BG raster-scaled floor]
type = parallax
spriteno = 3, 0
start = 94, 105
xscale = 1, 1.5

[BG front]
type = normal
spriteno = 2, 0
start = 2, 147
layerno = 1
"""


def prepare(game, reflect=True):
    subprocess.run([sys.executable, SAMPLE / "prepare_duel.py", game], check=True, timeout=30)
    stage = game / "stages/robot-duel.def"
    background = BACKGROUND if reflect else BACKGROUND.replace("intensity = 128", "intensity = 0", 1)
    stage.write_text(stage.read_text().replace("[BGDef]\ndebugbg = 0", background.strip(), 1))
    (stage.parent / "stage-art.sff").write_bytes(archive([
        solid(0, 0, 320, 240, (51, 107, 163)),
        solid(1, 0, 24, 30, (211, 91, 33)),
        solid(2, 0, 5, 7, (39, 213, 93)),
        solid(3, 0, 12, 20, (165, 53, 117)),
    ]))


def prepare_mutation(game, controller=False):
    subprocess.run([sys.executable, SAMPLE / "prepare_duel.py", game], check=True, timeout=30)
    stage = game / "stages/robot-duel.def"
    stage.write_text(stage.read_text().replace("[BGDef]\ndebugbg = 0", """
[BGDef]
spr = stage-art.sff

[BG backdrop]
type = normal
spriteno = 0, 0
start = -160, 0

[BG column]
type = anim
actionno = 0
start = -110, 70
id = 101

[BG banner]
type = normal
spriteno = 3, 0
start = -70, 70
id = 50

[Begin Action 0]
1,0, 0,0, -1

[Begin Action 1]
2,0, 0,0, 1
2,1, 0,0, -1
""".strip(), 1))
    (stage.parent / "stage-art.sff").write_bytes(archive([
        solid(0, 0, 320, 240, (51, 107, 163)),
        solid(1, 0, 20, 20, (53, 172, 211)),
        solid(2, 0, 20, 20, (211, 91, 33)),
        solid(2, 1, 20, 20, (165, 53, 117)),
        solid(3, 0, 20, 20, (39, 213, 93)),
    ]))
    fighter = game / "chars/hit-confirm"
    (fighter / "stage-probe.def").write_text((fighter / "robot.def").read_text().replace(
        "st4 = round.cns", "st4 = round.cns\nst5 = stage-probe.zss"))
    script = """
[StateDef -4]
if GameTime = 20 {
    ModifyStageBG { ID: 101; actionno: 1; }
    ModifyStageBG { ID: 50; trans: addalpha; alpha: 0, 256; }
}
"""
    if controller:
        stage.write_text(stage.read_text() + """
[BGCtrlDef Banner]
ctrlid = 50
[BGCtrl Banner]
type = Enable
value = 1
time = 0, 9999
sctrlid = 301
""")
        script = script.replace("ModifyStageBG { ID: 50; trans: addalpha; alpha: 0, 256; }",
                                "ModifyBGCtrl { ID: 301; value: 0; }")
        script += "if GameTime = 21 { ModifyBGCtrl { ID: 301; value: 1; } }\n"
    (fighter / "stage-probe.zss").write_text(script)


def check_mutation(godot, output, controller=False):
    output = output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="fight-stage-mutation-") as temporary:
        game = Path(temporary)
        prepare_mutation(game, controller)
        flag = "--background-control-check" if controller else "--background-mutation-check"
        command = [godot, "--path", SAMPLE, "--fixed-fps", "60", "--audio-driver", "Dummy",
                   "res://tests/FightStageCheck.tscn", "--", "--ikemen-root", game,
                   "-p1", "hit-confirm/stage-probe.def", "-p2", "hit-confirm/robot.def",
                   "-s", "stages/robot-duel.def", "-rounds", "1", "-time", "9",
                   "-width", "320", "-height", "240", flag, output]
        completed = subprocess.run(command, check=True, capture_output=True, text=True, timeout=40)
        expected = "PASS stage pixels through a scheduled Enable" if controller else "PASS gold stage pixels"
        if expected not in completed.stdout:
            raise AssertionError("The fight did not reach the stage mutation checkpoints.")
        print(completed.stdout, end="")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--without-reflections", action="store_true")
    variants = parser.add_mutually_exclusive_group()
    variants.add_argument("--mutation-output", type=Path)
    variants.add_argument("--control-output", type=Path)
    args = parser.parse_args()
    if args.mutation_output or args.control_output:
        check_mutation(args.godot, args.mutation_output or args.control_output, bool(args.control_output))
        return
    bundle = SAMPLE.parents[1] / ".scratch/ikemen-godot-port/evidence/61/windows-x64/evidence.zip"
    with tempfile.TemporaryDirectory(prefix="fight-stage-") as temporary, ZipFile(bundle) as evidence:
        game = Path(temporary)
        prepare(game, reflect=not args.without_reflections)
        tape = game / "keyboard.json"
        tape.write_bytes(evidence.read("reference/keyboard.json"))
        trace = game / "battle.json"
        command = [args.godot, "--path", SAMPLE, "--fixed-fps", "60", "--audio-driver", "Dummy",
                   "res://tests/FightStageCheck.tscn", "--", "--ikemen-root", game,
                   "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
                   "-p1.ai", "0", "-p2.ai", "0", "-rounds", "2", "-draws", "0", "-time", "99",
                   "-p1.pal", "1", "-p2.pal", "2", "-width", "320", "-height", "240",
                   "-ikemen-input", tape, "-ikemen-trace", trace]
        if args.without_reflections:
            command.append("--without-reflections")
        completed = subprocess.run(command, check=True, capture_output=True, text=True, timeout=40)
        if "PASS authored fight stage" not in completed.stdout:
            raise AssertionError("The fight did not reach the graphical stage checkpoints.")
        assert trace.read_bytes() == evidence.read("raw/final-keys-30/battle.json"), (
            "The stage art changed the 343-frame fight trace.")
        print(completed.stdout, end="")
        print("PASS authored stage art preserves the 343-frame fight trace")


if __name__ == "__main__":
    try:
        main()
    except subprocess.CalledProcessError as error:
        print(error.stdout or "", end="")
        print(error.stderr or "", end="", file=sys.stderr)
        raise
