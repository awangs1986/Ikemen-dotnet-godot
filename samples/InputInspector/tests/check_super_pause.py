"""Read rendered pixels during an independently authored SuperPause fixture."""

import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile

from check_arcade_flow import SAMPLE
from check_selection_graphics import archive, solid


def prepare(root):
    source = SAMPLE.parents[1] / "tools/ikemen-reference/fixture"
    shutil.copytree(source, root, dirs_exist_ok=True)
    stage = root / "stages/reference-flat.def"
    stage.write_text(stage.read_text() + """
spr = super-pause-stage.sff
bgclearcolor = 15,27,39

[BG backdrop]
type = normal
spriteno = 0,0
start = -145,0

[BG additive tile]
type = normal
spriteno = 1,0
start = -130,140
trans = addalpha
alpha = 128,128

[Reflection]
intensity = 128
""")
    (stage.parent / "super-pause-stage.sff").write_bytes(archive([
        solid(0, 0, 290, 240, (80, 120, 160)),
        solid(1, 0, 18, 16, (90, 40, 110)),
    ]))
    fighter = root / "chars/reference-walker"
    (fighter / "walker.air").write_text("""[Begin Action 0]
0,0,0,-16,-1

[Begin Action 900]
900,0,0,0,-1,,A

[Begin Action 901]
0,1,0,-16,1
0,0,12,-16,-1
""")
    (fighter / "walker.sff").write_bytes(archive([
        solid(0, 0, 8, 16, (210, 130, 70)),
        solid(0, 1, 8, 16, (70, 180, 210)),
        solid(900, 0, 10, 8, (60, 35, 20)),
    ]))
    states = fighter / "walker.cns"
    states.write_text(states.read_text() + """
[Statedef -3]
[State -3, Draw a test spark in each player's space]
type = Explod
trigger1 = RoundState = 2 && Time = 4
id = 80
anim = 900
postype = p1
pos = 24,-90
removetime = -1

[State -3, Draw an additive projectile in each player's space]
type = Projectile
trigger1 = RoundState = 2 && Time = 4
projid = 81
projanim = 900
projremovetime = -1
projremove = 0
offset = 36,-80
attr = S,SP

[State -3, Start a four-tick SuperPause]
type = SuperPause
trigger1 = TeamSide = 1 && RoundState = 2 && Time = 6
time = 4
anim = -1

[State -3, Change the body artwork after SuperPause]
type = ChangeAnim
trigger1 = TeamSide = 1 && RoundState = 2 && Time = 12
value = 901
""")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.environ.get("GODOT_MONO", "godot"))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="fight-super-pause-") as temporary:
        root = Path(temporary)
        prepare(root)
        subprocess.run([args.godot, "--path", SAMPLE, "--resolution", "320x240", "--audio-driver", "Dummy",
                        "res://tests/FightSuperPauseCheck.tscn", "--", root], check=True, timeout=30)


if __name__ == "__main__":
    main()
