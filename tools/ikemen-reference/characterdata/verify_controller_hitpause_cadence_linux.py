"""Read ordinary and ignorehitpause persistent writes in actual attack hitstop."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("cns-hitpause", "cns-no-hitpause", "zss-hitpause")
WITNESS = "cadence tick=%d pause=%d time=%d ordinary=%d ignored=%d once=%d"

def fixture(case):
    base = """[Statedef -3]
if RoundState = 2 && GameTime = 6 {
    PosSet { x: 10 * (2 * TeamSide - 3); }
}
if RoundState = 2 && GameTime = 7 && TeamSide = 1 {
    ChangeState { value: 1820; }
}
"""
    if case == "zss-hitpause":
        base += f"""
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    HitDef {{
        attr: S, NA; damage: 45; hitflag: MAF; pausetime: 4,0;
        ground.type: High; ground.hittime: 9; ground.velocity: 0,0;
        sparkno: -1; hitsound: -1;
    }}
}}
persistent(2) {{ Var(40) := Var(40) + 1; }}
ignoreHitPause persistent(2) {{ Var(41) := Var(41) + 1; }}
ignoreHitPause persistent(0) if HitPauseTime > 0 {{ Var(42) := HitPauseTime; }}
ignoreHitPause {{
    PrintToConsole {{
        text: "{WITNESS}";
        params: GameTime, HitPauseTime, Time, Var(40), Var(41), Var(42);
    }}
}}
"""
    return base, [[0, 0] for _ in range(INPUT_COUNT)], {}


def cns(case):
    if case == "zss-hitpause":
        return ""
    pause = 4 if case == "cns-hitpause" else 0
    return f"""[Statedef 1820]
type = S
movetype = A
physics = N
anim = 200
ctrl = 0
[State 1820, legitimate contact]
type = HitDef
trigger1 = Time = 0
attr = S, NA
damage = 45
hitflag = MAF
pausetime = {pause},0
ground.type = High
ground.hittime = 9
ground.velocity = 0,0
sparkno = -1
hitsound = -1
[State 1820, ordinary]
type = VarAdd
trigger1 = 1
persistent = 2
v = 40
value = 1
[State 1820, during hitpause]
type = VarAdd
trigger1 = 1
persistent = 2
ignorehitpause = 1
v = 41
value = 1
[State 1820, first frozen tick]
type = VarSet
trigger1 = HitPauseTime > 0
persistent = 0
ignorehitpause = 1
v = 42
value = HitPauseTime
[State 1820, later same-tick read]
type = PrintToConsole
trigger1 = 1
ignorehitpause = 1
text = "{WITNESS}"
params = GameTime, HitPauseTime, Time, Var(40), Var(41), Var(42)
"""


GOLDEN_ROWS = {'cns-hitpause': ['cadence tick=7 pause=0 time=0 ordinary=1 ignored=1 once=0',
                  'cadence tick=8 pause=0 time=1 ordinary=1 ignored=1 once=0',
                  'cadence tick=9 pause=0 time=2 ordinary=2 ignored=2 once=0',
                  'cadence tick=10 pause=4 time=3 ordinary=2 ignored=2 once=4',
                  'cadence tick=11 pause=3 time=3 ordinary=2 ignored=3 once=4',
                  'cadence tick=12 pause=2 time=3 ordinary=2 ignored=3 once=4',
                  'cadence tick=13 pause=1 time=3 ordinary=2 ignored=4 once=4',
                  'cadence tick=14 pause=0 time=3 ordinary=2 ignored=4 once=4',
                  'cadence tick=15 pause=0 time=4 ordinary=3 ignored=5 once=4',
                  'cadence tick=16 pause=0 time=5 ordinary=3 ignored=5 once=4',
                  'cadence tick=17 pause=0 time=6 ordinary=4 ignored=6 once=4',
                  'cadence tick=18 pause=0 time=7 ordinary=4 ignored=6 once=4'],
 'cns-no-hitpause': ['cadence tick=7 pause=0 time=0 ordinary=1 ignored=1 once=0',
                     'cadence tick=8 pause=0 time=1 ordinary=1 ignored=1 once=0',
                     'cadence tick=9 pause=0 time=2 ordinary=2 ignored=2 once=0',
                     'cadence tick=10 pause=0 time=3 ordinary=2 ignored=2 once=0',
                     'cadence tick=11 pause=0 time=4 ordinary=3 ignored=3 once=0',
                     'cadence tick=12 pause=0 time=5 ordinary=3 ignored=3 once=0',
                     'cadence tick=13 pause=0 time=6 ordinary=4 ignored=4 once=0',
                     'cadence tick=14 pause=0 time=7 ordinary=4 ignored=4 once=0',
                     'cadence tick=15 pause=0 time=8 ordinary=5 ignored=5 once=0',
                     'cadence tick=16 pause=0 time=9 ordinary=5 ignored=5 once=0',
                     'cadence tick=17 pause=0 time=10 ordinary=6 ignored=6 once=0',
                     'cadence tick=18 pause=0 time=11 ordinary=6 ignored=6 once=0'],
 'zss-hitpause': ['cadence tick=7 pause=0 time=0 ordinary=1 ignored=1 once=0',
                  'cadence tick=8 pause=0 time=1 ordinary=1 ignored=1 once=0',
                  'cadence tick=9 pause=0 time=2 ordinary=2 ignored=2 once=0',
                  'cadence tick=10 pause=4 time=3 ordinary=2 ignored=2 once=4',
                  'cadence tick=11 pause=3 time=3 ordinary=2 ignored=3 once=4',
                  'cadence tick=12 pause=2 time=3 ordinary=2 ignored=3 once=4',
                  'cadence tick=13 pause=1 time=3 ordinary=2 ignored=4 once=4',
                  'cadence tick=14 pause=0 time=3 ordinary=2 ignored=4 once=4',
                  'cadence tick=15 pause=0 time=4 ordinary=3 ignored=5 once=4',
                  'cadence tick=16 pause=0 time=5 ordinary=3 ignored=5 once=4',
                  'cadence tick=17 pause=0 time=6 ordinary=4 ignored=6 once=4',
                  'cadence tick=18 pause=0 time=7 ordinary=4 ignored=6 once=4']}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("cadence ")]
    if rows != GOLDEN_ROWS[case]:
        raise ValueError(f"{case}/{engine}: incomplete paused-state cadence {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, extra_cns=cns, copy_fixture_file=copy_private_fixture))
