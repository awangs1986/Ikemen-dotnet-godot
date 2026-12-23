"""Probe ModifyExplod selection, packet visits, live effects and Go Gob roundtrips."""
from verify_text_arity_linux import FILTERS, main

CASES = ("wide-hit", "narrow-hit", "implicit-miss", "explicit-miss-wide-first",
         "explicit-miss-scalar-first", "index-miss", "invalid-redirect", "skipped", "all-matches", "scale-before-shader")
MATCHES = ("wide-hit", "narrow-hit", "all-matches", "scale-before-shader")


def fixture(case):
    hot = case not in ("narrow-hit", "explicit-miss-scalar-first", "invalid-redirect", "skipped")
    expected_map = {"known_": 0, "known_bonus": 21} if hot else {"exact_only": 7, "known_bonus": 21}
    index = -1 if case == "all-matches" else 2 if case == "index-miss" else 1
    identity = 99 if "miss" in case and case != "index-miss" else 7
    value = 16 if case == "scale-before-shader" else 12 if case in MATCHES else 0
    scalar = 4 if case == "scale-before-shader" else 0
    first = value if case == "all-matches" else 3
    second = value if case in MATCHES else 5
    if case in ("invalid-redirect", "skipped"):
        index, identity = 0, 0
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 2 && Map(arity_init) = 0 {{
    Map(arity_init) := 1;
    Map(exact_only) := 7;
    Map(known_bonus) := 21;
    PrintToConsole {{ text: "modifyexplod-arity defender ready" }}
}}
if RoundState = 2 && TeamSide = 1 {{
    if GameTime = 7 {{
        Explod {{ id: 7; anim: 0; removetime: -1; sprpriority: 3; }}
        Explod {{ id: 7; anim: 0; removetime: -1; sprpriority: 5; }}
    }}
    if GameTime = 10 {{
        SaveFile {{ redirectid: (P2, ID); path: "probe.gob"; savedata: map; maps: "exact_only"; maps.include: {FILTERS}; }}
        PrintToConsole {{
            text: "modifyexplod-arity count=%d selected=%d/%d params=%d scalar=%d priority=%d/%d";
            params: NumExplod(7), Var(30), Var(31), Var(32), Var(33),
                    ExplodVar(7, 0, sprpriority), ExplodVar(7, 1, sprpriority);
        }}
    }}
    if GameTime = 11 {{
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "modifyexplod-arity read exact=%.0f known=%.0f"; params: Map(exact_only), Map(known_bonus); }}
    }}
}}
""", expected_map, ["modifyexplod-arity defender ready",
                        f"modifyexplod-arity count=2 selected={index}/{identity} params={value} scalar={scalar} priority={first}/{second}",
                        f"modifyexplod-arity read exact={0 if hot else 7} known=21"]


def cns(case):
    count = 11 if case == "narrow-hit" else 12
    # Native compiles these keys via Go map iteration; independently exercise just one operand.
    scale_read = " + Floor(ExplodVar(7, 1, scale x))" if case == "scale-before-shader" else ""
    value = f"(Var(32) := Var(31) + Var(32) + 5{scale_read})"
    parameters = "\n".join(f"shaderparam.p{i} = {value if i == count - 1 else i}" for i in range(count))
    condition = "GameTime = 99" if case == "skipped" else "GameTime = 8"
    redirect = {"implicit-miss": "", "invalid-redirect": "redirectid = 9009"}.get(case, "redirectid = ID")
    scalar = "scale = (Var(33) := 4)" if case in ("explicit-miss-scalar-first", "implicit-miss", "scale-before-shader") else ""
    index = -1 if case == "all-matches" else 2 if case == "index-miss" else 1
    identity = 99 if "miss" in case and case != "index-miss" else 7
    return f"""[Statedef -2]
[State -2, modifyexplod]
type = ModifyExplod
trigger1 = RoundState = 2 && TeamSide = 1 && {condition}
id = IfElse((Var(31) := {identity}) = {identity} && Var(30) = {index}, {identity}, 119)
{parameters}
index = (Var(30) := {index})
{redirect}
{scalar}
sprpriority = Var(32)
"""


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, "t42-modifyexplod-shader-arity", "modifyexplod-arity ", cns))
