"""Compare cross-character ChangeState/SelfState target order and invalid redirect."""
import os
from pathlib import Path
import shutil

from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("p1-change", "p2-change", "p1-self", "p2-self", "p1-explicit-stop",
         "p1-explicit-continue", "invalid-redirect", "skipped")


def details(case):
    caller = 2 if case.startswith("p2") else 1
    valid = case not in ("invalid-redirect", "skipped")
    old_suffix = 0 if case == "p1-explicit-stop" else 13
    destination_tick = (8 if caller == 1 else 9) if valid else 0
    return caller, valid, old_suffix, destination_tick


def fixture(case):
    caller, valid, old_suffix, destination_tick = details(case)
    # P2 redirection gets the opponent even when the caller is slot two.
    redirect = "(Var(45) := 9009)" if case == "invalid-redirect" else "(P2, ID)"
    condition = 99 if case == "skipped" else 8
    kind = "SelfState" if case.endswith("-self") else "ChangeState"
    override = {"p1-explicit-stop": "continue: 0;", "p1-explicit-continue": "continue: 1;"}.get(case, "")
    marker = 0 if case == "skipped" else 1 if old_suffix == 0 else 13
    return f"""[Statedef -3]
if RoundState = 2 && GameTime = 7 {{
    ChangeState {{ value: 1820; }}
}}
if RoundState = 2 && TeamSide = {caller} {{
    if GameTime = {condition} {{
        ChangeAnim {{ value: 11; }}
        Var(40) := 1;
        {kind} {{
            redirectid: {redirect};
            value: 1821 + ((Var(46) := Anim) != 11);
            anim: 5;
            ctrl: 0;
            {override}
        }}
        Var(40) := 10 * Var(40) + 3;
        Var(41) := (P2, StateNo);
        Var(42) := (P2, Anim);
        Var(43) := (P2, Var(47));
    }}
    if GameTime = 10 {{
        Map(trace) := Var(40);
        Map(destination) := (P2, Var(47));
        SaveFile {{ path: "probe.gob"; savedata: map; maps: "trace", "destination"; }}
        PrintToConsole {{
            text: "redirect-state self=%d/%d mark=%d old-p2=%d/%d/%d live-p2=%d/%d/%d redirect=%d expr=%d";
            params: StateNo, Anim, Var(40), Var(41), Var(42), Var(43),
                (P2, StateNo), (P2, Anim), (P2, Var(47)), Var(45), Var(46);
        }}
    }}
    if GameTime = 11 {{
        Map(trace) := 0;
        Map(destination) := 0;
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "redirect-state read=%.0f/%.0f"; params: Map(trace), Map(destination); }}
    }}
}}
[Statedef 1820; anim: 0; type: S; movetype: I; physics: N; ctrl: 0;]
[Statedef 1821; anim: 20; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 0 {{ Var(47) := GameTime; }}
""", [[0, 0] for _ in range(INPUT_COUNT)], {"probe.gob": {"trace": marker, "destination": destination_tick}}


def observed(case, console, engine):
    _, valid, old_suffix, destination = details(case)
    if case == "skipped":
        marker, previous = 0, "0/0/0"
    elif old_suffix == 0:
        marker, previous = 1, "0/0/0"
    else:
        marker, previous = 13, "1821/5/0" if valid else "1820/0/0"
    final = f"1821/20/{destination}" if valid else "1820/0/0"
    redirect_var = 9009 if case == "invalid-redirect" else 0
    caller_action = 0 if case == "skipped" else 11
    expected = [f"redirect-state self=1820/{caller_action} mark={marker} old-p2={previous} live-p2={final} redirect={redirect_var} expr={11 if valid else 0}",
                f"redirect-state read={marker}/{destination}"]
    result = [line for line in console.splitlines() if line.startswith("redirect-state ")]
    if result != expected:
        raise ValueError(f"Target action timing or caller continuation differs from the fixture: {result}")
    return result


def copy_private_fixture(source, destination):
    if Path(source).suffix.lower() in {".sff", ".snd", ".air"}:
        return os.link(source, destination)
    return shutil.copy2(source, destination)


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
