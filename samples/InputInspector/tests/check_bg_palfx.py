"""Check authored 2D BgPalFX through the desktop quick-match entrance."""

import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

from check_arcade_flow import SAMPLE
from check_selection_graphics import archive, solid

STATES = """[Statedef -3]
if TeamSide = 1 && RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        BgPalFX { time: 4; add: 10,20,30; mul: 256,128,256 }
        BgPalFX { id: 11; index: 1; time: 4; add: 100,100,100 }
        BgPalFX { id: 11; index: 2; time: 3; add: 0,20,0; mul: 128,256,256 }
        Pause { time: 2; movetime: 2; pausebg: 1 }
    }
    if var(55) = 2 {
        BgPalFX { index: 1; time: 2; add: 20,0,0 }
    }
    if var(55) = 6 {
        BgPalFX { id: 11; time: 1; invertall: 1 }
    }
}
"""

BACKGROUND = """[BGdef]
spr = palette-stage.sff
bgclearcolor = 12,22,32

[BG first scenery]
type = normal
id = 11
spriteno = 0,0
start = -150,60

[BG second scenery]
type = normal
id = 8
layerno = 1
spriteno = 1,0
start = -65,60

[BG position marker]
type = dummy
id = 11

[BG last scenery]
type = normal
id = 11
spriteno = 2,0
start = 30,60
"""


def prepare(game):
    subprocess.run([sys.executable, SAMPLE / "prepare_duel.py", game], check=True, timeout=30)
    stage = game / "stages/robot-duel.def"
    stage.write_text(stage.read_text().replace("[BGDef]\ndebugbg = 0", BACKGROUND.rstrip(), 1))
    (stage.parent / "palette-stage.sff").write_bytes(archive([
        solid(0, 0, 45, 35, (40, 80, 120)),
        solid(1, 0, 45, 35, (80, 120, 160)),
        solid(2, 0, 45, 35, (120, 160, 200)),
    ]))
    fight = game / "reference/fight.def"
    fight.write_text(fight.read_text().replace("[Round]", "[Round]\nfadein.time = 0", 1))
    fighter = game / "chars/hit-confirm/robot.def"
    fighter.write_text(fighter.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = palette.zss"))
    fighter.with_name("palette.zss").write_text(STATES)
    tape = game / "palette-input.json"
    tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * 14}) + "\n")
    return tape


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path, required=True)
    args = parser.parse_args()
    args.evidence.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="fight-bg-palette-") as temporary:
        game = Path(temporary)
        tape = prepare(game)
        cmd = [args.godot, "--path", SAMPLE, "--fixed-fps", "60", "--audio-driver", "Dummy",
               "res://tests/FightStageCheck.tscn", "--", "--ikemen-root", game,
               "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
               "-p1.ai", "0", "-p2.ai", "0", "-width", "320", "-height", "240",
               "-ikemen-input", tape, "--background-palette-check", args.evidence.resolve()]
        result = subprocess.run(cmd, capture_output=True, text=True, timeout=40)
        print(result.stdout, end="")
        print(result.stderr, end="", file=sys.stderr)
        if result.returncode or "PASS background palette clocks" not in result.stdout:
            raise SystemExit("The stage palette checks did not finish.")


if __name__ == "__main__":
    main()
