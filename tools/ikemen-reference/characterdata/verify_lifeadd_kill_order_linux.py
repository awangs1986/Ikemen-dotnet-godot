"""Exercise T42 LifeAdd/TargetLifeAdd kill side effects after a real hit or guard."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("life-zero", "life-zero-redirect", "target-zero", "target-empty", "target-nonkill", "guard-nonkill")


def fixture(case):
    control = {
        "life-zero": "LifeAdd { value: 0; kill: 0; }",
        "life-zero-redirect": "LifeAdd { redirectid: (P2, ID); value: 0; kill: 0; }",
        "target-zero": "TargetLifeAdd { id: 77; value: 0; kill: 0; }",
        "target-empty": "TargetLifeAdd { id: 999; value: -200; kill: 0; }",
        "target-nonkill": "TargetLifeAdd { id: 77; value: -200; kill: 0; absolute: 1; }",
        "guard-nonkill": "LifeAdd { redirectid: (P2, ID); value: -200; kill: 0; absolute: 1; }",
    }[case]
    own = case == "life-zero"
    tape = [[0, 8 if tick >= 4 and case == "guard-nonkill" else 0] for tick in range(INPUT_COUNT)]
    who = 2 if own else 1
    life, kill, guard = ("Life", "GetHitVar(kill)", "GetHitVar(guarded)") if own else (
        "(P2, Life)", "(P2, GetHitVar(kill))", "(P2, GetHitVar(guarded))")
    prints = []
    for phase in ("before", "after"):
        prints.append(f"""PrintToConsole {{
            text: "life-order {phase} life=%d kill=%d guard=%d";
            params: {life}, Floor({kill}), Floor({guard});
        }}""")
    return f"""[Statedef -3]
if RoundState = 2 && GameTime = 6 {{
    PosSet {{ x: 10 * (2 * TeamSide - 3); }}
}}
if RoundState = 2 && GameTime = 7 && TeamSide = 1 {{
    ChangeState {{ value: 1820; }}
}}
if RoundState = 2 && TeamSide = {who} && GameTime = 12 {{
    {prints[0]}
    {control}
    {prints[1]}
}}
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    HitDef {{
        attr: S, NA; damage: 45,7; id: 77; hitflag: MAF; guardflag: MA;
        pausetime: 0,0; guard.pausetime: 0,0;
        ground.type: High; ground.hittime: 9; ground.velocity: 0,0;
        guard.hittime: 6; guard.velocity: 0,0;
        sparkno: -1; guard.sparkno: -1; hitsound: -1; guardsound: -1;
    }}
}}
""", tape, {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("life-order ")]
    before = "life=123 kill=1 guard=1" if case == "guard-nonkill" else "life=85 kill=1 guard=0"
    after = {
        "life-zero": "life=85 kill=0 guard=0",
        "life-zero-redirect": "life=85 kill=0 guard=0",
        "target-zero": before,
        "target-empty": before,
        "target-nonkill": "life=1 kill=0 guard=0",
        "guard-nonkill": "life=1 kill=0 guard=1",
    }[case]
    if rows != [f"life-order before {before}", f"life-order after {after}"]:
        raise ValueError(f"{case}/{engine}: same-tick life/kill result differs {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
