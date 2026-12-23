"""Pinned Ikemen GO VarRangeSet scalar groups through real checkpoint/save restore."""
from verify_checkpoint_helper_linux import main, witness
from verify_shader_checkpoint_arity_linux import fixture as shader_fixture

ACTIVE = "VarRangeSet { first: 37; last: 38; value: 7; }"
SLOTS = "(Var(37) * 10 + Var(38))"
ARMS = {
    "varrange-active": (ACTIVE, SLOTS, 77, True),
    "varrange-skipped": ("if 0 { " + ACTIVE + " }", SLOTS, 0, False),
    "varrange-float-defaults": ("VarRangeSet { fvalue: 0.25; }", "(Floor(FVar(0) * 100) + Floor(FVar(59) * 100))", 50, True),
    "varrange-redirect": ("VarRangeSet { redirectid: ID; first: 37; last: 38; value: 7; }", SLOTS, 77, True),
    "varrange-invalid": ("VarRangeSet { redirectid: 2147483600; first: 37; last: 38; value: (Var(37) := 7); }", SLOTS, 0, True),
}
POINT = 'shader: "";  }'

def fixture(case):
    script, tape, gobs = shader_fixture("checkpoint-shader-wide-last")
    controller, readback, _, cool = ARMS[case]
    assert script.count(POINT) == 1 and script.count("Var(32) := 99;") == 1
    script = script.replace(POINT, POINT + "\n        " + controller)
    marker = 'PrintToConsole { text: "varrange-slot=%d"; params: ' + readback + '; }'
    script = script.replace("Var(32) := 99;", marker + "\n        Var(32) := 99;")
    if cool:
        gobs["second.gob"] = {"exact_only": 7, "known_bonus": 21}
    return script, tape, gobs

def observed(case, console, engine):
    events = witness("checkpoint-restore", console, engine)
    markers = [line for line in console.splitlines() if line.startswith("varrange-slot=")]
    assert markers == [f"varrange-slot={ARMS[case][2]}"], (case, engine, markers)
    return events, markers

if __name__ == "__main__":
    raise SystemExit(main(ARMS, fixture, observed))
