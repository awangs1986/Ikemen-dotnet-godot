"""Compare explicit character AIR prefix, cursor and sentinels on state transitions."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("change-default", "change-own", "self-default", "self-own",
         "change-own-nochange", "self-own-missing")


def fixture(case):
    kind = "SelfState" if case.startswith("self-") else "ChangeState"
    value = {"change-own-nochange": "-1", "self-own-missing": "9870"}.get(case, "20")
    prefix = "s" if "-own" in case else ""
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 1 {{
    if GameTime = 6 {{ ChangeState {{ value: 1822; }} }}
    if GameTime = 8 {{
        {kind} {{ value: 1829; anim: {prefix}(Var(44) := {value}); }}
    }}
    if GameTime >= 9 && GameTime <= 14 {{
        PrintToConsole {{
            text: "transition-air tick=%d state=%d action=%d elem=%d mark=%d";
            params: GameTime, StateNo, Anim, AnimElemNo(0), Var(44);
        }}
    }}
}}
[Statedef 1822; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
[Statedef 1829; type: S; movetype: I; physics: N;]
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("transition-air ")]
    marker = {"change-own-nochange": -1, "self-own-missing": 9870}.get(case, 20)
    action = 20 if marker == 20 else 0
    elements = [1, 2, 2, 2, 3, 3] if action == 20 else [1, 1, 1, 2, 2, 2]
    expected = [f"transition-air tick={tick} state=1829 action={action} elem={element} mark={marker}"
                for tick, element in enumerate(elements, start=9)]
    if rows != expected:
        raise ValueError(f"{case}/{engine}: wrong state, own AIR cursor or argument side effect: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
