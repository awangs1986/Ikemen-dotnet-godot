"""Compare a real defender's pre-contact guard state against HitDef affectteam."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("friendly-only", "enemy-only", "all-teams", "friendly-no-back")


def fixture(case):
    team = {"friendly-only": "F", "enemy-only": "E", "all-teams": "B", "friendly-no-back": "F"}[case]
    tape = [[0, 8 if tick >= 4 and case != "friendly-no-back" else 0] for tick in range(INPUT_COUNT)]
    return f"""[Statedef -3]
if RoundState = 2 && GameTime = 6 {{
    PosSet {{ x: 10 * (2 * TeamSide - 3); }}
}}
if RoundState = 2 && GameTime = 7 && TeamSide = 1 {{
    ChangeState {{ value: 1820; }}
}}
if TeamSide = 2 && GameTime >= 9 && GameTime <= 14 {{
    PrintToConsole {{
        text: "guard-team tick=%d state=%d guard=%d distance=%d life=%d";
        params: GameTime, StateNo, Floor(GetHitVar(guarded)), InGuardDist, Life;
    }}
}}
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    HitDef {{
        attr: S, NA; damage: 45,7; hitflag: MAF; guardflag: MA;
        affectteam: {team}; guard.dist: 100,100;
        pausetime: 0,0; guard.pausetime: 0,0;
        ground.type: High; ground.hittime: 9; ground.velocity: 0,0;
        guard.hittime: 6; guard.velocity: 0,0;
        sparkno: -1; guard.sparkno: -1; hitsound: -1; guardsound: -1;
    }}
}}
""", tape, {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("guard-team ")]
    affects_opponent = case in ("enemy-only", "all-teams")
    expected = []
    for tick in range(9, 15):
        if affects_opponent:
            state = 120 if tick == 9 else 150 if tick == 10 else 151
            guarded = int(tick >= 10)
            life = 123 if tick >= 11 else 130
        else:
            state = 20 if case == "friendly-only" else 0
            guarded, life = 0, 130
        expected.append(f"guard-team tick={tick} state={state} guard={guarded} "
                        f"distance={int(affects_opponent)} life={life}")
    if rows != expected:
        raise ValueError(f"{case}/{engine}: unexpected guard distance, state or life: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
