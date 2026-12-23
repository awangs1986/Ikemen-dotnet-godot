"""Compare authored ground-guard Y and its live HitVelSet movement after a real block."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("omitted-y", "explicit-zero", "launch-on-block", "same-attack-unguarded")


def fixture(case):
    velocity = "-2,-3" if case in ("launch-on-block", "same-attack-unguarded") else (
        "-2,0" if case == "explicit-zero" else "-2")
    tape = [[0, 8 if tick >= 4 and case != "same-attack-unguarded" else 0] for tick in range(INPUT_COUNT)]
    return f"""[Statedef -3]
if RoundState = 2 && GameTime = 6 {{
    PosSet {{ x: 10 * (2 * TeamSide - 3); }}
}}
if RoundState = 2 && GameTime = 7 && TeamSide = 1 {{
    ChangeState {{ value: 1820; }}
}}
if TeamSide = 2 && GameTime >= 9 && GameTime <= 16 {{
    PrintToConsole {{
        text: "ground-guard-y tick=%d state=%d g=%d hy=%.2f vy=%.2f y=%.2f life=%d";
        params: GameTime, StateNo, Floor(GetHitVar(guarded)), GetHitVar(yvel), Vel Y, Pos Y, Life;
    }}
    if StateNo = 151 && Var(48) = 0 {{
        Var(48) := 1;
        HitVelSet {{ y: 1; }}
    }}
}}
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    HitDef {{
        attr: S, NA; damage: 45,7; hitflag: MAF; guardflag: MA;
        pausetime: 0,0; guard.pausetime: 0,0;
        ground.type: High; ground.hittime: 9; ground.velocity: 0,0;
        guard.hittime: 6; guard.velocity: {velocity};
        sparkno: -1; guard.sparkno: -1; hitsound: -1; guardsound: -1;
    }}
}}
""", tape, {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("ground-guard-y ")]
    blocked = case != "same-attack-unguarded"
    launch = case == "launch-on-block"
    contact = "ground-guard-y tick=10 state=%d g=%d hy=%.2f vy=0.00 y=0.00 life=130" % (
        150 if blocked else 5000, int(blocked), -3 if launch else 0)
    expected = [contact]
    for tick in range(11, 17):
        speed = -3 if launch and tick >= 12 else 0
        position = speed * (tick - 11)
        expected.append(
            f"ground-guard-y tick={tick} state={151 if blocked else 5001} g={int(blocked)} "
            f"hy={(-3 if launch else 0):.2f} vy={speed:.2f} y={position:.2f} life={123 if blocked else 85}"
        )
    if rows[1:] != expected:
        raise ValueError(f"{case}/{engine}: guard, chip, or velocity diverged: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
