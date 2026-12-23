"""Verify flat-stage Projectile hits, impact sparks and a two-owner clash through Godot."""

import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from check_arcade_flow import SAMPLE
from check_selection_graphics import archive, solid


STATES = """
[Statedef -3]
[State -3, Author projectile]
type = Projectile
triggerall = RoundState = 2
trigger1 = Time = 4
projid = 26
projanim = F930
projhitanim = F931
projremanim = F931
projcancelanim = F932
projscale = 1, 1
projremove = 1
projremovetime = 12
velocity = 10, 0, 0
remvelocity = 0, 0, 0
accel = 0, 0, 0
velmul = 1, 1, 1
projhits = 1
projmisstime = 0
projpriority = 1
projsprpriority = 3
projedgebound = 40
projstagebound = 40
projheightbound = -240, 0
projdepthbound = 0
postype = p1
offset = 20, -15, 0
projshadow = -1
attr = S, SP
animtype = Hard
damage = 30, 7
guardflag = M
priority = 5
pausetime = 0, 3
sparkno = F933
sparkxy = 4, Cond((Time = 4), -13, 0)
ground.type = High
ground.slidetime = 6
ground.hittime = 9
ground.velocity = -1
guard.velocity = -1
air.velocity = -2, -3
airguard.velocity = -1, -1
getpower = 0
"""

AIR = """
[Begin Action 930]
Clsn1Default: 1
Clsn1[0] = 0,-4,8,4
Clsn2Default: 1
Clsn2[0] = -3,-3,3,3
930,0,0,0,1
930,1,0,0,1
[Begin Action 931]
930,2,0,0,2
[Begin Action 932]
930,3,0,0,2
[Begin Action 933]
930,4,0,0,1
930,5,0,0,1
"""


def prepare(game, clash=False, no_attack_box=False, mirrored=False):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    facing = -1 if mirrored else 1
    states = STATES if clash else STATES.replace("trigger1 = Time = 4",
                                                f"trigger1 = Time = 4\ntrigger1 = Facing = {facing}")
    with (game / "chars/hit-confirm/round.cns").open("a", encoding="utf-8") as target:
        target.write(states)
    reference = game / "reference"
    fight = reference / "fight.def"
    definition = fight.read_text(encoding="utf-8").replace("[Files]", "[Files]\nfightfx.air = shots.air\nfightfx.sff = shots.sff", 1)
    fight.write_text(definition, encoding="utf-8")
    air = AIR if not no_attack_box else AIR.replace("Clsn1Default: 1\nClsn1[0] = 0,-4,8,4\n", "")
    (reference / "shots.air").write_text(air, encoding="utf-8")
    (reference / "shots.sff").write_bytes(archive([
        solid(930, 0, 12, 7, (51, 209, 165)),
        solid(930, 1, 12, 7, (102, 180, 225)),
        solid(930, 2, 12, 7, (226, 116, 65)),
        solid(930, 3, 12, 7, (208, 72, 170)),
        solid(930, 4, 6, 6, (254, 200, 40)),
        solid(930, 5, 6, 6, (245, 245, 97)),
    ]))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--negative", action="store_true")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-projectile-check-") as temporary:
        root = Path(temporary)
        for case in (["no-clsn1"] if args.negative else ["contact", "mirrored", "clash"]):
            game = root / case
            prepare(game, clash=case == "clash", no_attack_box=args.negative, mirrored=case == "mirrored")
            try:
                cmd = [args.godot, "--path", str(SAMPLE), "--fixed-fps", "60",
                       "res://tests/FightProjectileCheck.tscn", "--", "--ikemen-root", str(game),
                       "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
                       "-width", "320", "-height", "240", "-ikemen-seed", "783"]
                if case == "clash":
                    cmd.append("--projectile-clash-check")
                if case == "mirrored":
                    cmd.append("--projectile-mirror-check")
                result = subprocess.run(cmd, capture_output=True, text=True, timeout=40)
                print(result.stdout, end="")
                print(result.stderr, end="")
                if args.negative:
                    if result.returncode != 1 or "frame 6: expected a projectile contact" not in result.stderr:
                        raise SystemExit("Removing the Projectile attack box did not fail the expected hit frame.")
                    print("PASS rejected the Projectile with no AIR attack box")
                elif result.returncode or "PASS authored Projectile" not in result.stdout:
                    raise SystemExit(f"Projectile {case} verification did not finish.")
            finally:
                if args.evidence:
                    evidence = args.evidence / case
                    evidence.mkdir(parents=True, exist_ok=True)
                    for path in sorted(game.glob("projectile-*")):
                        shutil.copy2(path, evidence / path.name)


if __name__ == "__main__":
    main()
