"""Portable inputs for the match-step comparison. The Go-only log reads RunOrder before state controllers."""
from pathlib import Path
import shutil

REFERENCE = Path(__file__).resolve().parents[1]
FIGHTER = "chars/reference-walker/reference-walker.def"
CASES = {
    "opposed": (1729, [[0, 0]] * 2 + [[8, 4]] * 4 + [[8, 0]] * 2 + [[0, 4]] * 2 + [[0, 0]] * 3),
    "scaled-intro": (853, [[0, 0], [8, 4], [8, 4], [0, 4], [8, 0], [0, 0]]),
    "shared-rng": (19583, [[0, 0], [0, 16], [0, 0], [0, 0], [0, 0], [16, 0], [0, 0], [0, 0], [0, 0]]),
}


def prepare(root, name, observe=False):
    shutil.copytree(REFERENCE / "fixture", root)
    char = root / "chars/reference-walker"
    cmd = char / "walker.cmd"
    cns = char / "walker.cns"
    if name == "scaled-intro":
        fight = root / "reference/fight.def"
        fight.write_text(fight.read_text().replace("start.waittime = 1", "start.waittime = 3")
                         .replace("ctrl.time = 2", "ctrl.time = 5")
                         .replace("callfight.time = 1", "round.time = 2\ncallfight.time = 3"))
        stage = root / "stages/reference-flat.def"
        stage.write_text(stage.read_text().replace("localcoord = 320,240", "localcoord = 640,480")
                         .replace("p1startx = -60", "p1startx = -90").replace("p2startx = 60", "p2startx = 106"))
        cns.write_text(cns.read_text().replace("life = 1000", "life = 917").replace("walk.fwd = 2.75", "walk.fwd = 2.125"))
    if name == "shared-rng":
        cmd.write_text('[Command]\nname = "attack"\ncommand = a\ntime = 1\n\n' + cmd.read_text() + '''
[State -1, attack]
type = ChangeState
triggerall = RoundState = 2
trigger1 = command = "attack"
value = 200

[Statedef -2]
[State -2, one draw per player per playable tick]
type = VelSet
trigger1 = RoundState = 2
x = (random % 9) * 0.0625
''')
        with cns.open("a") as stream:
            stream.write('''
[Statedef 200]
type = S
movetype = A
physics = N
anim = 20
ctrl = 0
[State 200, recover]
type = ChangeState
trigger1 = time >= 2
value = 0
''')
    if observe:
        # A separate negative state runs before -2. The expressions only read original state.
        with cmd.open("a") as stream:
            stream.write('''
[Statedef -3]
[State -3, observer]
type = PrintToConsole
trigger1 = 1
text = "MATCH14 %d %d %d %d"
params = GameTime, RoundState, TeamSide, RunOrder
''')

if __name__ == "__main__":
    import argparse
    import json

    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--case", choices=CASES, required=True)
    parser.add_argument("--game", type=Path, required=True)
    parser.add_argument("--input", type=Path, required=True)
    args = parser.parse_args()
    prepare(args.game, args.case)
    seed, frames = CASES[args.case]
    args.input.write_text(json.dumps({"schema": 1, "seed": seed, "inputs": frames}) + "\n")
