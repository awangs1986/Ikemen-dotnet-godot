"""Exercise authentic LifebarAction AIR operands and sprite precedence."""
import os

from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("air", "static", "static-over-air", "no-art")


def stage(base, _stock):
    os.link(base / "chars/hit-confirm/robot.sff", base / "reference/probe-hud.sff")
    fight = base / "reference/fight.def"
    fight.write_text(fight.read_text().replace("spr =\n", "sff = probe-hud.sff\n", 1) + """
[Action]
team1.pos = 120,44
team1.start.x = 0
team1.spacing = 0,12

[Begin Action 4460]
0,0, 0,0, 2
20,0, 0,0, -1
""")


def fixture(case):
    fields = {
        "air": "anim: (Var(45) := 4460);",
        "static": "spr: (Var(46) := 20),0;",
        "static-over-air": "spr: (Var(46) := Var(45) - 4440),0; anim: (Var(45) := 4460);",
        "no-art": "",
    }[case]
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 1 && GameTime = 8 {{
    LifebarAction {{ time: 12; {fields} }}
    PrintToConsole {{
        text: "lifebar-air anim-write=%d sprite-write=%d";
        params: Var(45), Var(46);
    }}
}}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("lifebar-air ")]
    expected = {
        "air": "4460 sprite-write=0",
        "static": "0 sprite-write=20",
        "static-over-air": "4460 sprite-write=20",
        "no-art": "0 sprite-write=0",
    }[case]
    if rows != [f"lifebar-air anim-write={expected}"]:
        raise ValueError(f"{case}/{engine}: wrong actual LifebarAction operands: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture, setup_base=stage))
