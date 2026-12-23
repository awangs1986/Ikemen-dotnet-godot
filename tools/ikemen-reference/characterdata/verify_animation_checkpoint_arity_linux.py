"""Compare ChangeAnim/2 real actions, early reads, and checkpoint packet width."""
import os
from pathlib import Path
import shutil

from verify_checkpoint_helper_linux import FILTERS, main, witness
from verify_shader_checkpoint_arity_linux import fixture as shader_fixture

CASES = ("zss-changeanim", "zss-changeanim2", "zss-other-slot", "zss-invalid-target",
         "zss-invalid-read-owner", "zss-skipped", "cns-changeanim", "cns-changeanim2",
         "zss-value-pair-retained", "zss-read-scalar-retained")
WARM = {"known_": 0, "known_bonus": 21}
COLD = {"exact_only": 7, "known_bonus": 21}
CHECK = '''PrintToConsole {
    text: "anim-arity live=%d/%d immediate=%d/%d reads=%d/%d/%d";
    params: Anim, (P2, Anim), Var(34), Var(35), Var(36), Var(37), Var(38);
}'''


def fixture(case):
    script, tape, gobs = shader_fixture("checkpoint-shader-wide-last")
    # Built-in stand/crouch states may auto-change animation. Use controlled fixture states both sides.
    script = script.replace("if RoundState = 2 && TeamSide = 1 {", """if RoundState = 2 && TeamSide = 2 && GameTime = 6 { ChangeState { value: 1822; } }
if RoundState = 2 && TeamSide = 1 {""", 1)
    script = script.replace("    if InputTime(w) = 1 {", "    if InputTime(x) = 1 { ChangeState { value: 1822; } }\n    if InputTime(w) = 1 {")
    script += "\n[Statedef 1822; anim: 0; type: S; movetype: I; physics: N; ctrl: 0;]\n"
    kind = "ChangeAnim2" if case == "zss-changeanim2" else "ChangeAnim"
    redirect = {"zss-other-slot": "redirectid: (P2, ID);", "zss-invalid-target": "redirectid: (Var(36) := 9009);"}.get(case, "")
    read = "readplayerid: (Var(37) := 9009);" if "read-" in case else ""
    playerno = "animplayerno: (Var(36) := 1); spriteplayerno: (Var(37) := 1);" if case == "zss-changeanim2" else ""
    tail = f"{kind} {{ value: (Var(38) := 20); {redirect} {read} {playerno} elem: 1; elemtime: 0; }}"
    if case == "zss-skipped":
        tail = f"if 0 {{ {tail} }}"
    same_frame = "(P2, Anim)" if case == "zss-other-slot" else "Anim"
    if case.startswith("zss"):
        script = script.replace('shader: "";  }', 'shader: "";  }\n        ' +
                                f"Var(34) := {same_frame};\n        {tail}\n        Var(35) := {same_frame};")
    mutate = "ChangeAnim { value: 0; }\n        ChangeAnim { redirectid: (P2, ID); value: 0; }"
    script = script.replace("Var(32) := 99;", CHECK + "\n        " + mutate +
                            "\n        Var(34) := 91;\n        Var(35) := 92;\n        Var(32) := 99;")
    # Save before either diagnostic console call: those packets would preheat a short filter,
    # hiding the exact one-versus-two capacity retained by the script checkpoint.
    lines = script.splitlines()
    second_save = next(index for index, line in enumerate(lines) if 'path: "second.gob"' in line)
    save_call = lines.pop(second_save)
    second_print = next(index for index, line in enumerate(lines) if '"arity-fixture second ' in line)
    lines[second_print:second_print] = [save_call, CHECK]
    script = "\n".join(lines) + "\n"
    if case.endswith("-retained"):
        script = script.replace(FILTERS, '"known_", "ignore01_"')
    if case not in ("zss-skipped", "zss-value-pair-retained"):
        gobs["second.gob"] = COLD
    return script, tape, gobs


def cns(case):
    if not case.startswith("cns"):
        return ""
    kind = "ChangeAnim" if case.endswith("changeanim") else "ChangeAnim2"
    return f"""[Statedef -2]
[State -2, animation]
type = {kind}
trigger1 = RoundState = 2 && TeamSide = 1 && InputTime(w) = 1
value = (Var(38) := 20)
elem = 1
elemtime = 0
"""


def observed(case, console, engine):
    events = witness("checkpoint-restore", console, engine)
    p1, p2, immediate, redirect, owner, value = (20, 0, 20, 0, 0, 20)
    if case.startswith("cns"):
        immediate = 0  # CNS -2 runs after the ZSS -3 block, so inspect the live action on Y/Z.
    if case == "zss-other-slot":
        p1, p2 = 0, 20
    if case in ("zss-invalid-target", "zss-invalid-read-owner", "zss-skipped", "zss-read-scalar-retained"):
        p1, immediate, value = 0, 0, 0
    if case == "zss-invalid-target":
        redirect = 9009
    if case in ("zss-invalid-read-owner", "zss-read-scalar-retained"):
        owner = 9009
    expected = f"anim-arity live={p1}/{p2} immediate=0/{immediate} reads={redirect}/{owner}/{value}"
    values = [line for line in console.splitlines() if line.startswith("anim-arity ")]
    if values != [expected] * 2:
        raise ValueError(f"Authored actions and early reads did not match or rewind: {values}")
    return [events, values]


def copy_private_fixture(source, destination):
    if Path(source).suffix.lower() in {".sff", ".snd", ".air"}:
        return os.link(source, destination)
    return shutil.copy2(source, destination)


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, cns, copy_private_fixture))
