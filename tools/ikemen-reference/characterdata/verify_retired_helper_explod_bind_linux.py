"""Check a live Explod's P2 anchor and its binding after a player helper retires."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import main

CASES = ("implicit-retire", "explicit-retire", "implicit-survive", "same-helper-id-recreated")


def fixture(case):
    explicit = "bindid: (P2, ID);" if case == "explicit-retire" else ""
    destroy = "" if case == "implicit-survive" else "DestroySelf {}"
    recreate = """if RoundState = 2 && GameTime = 12 && TeamSide = 2 && !IsHelper {
    Helper { helpertype: player; id: 23; stateno: 1822; }
}""" if case == "same-helper-id-recreated" else ""
    return f"""[Statedef -3]
if RoundState = 2 && !IsHelper {{
    PlayerPush {{ value: 0; }}
    if GameTime = 6 {{
        if TeamSide = 1 {{ PosSet {{ x: -20; }} }}
        else {{
            PosSet {{ x: 105; }}
            Helper {{ helpertype: player; id: 23; stateno: 1822; }}
        }}
    }}
    if TeamSide = 1 && GameTime = 8 {{
        Explod {{ id: 77; anim: 0; postype: p2; bindtime: -1; removetime: -1; {explicit} }}
    }}
    if TeamSide = 1 && GameTime >= 9 && GameTime <= 14 {{
        PrintToConsole {{
            text: "retired-binder tick=%d effect=%d x=%.2f opponent-helper=%d";
            params: GameTime, NumExplod(77), ExplodVar(77, 0, pos x), (P2, IsHelper(23));
        }}
    }}
}}
{recreate}
[Statedef 1822; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
PlayerPush {{ value: 0; }}
if Time = 0 {{
    if GameTime >= 12 {{ PosSet {{ x: 72; }} }}
    else {{ PosSet {{ x: 16; }} }}
}}
if GameTime = 10 {{
    PosSet {{ x: 58; }}
    {destroy}
}}
""", [[0, 0] for _ in range(15)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("retired-binder ")]
    expected = []
    for tick in range(9, 15):
        survives = case == "implicit-survive"
        x = 58.0 if survives and tick > 10 else 16.0
        helper = int(tick <= 10 or survives or (case == "same-helper-id-recreated" and tick >= 13))
        expected.append(f"retired-binder tick={tick} effect=1 x={x:.2f} opponent-helper={helper}")
    if rows != expected:
        raise ValueError(f"{case}/{engine}: wrong P2 anchor or retirement binding: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
