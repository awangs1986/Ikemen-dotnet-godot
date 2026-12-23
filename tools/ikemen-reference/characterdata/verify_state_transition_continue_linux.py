"""Compare real local ChangeState/SelfState same-frame continuation and entry ordering."""
from verify_text_arity_linux import main

CASES = ("positive-default", "positive-stop", "positive-continue", "negative-default",
         "negative-continue", "self-positive-continue", "self-negative-continue", "cns-positive-continue", "positive-continue-nested")


def fixture(case):
    kind = "SelfState" if case.startswith("self") else "ChangeState"
    negative = "negative" in case
    continued = "continue" in case
    explicit = "continue: (Var(43) := 70 + Anim) = 70;" if continued else "continue: 0;" if case == "positive-stop" else ""
    block = f"""
    if GameTime = 8 {{
        Var(40) := 1;
        {kind} {{ anim: 5; value: 1821; {explicit} }}
        Var(40) := 10 * Var(40) + 3;
        Var(41) := Anim;
        Var(44) := StateNo;
    }}
"""
    if case.startswith("cns"):
        block = ""
    nested = case == "positive-continue-nested"
    marker = 12435 if nested else 132 if continued and negative else 123 if continued else 12
    old_action = 5 if continued and negative else 20 if continued else 0
    old_state = 1822 if nested else 1821 if continued else 0
    final_state, final_action = (1822, 11) if nested else (1821, 20)
    nested_tail = """ChangeState { value: 1822; continue: 1; }
    Var(40) := 10 * Var(40) + 4;""" if nested else ""
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 1 {{
    if GameTime = 7 {{ ChangeState {{ value: 1820; }} }}
    {block if negative else ""}
    if GameTime = 10 {{
        Map(trace) := Var(40);
        SaveFile {{ path: "probe.gob"; savedata: map; maps: "trace"; }}
        PrintToConsole {{
            text: "state-transition order=%d old-action=%d new-action=%d old-state=%d live=%d/%d expr=%d";
            params: Var(40), Var(41), Var(42), Var(44), StateNo, Anim, Var(43);
        }}
    }}
    if GameTime = 11 {{
        Map(trace) := 0;
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "state-transition read=%.0f"; params: Map(trace); }}
    }}
}}
{"" if case.startswith("cns") else "[Statedef 1820; anim: 0; type: S; movetype: I; physics: N; ctrl: 0;]"}
{block if not negative else ""}
[Statedef 1821; anim: 20; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 {{
    Var(40) := 10 * Var(40) + 2;
    Var(42) := Anim;
    {nested_tail}
}}
[Statedef 1822; anim: 11; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 {{ Var(40) := 10 * Var(40) + 5; }}
""", {"trace": marker}, [
        f"state-transition order={marker} old-action={old_action} new-action=20 old-state={old_state} live={final_state}/{final_action} expr={70 if continued else 0}",
        f"state-transition read={marker}",
    ]


def cns(case):
    if not case.startswith("cns"):
        return ""
    return """[Statedef 1820]
anim = 0
type = S
movetype = I
physics = N
ctrl = 0
[State 1820, mark old start]
type = VarSet
trigger1 = GameTime = 8
v = 40
value = 1
[State 1820, switch]
type = ChangeState
trigger1 = GameTime = 8
value = 1821
anim = 5
continue = (Var(43) := 70 + Anim) = 70
[State 1820, mark old suffix]
type = VarSet
trigger1 = GameTime = 8
v = 40
value = 10 * Var(40) + 3
[State 1820, mark old action]
type = VarSet
trigger1 = GameTime = 8
v = 41
value = Anim
[State 1820, mark old StateNo]
type = VarSet
trigger1 = GameTime = 8
v = 44
value = StateNo
"""


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, "t42-state-transition-continue", "state-transition ", cns))
