"""Observe target damage after real ChangeState continuation/cancellation."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("self-stop", "self-continue", "redirect-default", "redirect-stop", "redirect-invalid")


def fixture(case):
    fields = {
        "self-stop": "",
        "self-continue": "continue: 1;",
        "redirect-default": "redirectid: (P2, ID);",
        "redirect-stop": "redirectid: (P2, ID); continue: 0;",
        "redirect-invalid": "redirectid: (Var(44) := 9009);",
    }[case]
    return f"""[Statedef -3]
if RoundState = 2 && GameTime = 6 {{
    PosSet {{ x: 10 * (2 * TeamSide - 3); }}
}}
if RoundState = 2 && GameTime = 7 && TeamSide = 1 {{
    ChangeState {{ value: 1820; }}
}}
if RoundState = 2 && TeamSide = 1 && GameTime >= 12 && GameTime <= 14 {{
    PrintToConsole {{
        text: "transition-target tick=%d caller=%d dest=%d/%d p2=%d target=%d old=%d/%d life=%d kill=%d invalid=%d";
        params: GameTime, StateNo, Var(42), (P2, Var(42)), (P2, StateNo), NumTarget(77), Var(40), Var(41),
                (P2, Life), Floor((P2, GetHitVar(kill))), Var(44);
    }}
}}
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    HitDef {{
        attr: S, NA; damage: 45; id: 77; hitflag: MAF;
        pausetime: 0,0; ground.type: High; ground.hittime: 20; ground.velocity: 0,0;
        sparkno: -1; hitsound: -1;
    }}
}}
if GameTime = 12 {{
    ChangeState {{ value: 1821; {fields} }}
    Var(40) := StateNo;
    TargetLifeAdd {{ id: 77; value: -8; kill: 0; absolute: 1; }}
    Var(41) := (P2, Life);
}}
[Statedef 1821; type: S; movetype: H; physics: N; anim: 20; ctrl: 0;]
if Time = 0 {{ Var(42) := IfElse(TeamSide = 1, (P2, Life), Life); }}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


WITNESS = {'self-stop': ['transition-target tick=12 caller=1820 dest=0/0 p2=5001 target=1 old=0/0 life=85 kill=1 '
               'invalid=0',
               'transition-target tick=13 caller=1821 dest=85/0 p2=5001 target=1 old=0/0 life=85 kill=1 '
               'invalid=0',
               'transition-target tick=14 caller=1821 dest=85/0 p2=5001 target=1 old=0/0 life=85 kill=1 '
               'invalid=0'],
 'self-continue': ['transition-target tick=12 caller=1820 dest=0/0 p2=5001 target=1 old=0/0 life=85 '
                   'kill=1 invalid=0',
                   'transition-target tick=13 caller=1821 dest=85/0 p2=5001 target=1 old=1821/77 '
                   'life=77 kill=0 invalid=0',
                   'transition-target tick=14 caller=1821 dest=85/0 p2=5001 target=1 old=1821/77 '
                   'life=77 kill=0 invalid=0'],
 'redirect-default': ['transition-target tick=12 caller=1820 dest=0/0 p2=5001 target=1 old=0/0 life=85 '
                      'kill=1 invalid=0',
                      'transition-target tick=13 caller=1820 dest=0/77 p2=1821 target=1 old=1820/77 '
                      'life=77 kill=0 invalid=0',
                      'transition-target tick=14 caller=1820 dest=0/77 p2=1821 target=1 old=1820/77 '
                      'life=77 kill=0 invalid=0'],
 'redirect-stop': ['transition-target tick=12 caller=1820 dest=0/0 p2=5001 target=1 old=0/0 life=85 '
                   'kill=1 invalid=0',
                   'transition-target tick=13 caller=1820 dest=0/85 p2=1821 target=1 old=0/0 life=85 '
                   'kill=1 invalid=0',
                   'transition-target tick=14 caller=1820 dest=0/85 p2=1821 target=1 old=0/0 life=85 '
                   'kill=1 invalid=0'],
 'redirect-invalid': ['transition-target tick=12 caller=1820 dest=0/0 p2=5001 target=1 old=0/0 life=85 '
                      'kill=1 invalid=0',
                      'transition-target tick=13 caller=1820 dest=0/0 p2=5001 target=1 old=1820/77 '
                      'life=77 kill=0 invalid=9009',
                      'transition-target tick=14 caller=1820 dest=0/0 p2=5001 target=1 old=1820/77 '
                      'life=77 kill=0 invalid=9009']}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("transition-target ")]
    if rows != WITNESS[case]:
        raise ValueError(f"{case}/{engine}: incomplete actual target-life order {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
