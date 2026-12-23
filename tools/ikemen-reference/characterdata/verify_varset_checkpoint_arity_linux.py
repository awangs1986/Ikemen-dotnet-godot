"""Observe VarSet short packets at real script checkpoint boundaries."""
from verify_checkpoint_helper_linux import main, witness
from verify_shader_checkpoint_arity_linux import fixture as shader_fixture

CASES = ("zss-varset", "zss-invalid-redirect", "zss-not-triggered", "zss-inline",
         "cns-varset", "cns-named-varset", "cns-not-triggered")
INDEX = "(Var(35) := 37)"
VALUE = "(Var(36) := Var(35) + 40)"
ZSS_WRITE = f"VarSet {{ value: {VALUE}; v: {INDEX}; }}"
CHECK = 'PrintToConsole { text: "varset-arity values=%d/%d/%d"; params: Var(35), Var(36), Var(37); }'


def fixture(case):
    script, tape, gobs = shader_fixture("checkpoint-shader-wide-last")
    tail = {
        "zss-varset": ZSS_WRITE,
        "zss-invalid-redirect": f"VarSet {{ v: {INDEX}; value: {VALUE}; redirectid: (Var(35) := 9009); }}",
        "zss-not-triggered": f"if 0 {{ {ZSS_WRITE} }}",
        "zss-inline": "Var(37) := (Var(36) := (Var(35) := 37) + 40);",
    }.get(case)
    if tail:
        script = script.replace('shader: "";  }', 'shader: "";  }\n        ' + tail)
    script = script.replace("Var(32) := 99;", CHECK + "\n        Var(37) := 99;\n        Var(32) := 99;")
    script = script.replace('PrintToConsole { text: "arity-fixture second', CHECK + '\n        PrintToConsole { text: "arity-fixture second')
    if case in ("zss-varset", "zss-invalid-redirect", "cns-varset", "cns-named-varset"):
        gobs["second.gob"] = {"exact_only": 7, "known_bonus": 21}
    return script, tape, gobs


def cns(case):
    if not case.startswith("cns"):
        return ""
    condition = 0 if case == "cns-not-triggered" else 1
    fields = f"var({INDEX}) = {VALUE}" if case == "cns-named-varset" else f"value = {VALUE}\nv = {INDEX}"
    return f"""[Statedef -2]
[State -2, varset]
type = VarSet
triggerall = RoundState = 2 && TeamSide = 1 && InputTime(w) = 1
trigger1 = {condition}
{fields}
"""


def observed(case, console, engine):
    events = witness("checkpoint-restore", console, engine)
    marks = "9009/0/0" if case == "zss-invalid-redirect" else \
        "0/0/0" if case.endswith("not-triggered") else "37/77/77"
    recorded = [line for line in console.splitlines() if line.startswith("varset-arity values=")]
    if recorded != [f"varset-arity values={marks}"] * 2:
        raise ValueError(f"VarSet evaluation order or value did not survive real script restore: {recorded}")
    return [events, recorded]


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, cns))
