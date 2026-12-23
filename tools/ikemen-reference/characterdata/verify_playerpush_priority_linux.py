"""Probe PlayerPush priority on real overlapping fighters."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("default", "p1-higher", "p2-higher", "equal", "tied-x", "disabled")


def fixture(case):
    p1 = {
        "default": "PlayerPush { value: 1; }",
        "p1-higher": "PlayerPush { priority: 3; }",
        "p2-higher": "PlayerPush { priority: -2; }",
        "equal": "PlayerPush { priority: 3; }",
        "tied-x": "PlayerPush { priority: 3; }",
        "disabled": "PlayerPush { value: 0; priority: 3; }",
    }[case]
    p2 = "PlayerPush { priority: 3; }" if case == "equal" else ""
    p1x, p2x = (5, 5) if case == "tied-x" else (-4, 4)
    return f"""[Statedef -3]
if RoundState = 2 && !IsHelper {{
    if GameTime = 8 {{
        if TeamSide = 1 {{ PosSet {{ x: {p1x}; }} {p1} }}
        else {{ PosSet {{ x: {p2x}; }} {p2} }}
    }}
    if GameTime = 10 {{
        PosSet {{ x: 4 * (2 * TeamSide - 3); }}
    }}
    if TeamSide = 1 && GameTime >= 9 && GameTime <= 12 {{
        PrintToConsole {{
            text: "push-priority tick=%d p1=%.2f p2=%.2f";
            params: GameTime, Pos X, (P2, Pos X);
        }}
    }}
}}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("push-priority ")]
    pushed, next_read = {
        "default": ((-12, 12), (-4, 12)),
        "p1-higher": ((-4, 20), (-4, 20)),
        "p2-higher": ((-20, 4), (-4, 4)),
        "equal": ((-12, 12), (-4, 12)),
        "tied-x": ((5, -19), (-4, -19)),
        "disabled": ((-4, 4), (-4, 12)),
    }[case]
    expected = [f"push-priority tick={tick} p1={x1:.2f} p2={x2:.2f}"
                for tick, (x1, x2) in enumerate((pushed, next_read, (-12, 12), (-12, 12)), 9)]
    if rows != expected:
        raise ValueError(f"{case}/{engine}: incorrect overlap displacement or next-frame reset {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
