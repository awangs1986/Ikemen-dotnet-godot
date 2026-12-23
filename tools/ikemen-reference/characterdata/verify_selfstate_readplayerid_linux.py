"""Compare SelfState borrowed definitions and missing-ID fallback with distinct live fighters."""
import os
from pathlib import Path
import shutil

from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("borrow", "missing-falls-back", "default-own", "borrow-then-default",
         "redirected-borrow", "redirected-default")


def details(case):
    redirected = case.startswith("redirected")
    borrowed = case in ("borrow", "borrow-then-default", "redirected-borrow")
    own = case not in ("redirected-borrow",) and not (case == "borrow")
    target = case in ("redirected-borrow", "redirected-default")
    left = 0 if redirected else 111 if own else 222
    right = 111 if case == "redirected-borrow" else 222 if target else 0
    return redirected, borrowed, left, right


def fixture(case):
    redirected, borrowed, left, right = details(case)
    redirect = "redirectid: (P2, ID);" if redirected else ""
    read = "readplayerid: ID;" if case == "redirected-borrow" else "readplayerid: (P2, ID);" if borrowed else ""
    if case == "missing-falls-back":
        read = "readplayerid: (Var(41) := 9009);"
    regain = "if GameTime = 10 { SelfState { value: 1821; continue: 1; } }" if case == "borrow-then-default" else ""
    before = 222 if case == "borrow-then-default" else 0
    return f"""[Statedef -2]
if RoundState = 2 && TeamSide = 1 {{
    if GameTime = 7 {{ SelfState {{ value: 1820; }} }}
    if GameTime = 8 {{
        SelfState {{
            {redirect}
            {read}
            value: 1821;
            continue: (Var(42) := 5) = 5;
        }}
        Var(44) := 77;
    }}
    if GameTime = 10 {{ Var(43) := Var(47); }}
    {regain}
    if GameTime = 12 {{
        Map(own) := Var(47);
        Map(other) := (P2, Var(47));
        SaveFile {{ path: "probe.gob"; savedata: map; maps: "own", "other"; }}
        PrintToConsole {{
            text: "selfstate-owner live=%d/%d:%d p2=%d/%d:%d old=%d side-effects=%d/%d/%d";
            params: StateNo, Anim, Var(47), (P2, StateNo), (P2, Anim), (P2, Var(47)),
                {("Var(43)" if before else "0")}, Var(41), Var(42), Var(44);
        }}
    }}
    if GameTime = 13 {{
        Map(own) := 0;
        Map(other) := 0;
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "selfstate-owner read=%.0f/%.0f"; params: Map(own), Map(other); }}
    }}
}}
[Statedef 1820; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
[Statedef 1821; type: S; movetype: I; physics: N; anim: 20; ctrl: 0;]
if Time = 0 {{ Var(47) := 111; }}
""", [[0, 0] for _ in range(INPUT_COUNT)], {"probe.gob": {"own": left, "other": right}}


def opponent(_):
    return """[Statedef -2]
if RoundState = 2 && TeamSide = 2 && GameTime = 7 { ChangeState { value: 1820; } }
[Statedef 1820; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
[Statedef 1821; type: S; movetype: I; physics: N; anim: 11; ctrl: 0;]
if Time = 0 { Var(47) := 222; }
"""


def observed(case, console, engine):
    redirected, _, left, right = details(case)
    old = 222 if case == "borrow-then-default" else 0
    own_action = 20 if left == 111 else 11 if left == 222 else 0
    other_action = 20 if right == 111 else 11 if right == 222 else 0
    expected = [f"selfstate-owner live={1820 if redirected else 1821}/{own_action}:{left} "
                f"p2={1821 if redirected else 1820}/{other_action}:{right} old={old} "
                f"side-effects={9009 if case == 'missing-falls-back' else 0}/5/77",
                f"selfstate-owner read={left}/{right}"]
    values = [line for line in console.splitlines() if line.startswith("selfstate-owner ")]
    if values != expected:
        raise ValueError(f"SelfState definition choice or continuation differs: {values}")
    return values


def copy_private_fixture(source, destination):
    if Path(source).suffix.lower() in {".sff", ".snd", ".air"}:
        return os.link(source, destination)
    return shutil.copy2(source, destination)


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture, opponent_script=opponent))
