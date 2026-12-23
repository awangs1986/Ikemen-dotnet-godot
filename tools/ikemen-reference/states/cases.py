"""Original reference walker plus controlled, textual CNS/CMD variations for ticket 13."""

from pathlib import Path
import shutil

HERE = Path(__file__).resolve().parent
REFERENCE = HERE.parent
ROSTER = Path("chars/reference-walker")
CASES = ("walking", "speed", "script-walk", "script-gate", "ordered", "named-state")

NO_HARDCODED = """
[Statedef -2]
[State -2, disable the engine's default movement]
type = AssertSpecial
trigger1 = 1
flag = nohardcodedkeys
"""

BUTTON = """
[Command]
name = "step"
command = a
time = 1
buffer.time = 1
"""

ENTER = """
[State -1, scripted button step]
type = ChangeState
triggerall = RoundState = 2
triggerall = StateNo = 0
trigger1 = command = "step"
trigger1 = Ctrl
value = 207

[Statedef -3]
[State -3, seed before -2]
type = VelSet
trigger1 = StateNo = 207
trigger1 = Time = 1
x = 1

[Statedef -2]
[State -2, read -3 output]
type = VelSet
trigger1 = StateNo = 207
trigger1 = Vel X = 1
x = 3
"""

STATES = """
[Statedef 207]
type = S
movetype = I
physics = N
anim = 0
ctrl = 0
velset = 0, 0

[State 207, grant]
type = CtrlSet
trigger1 = Time = 0
value = 1

[State 207, use new control in the alternate trigger group]
type = VelSet
triggerall = Ctrl
triggerall = RoundState = 2
trigger1 = Vel X = 99
trigger1 = Time = 99
trigger2 = StateNo = 207
trigger2 = Ctrl
persistent = 0
x = Const(velocity.walk.fwd.x) + 1.25
x = P2Dist X ; the duplicate parameter is ignored before expression compilation

[State 207, use new speed in the same tick]
type = ChangeAnim
trigger1 = Time = 0
trigger1 = Vel X > 3
value = 20

[State 207, transfer]
type = ChangeState
trigger1 = Time >= 2
value = 208

[State 207, skipped after the transition]
type = VelSet
trigger1 = 1
trigger1 = Time >= 2
x = 99

[Statedef 208]
type = S
ctrl = 0
velset = -100, 0

[State 208, nested transfer]
type = ChangeState
trigger1 = Time = 0
value = 0
"""

OBSERVE = """
[Statedef +1]
[State +1, record state evaluation after all root controllers]
type = PrintToConsole
trigger1 = TeamSide = 1
text = "CNS13 %d %d %d %d %d %d %f %f %f"
params = GameTime, RoundState, StateNo, Time, Anim, Ctrl, Vel X, Vel Y, Vel Z
"""


def prepare(root, name, observe=False):
    shutil.copytree(REFERENCE / "fixture", root)
    cmd = root / ROSTER / "walker.cmd"
    cns = root / ROSTER / "walker.cns"
    if name == "speed":
        cns.write_text(cns.read_text().replace("walk.fwd = 2.75", "walk.fwd = 4.25 units"))
    if name in ("script-walk", "script-gate"):
        cmd.write_text(cmd.read_text() + NO_HARDCODED)
        if name == "script-gate":
            cmd.write_text(cmd.read_text().replace('trigger1 = command = "holdfwd"',
                                                    'trigger1 = command = "holdfwd"\ntrigger1 = Time > 999'))
    if name in ("ordered", "named-state"):
        cmd.write_text(cmd.read_text().replace("[Statedef -1]", BUTTON + "\n[Statedef -1]") + ENTER)
        cns.write_text(cns.read_text() + STATES)
        if name == "named-state":
            cns.write_text(cns.read_text().replace("[Statedef 207]",
                "[Constants]\nexample.step = 207\n\n[Statedef const(example.step)]"))
            cmd.write_text(cmd.read_text().replace("value = 207", "value = const(example.step)"))
    if observe:
        cmd.write_text(cmd.read_text() + OBSERVE)


def inputs(name):
    if name in ("ordered", "named-state"):
        return [[v, 0] for v in (0, 16, 0, 0, 0, 0, 16, 0, 0, 0)]
    return [[0, 0]] * 6 + [[8, 0]] * 8 + [[0, 0]] * 4
