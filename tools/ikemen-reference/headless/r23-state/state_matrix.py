"""Walker fixtures for authored state, AIR and script-output controller branches."""
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent.parent))
import remap_matrix
import timing_matrix
import freeze_matrix

ARGUMENTS = ["-nojoy", "-nosound", "-config", "reference/config.ini"]
CASES = (
    "cns-active", "cns-short", "cns-deleted", "cns-write",
    "zss-active", "zss-short", "zss-deleted", "zss-write",
    "turn-legacy", "turn-ikemen", "turn-noautoturn", "turn-noface", "turn-deleted",
    "borrow-active", "borrow-false", "borrow-deleted",
    "print-active", "print-false", "print-deleted",
    "anim-active", "anim-missing", "anim-element", "anim-hitpause", "anim-blocked", "anim-deleted",
)


def candidate_arguments(_case):
    return [*ARGUMENTS, "-p2", "receiver/reference-walker.def", "-s", "stages/reference-flat.def",
            "-fight", "reference/fight.def", "-rounds", "1"]


def marker(label):
    return (
        f'PrintToConsole {{ text: "[r23state] {label} %d %d %d %d %d %d %d %d %v %v %v %v %v"; '
        "params: GameTime, PlayerNo, ID, StateNo, (StateOwner, ID), Facing, Anim, AnimElemNo(0), "
        "HitPauseTime, Var(10), Var(11), Var(12), Var(13); }"
    )


def role_script(case, player):
    family, arm = case.split("-")
    out = ["[Statedef -4]"]

    def emit(condition, action, hitpause=False):
        out.append(("ignoreHitPause " if hitpause else "") + f"if GameTime {condition} {{ {action} }}")

    emit(">= 5", marker("before"), True)
    if family in ("cns", "zss"):
        if family == "zss" and player == 1 and arm != "deleted":
            gate = "0 && " if arm == "short" else ""
            body = "Var(11) := 100;" if arm == "write" else "Null {}"
            emit(f"= 8 && {gate}(Var(10) := Var(10) + 1) > 0", body)
        if player == 1:
            emit("= 9", "Var(12) := 7;")
    elif family == "turn" and player == 1:
        emit("= 6", "ChangeState { value: 4879; }")
        emit("= 8", "Turn {}")
        if arm == "noautoturn":
            emit("= 8", "AssertSpecial { flag: NoAutoTurn; }")
        elif arm == "noface":
            emit("= 8", "AssertSpecial { flag: NoFaceP2; }")
        emit("= 8", marker("preturn"))
        if arm != "deleted":
            emit("= 8", "ChangeState { value: IfElse((Var(10) := Facing) != 0, 4881, 0); "
                 "ctrl: (Var(11) := Facing) > 0; anim: IfElse((Var(12) := Facing) > 0, 20, 0); }")
    elif family in ("borrow", "print"):
        emit("= 6", 'DisplayToClipboard { text: "CLIP-%d"; params: PlayerNo; }')
        if player == 1:
            emit("= 7", "SelfState { value: 4880; readplayerid: (P2, ID); }")
    elif family == "anim":
        if player == 1:
            if arm in ("hitpause", "blocked"):
                emit("= 7", freeze_matrix.ATTACK)
                emit("= 8", "ChangeAnim { value: F70; elem: 2; }", arm == "hitpause")
            elif arm != "deleted":
                emit("= 7", "ChangeAnim { value: F40; }")
                emit("= 8", "ChangeAnim { value: F70; }")
                if arm in ("missing", "element"):
                    elem = " elem: 2;" if arm == "element" else ""
                    emit("= 9", "ChangeAnim { value: F99;" + elem + " }")
                emit("= 11", "ChangeAnim { value: S0; }", True)
    emit(">= 5", marker("after"), True)
    if family in ("borrow", "print"):
        if player == 2:
            out.append("[Statedef 4880; type: S; movetype: I; physics: N; ctrl: 0;]")
            out.append("if Time = 1 {")
            out.append(marker("donor"))
            if family == "print" or arm == "active":
                out.append("SelfState { value: 4881; continue: 1; }")
            elif arm == "false":
                out.append("if 0 { SelfState { value: 4881; continue: 1; } }")
            out.append("Var(13) := 53;")
            if family != "print" or arm == "active":
                out.append(marker("caller"))
            elif arm == "false":
                out.append("if 0 { " + marker("caller") + " }")
            out.append("}")
        else:
            out.extend(("[Statedef 4881; type: S; movetype: I; physics: N; ctrl: 0;]",
                        "if Time = 0 { Var(12) := 77; " + marker("home") + " }"))
    return "\n".join(out) + "\n"


def cns_null(case):
    if not case.startswith("cns-") or case == "cns-deleted":
        return b""
    kind = "VarSet" if case == "cns-write" else "Null"
    gate = "0 && " if case == "cns-short" else ""
    return f"""
[Statedef -2]
[State -2, expression and body]
type = {kind}
triggerall = GameTime = 8
trigger1 = {gate}(Var(10) := Var(10) + 1) > 0
v = 11
value = (Var(13) := 100)
""".encode()


TURN_STATES = b"""
[Statedef 4879]
type = S
movetype = I
physics = N
ctrl = 1

[Statedef 4881]
type = S
movetype = I
physics = N
[State 4881, show what the new state sees]
type = VarSet
trigger1 = Time = 0
v = 13
value = Facing
"""
EFFECT_AIR = b"""
[Begin Action 40]
0,0,2,0,20
0,1,3,0,30
[Begin Action 70]
0,1,6,0,20
0,0,7,0,30
"""


def scene(case):
    tape = timing_matrix.scene("loop-active")
    tape.update(id="r23state-" + case, observe_sprite_selection=True)
    return tape


def prepare(game, case, bundle):
    if case not in CASES:
        raise ValueError(case)
    timing_matrix.prepare(game, "loop-active", bundle)
    family, arm = case.split("-")
    for player, actor in enumerate(("reference-walker", "receiver"), 1):
        folder = game / "chars" / actor
        definition = folder / "reference-walker.def"
        if family == "turn" and arm != "ikemen" or family in ("borrow", "print"):
            definition.write_bytes(definition.read_bytes().replace(b"ikemenversion = 1.0\n", b""))
        (folder / "subjects.zss").write_bytes(role_script(case, player).encode())
        body = folder / "walker.cns"
        own = (cns_null(case) if player == 1 else b"") + (TURN_STATES if family == "turn" else b"")
        body.write_bytes(body.read_bytes() + freeze_matrix.REACT + own)
        air = folder / "walker.air"
        air.write_bytes(air.read_bytes() + freeze_matrix.AIR)
    fight = game / "reference/fight.def"
    contents = fight.read_bytes()
    if contents.count(b"[Files]\n") != 1:
        raise ValueError("Invalid fight assets")
    fight.write_bytes(contents.replace(b"[Files]\n", b"[Files]\nfightfx.sff = state.sff\nfightfx.air = state.air\n"))
    (fight.parent / "state.sff").write_bytes(remap_matrix.atlas(1))
    (fight.parent / "state.air").write_bytes(EFFECT_AIR)
    return scene(case)
