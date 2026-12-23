"""Exercise legacy HitBy posture against a standing attacker and their airborne-attr shot."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("projectile-allows-a", "projectile-denies-s", "melee-denies-a", "melee-allows-s")


def fixture(case):
    projectile = case.startswith("projectile")
    posture = "A" if case.endswith("-a") else "S"
    attack = "NP" if projectile else "NA"
    return f"""[Statedef -3]
if RoundState = 2 && GameTime = 6 {{
    PosSet {{ x: 10 * (2 * TeamSide - 3); }}
}}
if RoundState = 2 && TeamSide = 2 {{
    HitBy {{ value: {posture}, {attack}; time: 1; }}
    if GameTime >= 9 && GameTime <= 14 {{
        PrintToConsole {{
            text: "hitby-posture tick=%d state=%d life=%d guarded=%d";
            params: GameTime, StateNo, Life, Floor(GetHitVar(guarded));
        }}
    }}
}}
if RoundState = 2 && GameTime = 7 && TeamSide = 1 {{
    ChangeState {{ value: 1820; }}
}}
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    {"Projectile { projid: 77; projanim: 200; projremovetime: 25; offset: 8,0;" if projectile else "HitDef {"}
        attr: A, {attack}; damage: 45,7; hitflag: MAF; guardflag: MA;
        pausetime: 0,0; ground.type: High; ground.hittime: 9; ground.velocity: 0,0;
        sparkno: -1; hitsound: -1;
    }}
}}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("hitby-posture ")]
    hits = case in ("projectile-allows-a", "melee-allows-s")
    expected = []
    for tick in range(9, 15):
        state = 0 if not hits or tick == 9 else 5000 if tick == 10 else 5001
        life = 85 if hits and tick >= 11 else 130
        expected.append(f"hitby-posture tick={tick} state={state} life={life} guarded=0")
    if rows != expected:
        raise ValueError(f"{case}/{engine}: HitBy accepted the wrong attack posture {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
