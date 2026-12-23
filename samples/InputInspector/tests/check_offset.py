"""Check the authored Offset pulse on 2D fighters through the desktop game."""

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
if RoundState = 2 {
    let recover = var(55);
    var(55) := $recover + 1;
    if $recover = 0 {
        ChangeAnim { value: 990 }
    }
    if TeamSide = 1 && $recover < 5 && ($recover % 2) = 0 {
        if $recover % 4 {
            Offset { x: -Const240p(1) }
        } else {
            Offset { x: Const240p(1) }
        }
    }
    if TeamSide = 1 && $recover = 0 {
        Offset { y: Const240p(-5) }
    }
    if TeamSide = 2 && $recover = 2 {
        Offset { x: 6 }
    }
}
"""


def prepare(game):
    subprocess.run([sys.executable, SAMPLE / "prepare_duel.py", game], check=True, timeout=30)
    fighter = game / "chars/hit-confirm/robot.def"
    fighter.write_text(fighter.read_text().replace("st4 = round.cns", "st4 = round.cns\nst5 = offset.zss"))
    fighter.with_name("offset.zss").write_text(STATES)
    with fighter.with_name("robot.air").open("a") as air:
        air.write("\n[Begin Action 990]\n990,0,0,-20,-1\n")
    fighter.with_name("robot.sff").write_bytes(archive([solid(990, 0, 13, 9, (229, 86, 177))]))
    stage = game / "stages/robot-duel.def"
    stage.write_text(stage.read_text().replace("[BGDef]\ndebugbg = 0",
                                              "[BGdef]\nspr = offset-stage.sff\nbgclearcolor = 17,31,49", 1))
    (stage.parent / "offset-stage.sff").write_bytes(archive([solid(0, 0, 1, 1, (17, 31, 49))]))
    fight = game / "reference/fight.def"
    fight.write_text(fight.read_text().replace("[Round]", "[Round]\nfadein.time = 0", 1))
    tape = game / "offset-input.json"
    tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * 12}) + "\n")
    return tape


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path, required=True)
    args = parser.parse_args()
    args.evidence.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="fight-offset-") as temporary:
        game = Path(temporary)
        tape = prepare(game)
        cmd = [args.godot, "--path", SAMPLE, "--fixed-fps", "60", "--audio-driver", "Dummy",
               "res://tests/FightStageCheck.tscn", "--", "--ikemen-root", game,
               "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
               "-p1.ai", "0", "-p2.ai", "0", "-width", "320", "-height", "240",
               "-ikemen-input", tape, "--scripted-offset-check", args.evidence.resolve()]
        result = subprocess.run(cmd, capture_output=True, text=True, timeout=40)
        print(result.stdout, end="")
        print(result.stderr, end="", file=sys.stderr)
        if result.returncode or "PASS scripted Offset pixels" not in result.stdout:
            raise SystemExit("The scripted Offset checks did not finish.")


if __name__ == "__main__":
    main()
