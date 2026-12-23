"""Compare actual melee KO velocity for root versus ordinary helper victims."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("helper-default-ko", "helper-explicit-ko", "helper-nonlethal", "root-ko")


def fixture(case):
    root = case == "root-ko"
    options = "kovelocity: 1;" if case == "helper-explicit-ko" else ""
    victim_setup = "PosSet { x: 10; } LifeSet { value: 30; }" if root else (
        f"PosSet {{ x: 95; }} Helper {{ id: 23; stateno: 1822; {options} }}")
    hp = 20 if case == "helper-nonlethal" else 45
    target = (lambda read: read) if root else (lambda read: f"(Helper(23), {read})")
    return f"""[Statedef -3]
if RoundState = 2 && GameTime = 6 && !IsHelper {{
    if TeamSide = 1 {{ PosSet {{ x: -10; }} }}
    else {{ {victim_setup} }}
}}
if RoundState = 2 && GameTime = 7 && TeamSide = 1 && !IsHelper {{
    ChangeState {{ value: 1820; }}
}}
if TeamSide = 2 && !IsHelper && GameTime >= 9 && GameTime <= 15 {{
    PrintToConsole {{
        text: "victim-ko tick=%d victimstate=%d life=%d rootlife=%d hv=%.3f y=%.3f";
        params: GameTime, {target("StateNo")}, {target("Life")}, Life,
                {target("GetHitVar(yvel)")}, {target("Pos Y")};
    }}
}}
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    HitDef {{
        attr: S, NA; damage: {hp},0; hitflag: MAF; pausetime: 0,0;
        ground.type: High; ground.hittime: 9; ground.velocity: 0,0;
        sparkno: -1; hitsound: -1;
    }}
}}
[Statedef 1822; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
if Time = 0 {{
    PosSet {{ x: 10; }}
    LifeSet {{ value: 30; }}
}}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("victim-ko ")]
    root = case == "root-ko"
    airborne = case in ("root-ko", "helper-explicit-ko")
    lethal = case != "helper-nonlethal"
    owner_before = 30 if root else 130
    owner_after = 0 if root else 130
    victim_after = 0 if lethal else 10
    victim_hit = 5030 if lethal else 5001
    hv = -6.0 if airborne else 0.0
    expected = [
        f"victim-ko tick=9 victimstate={0 if root else 1822} life=30 rootlife={owner_before} hv=0.000 y=0.000",
        f"victim-ko tick=10 victimstate=5000 life=30 rootlife={owner_before} hv={hv:.3f} y=0.000",
        f"victim-ko tick=11 victimstate={victim_hit} life={victim_after} rootlife={owner_after} hv={hv:.3f} y={hv:.3f}"
    ]
    for tick, airborne_y in enumerate((-11.65, -16.95, -21.90, -26.50), start=12):
        state = 5150 if lethal and not airborne else victim_hit
        expected.append(f"victim-ko tick={tick} victimstate={state} life={victim_after} "
                        f"rootlife={owner_after} hv={hv:.3f} y={(airborne_y if airborne else 0.0):.3f}")
    if rows != expected:
        raise ValueError(f"{case}/{engine}: wrong KO impulse, flight, target life or transition: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
