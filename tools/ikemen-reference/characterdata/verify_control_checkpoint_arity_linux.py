"""Observe CtrlSet and StateTypeSet state and packet length through real checkpoints."""
import os
from pathlib import Path
import shutil

from verify_checkpoint_helper_linux import main, witness
from verify_shader_checkpoint_arity_linux import fixture as shader_fixture

CASES = ("zss-ctrl", "cns-ctrl", "zss-ctrl-invalid", "cns-ctrl-no-change", "zss-ctrl-skipped",
         "zss-statetype", "cns-statetype", "zss-statetype-invalid", "zss-statetype-redirect-only",
         "zss-statetype-empty", "cns-statetype-skipped")
COLD = {"zss-ctrl", "cns-ctrl", "zss-ctrl-invalid", "cns-ctrl-no-change",
        "zss-statetype", "cns-statetype", "zss-statetype-invalid", "zss-statetype-redirect-only"}
CHECK = '''PrintToConsole {
    text: "control-arity ctrl=%d crouch=%d attack=%d effects=%d/%d";
    params: Floor(Ctrl), Floor(StateType = C), Floor(MoveType = A), Var(35), Var(36);
}'''


def fixture(case):
    script, tape, gobs = shader_fixture("checkpoint-shader-wide-last")
    # Give the fixture a stable stock standing and controlled state without input-dependent transitions.
    script = script.replace("    if InputTime(w) = 1 {", "    if InputTime(x) = 1 { ChangeState { value: 1822; } }\n    if InputTime(w) = 1 {")
    initial_ctrl = int("statetype" not in case)
    script += f"\n[Statedef 1822; type: S; movetype: I; physics: N; ctrl: {initial_ctrl};]\n"
    state = "StateTypeSet { movetype: A; physics: N; statetype: C; }"
    ctrl = "CtrlSet { value: (Var(36) := 2) - 2; }"
    tails = {
        "zss-ctrl": ctrl,
        "zss-ctrl-invalid": "CtrlSet { value: (Var(36) := 2); redirectid: (Var(35) := 9009); }",
        "zss-ctrl-skipped": f"if 0 {{ {ctrl} }}",
        "zss-statetype": state,
        "zss-statetype-invalid": "StateTypeSet { statetype: C; movetype: A; redirectid: (Var(35) := 9009); }",
        "zss-statetype-redirect-only": "StateTypeSet { redirectid: (Var(35) := ID); }",
        "zss-statetype-empty": "StateTypeSet {}",
    }
    if case in tails:
        script = script.replace('shader: "";  }', 'shader: "";  }\n        ' + tails[case])
    script = script.replace("Var(32) := 99;", CHECK + f"""
        CtrlSet {{ value: {initial_ctrl}; }}
        StateTypeSet {{ statetype: S; movetype: I; physics: N; }}
        Var(35) := 91;
        Var(36) := 92;
        Var(32) := 99;""")
    script = script.replace('PrintToConsole { text: "arity-fixture second',
                            CHECK + '\n        PrintToConsole { text: "arity-fixture second')
    if case in COLD:
        gobs["second.gob"] = {"exact_only": 7, "known_bonus": 21}
    return script, tape, gobs


def cns(case):
    if not case.startswith("cns"):
        return ""
    ctrl = "ctrl" in case
    kind = "CtrlSet" if ctrl else "StateTypeSet"
    condition = 0 if case.endswith("skipped") else 1
    fields = "value = (Var(36) := 2) - 2" if case == "cns-ctrl" else "value = (Var(36) := 2) - 1" if ctrl else \
        "movetype = A\nphysics = N\nvalue = C"
    return f"""[Statedef -2]
[State -2, control]
type = {kind}
triggerall = RoundState = 2 && TeamSide = 1 && InputTime(w) = 1
trigger1 = {condition}
{fields}
"""


def observed(case, console, engine):
    events = witness("checkpoint-restore", console, engine)
    marks = {
        "zss-ctrl": "0/0/0/0/2", "cns-ctrl": "0/0/0/0/2",
        "zss-ctrl-invalid": "1/0/0/9009/0", "cns-ctrl-no-change": "1/0/0/0/2",
        "zss-statetype": "0/1/1/0/0", "cns-statetype": "0/1/1/0/0",
        "zss-statetype-invalid": "0/0/0/9009/0",
    }.get(case, "0/0/0/0/0" if "statetype" in case else "1/0/0/0/0")
    values = [line for line in console.splitlines() if line.startswith("control-arity ")]
    if case == "zss-statetype-redirect-only":
        expected_prefix = "control-arity ctrl=0 crouch=0 attack=0 effects="
        receiver_ids = [line.removeprefix(expected_prefix).split("/")[0] for line in values]
        if len(values) != 2 or any(not line.startswith(expected_prefix) or not line.endswith("/0") for line in values) or \
           len(set(receiver_ids)) != 1 or not receiver_ids[0].isdigit() or int(receiver_ids[0]) <= 0:
            raise ValueError(f"Bare valid redirect was not evaluated and rewound: {values}")
        # Runtime IDs differ between independently loaded engines; prove identity in the script,
        # then compare the normalized successful positive ID witness.
        return [events, [expected_prefix + "valid/0"] * 2]
    ctrl, crouch, attack, redirect, effect = marks.split("/")
    if values != [f"control-arity ctrl={ctrl} crouch={crouch} attack={attack} effects={redirect}/{effect}"] * 2:
        raise ValueError(f"Control state did not match and rewind: {values}")
    return [events, values]


def copy_private_fixture(source, destination):
    if Path(source).suffix.lower() in {".sff", ".snd", ".air"}:
        return os.link(source, destination)
    return shutil.copy2(source, destination)


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, cns, copy_private_fixture))
