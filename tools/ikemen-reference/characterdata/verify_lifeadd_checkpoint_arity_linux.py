"""Observe real LifeAdd side effects and its final packet through a script checkpoint."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import main, witness
from verify_shader_checkpoint_arity_linux import fixture as shader_fixture

CASES = ("lifeadd-active", "lifeadd-zero", "lifeadd-invalid", "lifeadd-skipped")


def fixture(case):
    script, tape, gobs = shader_fixture("checkpoint-shader-wide-last")
    tail = {
        "lifeadd-active": "LifeAdd { value: (Var(43) := -8); kill: 0; absolute: 1; }",
        "lifeadd-zero": "LifeAdd { value: (Var(43) := 9) - 9; kill: 0; }",
        "lifeadd-invalid": "LifeAdd { redirectid: (Var(44) := 9009); value: (Var(43) := -8); kill: 0; }",
        "lifeadd-skipped": "if 0 { LifeAdd { value: (Var(43) := -8); kill: 0; } }",
    }[case]
    script = script.replace('shader: "";  }', 'shader: "";  }\n        ' + tail)
    mark = """PrintToConsole {
        text: "life-packet life=%d value=%d redirect=%d kill=%d";
        params: Life, Var(43), Var(44), Floor(GetHitVar(kill));
    }"""
    script = script.replace("Var(32) := 99;", mark + """
        LifeAdd { value: -7; kill: 1; absolute: 1; }
        Var(43) := 20;
        Var(44) := 21;
        Var(32) := 99;""")
    script = script.replace('PrintToConsole { text: "arity-fixture second',
                            mark + '\n        PrintToConsole { text: "arity-fixture second')
    if case != "lifeadd-skipped":
        gobs["second.gob"] = {"exact_only": 7, "known_bonus": 21}
    return script, tape, gobs


def observed(case, console, engine):
    base = witness("checkpoint-restore", console, engine)
    marks = [line for line in console.splitlines() if line.startswith("life-packet ")]
    stamp = {
        "lifeadd-active": "life=122 value=-8 redirect=0 kill=0",
        "lifeadd-zero": "life=130 value=9 redirect=0 kill=0",
        "lifeadd-invalid": "life=130 value=0 redirect=9009 kill=0",
        "lifeadd-skipped": "life=130 value=0 redirect=0 kill=0",
    }[case]
    if marks != [f"life-packet {stamp}"] * 2:
        raise ValueError(f"{case}/{engine}: LifeAdd side effects or checkpoint replay diverged {marks}")
    return [base, marks]


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
