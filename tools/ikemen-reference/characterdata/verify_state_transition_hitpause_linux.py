"""Exercise state changes during a received hit pause in the stock duel fixture."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("cns-change", "cns-self", "cns-control", "zss-change", "zss-self", "zss-control")
TRACE = """ignorehitpause if RoundState = 2 && TeamSide = 2 {
    PrintToConsole {
        text: "transition-pause time=%d hp=%d state=%d anim=%d life=%d init=%d shake=%d";
        params: GameTime, HitPauseTime, StateNo, Anim, Life, Var(46), GetHitVar(hitshaketime);
    }
}"""


def fixture(case):
    # The ordinary hit keeps its real hitshake but clears runtime pause. Lift that contact
    # duration into HitPauseTime once so the received-hit state can exercise ignorehitpause.
    kind = "SelfState" if case.endswith("-self") else "ChangeState"
    flag = "" if case.endswith("-control") else "ignorehitpause "
    transition = f"""{flag}if RoundState = 2 && TeamSide = 2 && HitPauseTime > 0 && StateNo != 1829 {{
    {kind} {{ value: 1829; anim: 20; }}
}}""" if case.startswith("zss") else ""
    return f"""[Statedef -3]
if RoundState = 2 && GameTime = 6 {{
    PosSet {{ x: 10 * (2 * TeamSide - 3); }}
}}
if RoundState = 2 && GameTime = 7 && TeamSide = 1 {{
    ChangeState {{ value: 1820; }}
}}
ignorehitpause if RoundState = 2 && TeamSide = 2 && GetHitVar(hitshaketime) > 0 && Var(45) = 0 {{
    Var(45) := 1;
    ModifyPlayer {{ hitpausetime: GetHitVar(hitshaketime); }}
}}
{TRACE}
{transition}
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    HitDef {{
        attr: S, NA; damage: 45,0; hitflag: MAF; guardflag: MA;
        pausetime: 3,5; ground.type: High; ground.slidetime: 0; ground.hittime: 9;
        ground.velocity: 0,0; sparkno: -1; guard.sparkno: -1;
        hitsound: -1; guardsound: -1;
    }}
}}
[Statedef 1829; type: S; movetype: I; physics: N; anim: 11; ctrl: 0;]
if Time = 0 {{ Var(46) := 1; }}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def cns(case):
    if not case.startswith("cns"):
        return ""
    kind = "SelfState" if case.endswith("-self") else "ChangeState"
    flag = int(not case.endswith("-control"))
    return f"""[Statedef -2]
[State -2, change while receiving real hit]
type = {kind}
trigger1 = RoundState = 2 && TeamSide = 2 && HitPauseTime > 0 && StateNo != 1829
ignorehitpause = {flag}
value = 1829
anim = 20
"""


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("transition-pause ")]
    by_time = {int(row.split()[1].removeprefix("time=")): row for row in rows}
    expected = {
        10: "hp=5 state=5000 anim=0 life=130 init=0 shake=5",
        11: "hp=4 state=1829 anim=20 life=85 init=0 shake=5",
        14: "hp=1 state=1829 anim=20 life=85 init=0 shake=5",
        15: "hp=0 state=1829 anim=20 life=85 init=0 shake=5",
        16: "hp=0 state=1829 anim=11 life=85 init=1 shake=0",
    }
    if case.endswith("-control"):
        expected.update({
            11: "hp=4 state=5000 anim=0 life=85 init=0 shake=5",
            14: "hp=1 state=5000 anim=0 life=85 init=0 shake=5",
            15: "hp=0 state=5000 anim=0 life=85 init=0 shake=5",
        })
        # The control remains in the common hit reaction. Its fallback AIR is engine-specific.
        expected.pop(16)
    for tick, fields in expected.items():
        if by_time.get(tick) != f"transition-pause time={tick} {fields}":
            raise ValueError(f"{case}/{engine}: wrong received hit or transition at GameTime {tick}: {by_time.get(tick)}")
    return [by_time[tick] for tick in expected]


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, cns, copy_private_fixture))
