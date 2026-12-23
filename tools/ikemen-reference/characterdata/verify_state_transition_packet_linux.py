"""Compare real state transition packets and StateDef entry through checkpoints and Gob."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import FILTERS, main, witness
from verify_shader_checkpoint_arity_linux import fixture as shader_fixture

CASES = (
    "change-pair-wide", "change-pair-retained", "change-read-ignored", "self-pair-wide",
    "self-read-evaluated", "change-continue-last", "change-invalid-redirect", "change-skipped",
    "change-defined-default", "change-defined-anim",
)
CHECK = '''PrintToConsole {
    text: "state-packet state=%d anim=%d reads=%d/%d/%d";
    params: StateNo, Anim, Var(41), Var(42), Var(43);
}'''


def fixture(case):
    script, tape, gobs = shader_fixture("checkpoint-shader-wide-last")
    script = script.replace("    if InputTime(w) = 1 {",
                            "    if InputTime(x) = 1 { ChangeState { value: 1822; } }\n"
                            "    if InputTime(w) = 1 {")
    script += "\n[Statedef 1822; anim: 0; type: S; movetype: I; physics: N; ctrl: 0;]\n"
    kind = "SelfState" if case.startswith("self-") else "ChangeState"
    optional = {
        "change-read-ignored": "readplayerid: (Var(41) := 9009);",
        "self-read-evaluated": "readplayerid: (Var(41) := 9009);",
        "change-invalid-redirect": "redirectid: (Var(42) := 9009);",
        "change-continue-last": "continue: (Var(43) := 7);",
    }.get(case, "")
    tail = f"{kind} {{ value: 1829; anim: 20; {optional} }}"
    if case == "change-skipped":
        tail = f"if 0 {{ {tail} }}"
    script = script.replace('shader: "";  }', 'shader: "";  }\n        ' + tail)
    if case.startswith("change-defined-"):
        animation = "anim: 20;" if case == "change-defined-anim" else ""
        script += f"\n[Statedef 1829; type: S; movetype: I; physics: N; {animation}]\n"
    script = script.replace("Var(32) := 99;", CHECK + """
        ChangeAnim { value: 0; }
        Var(41) := 91;
        Var(42) := 92;
        Var(43) := 93;
        Var(32) := 99;""")
    lines = script.splitlines()
    save_line = lines.pop(next(i for i, line in enumerate(lines) if 'path: "second.gob"' in line))
    witness_line = next(i for i, line in enumerate(lines) if '"arity-fixture second ' in line)
    lines[witness_line:witness_line] = [save_line, CHECK]
    script = "\n".join(lines) + "\n"
    if not case.endswith("-wide"):
        script = script.replace(FILTERS, '"known_", "ignore01_"')
    if case not in {"change-pair-retained", "change-skipped", "change-defined-anim"}:
        gobs["second.gob"] = {"exact_only": 7, "known_bonus": 21}
    return script, tape, gobs


def observed(case, console, engine):
    events = witness("checkpoint-restore", console, engine)
    state, anim = (1822, 0) if case in {"change-invalid-redirect", "change-skipped"} else (1829, 20)
    reads = (9009 if case == "self-read-evaluated" else 0,
             9009 if case == "change-invalid-redirect" else 0,
             7 if case == "change-continue-last" else 0)
    expected = f"state-packet state={state} anim={anim} reads={reads[0]}/{reads[1]}/{reads[2]}"
    values = [line for line in console.splitlines() if line.startswith("state-packet ")]
    if values != [expected] * 2:
        raise ValueError(f"Transition and checkpoint did not yield {expected!r}: {values}")
    return [events, values]


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
