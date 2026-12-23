"""Compare actual Explod creation, packet visits, operand effects, and Go Gob roundtrips."""
from verify_text_arity_linux import FILTERS, main

CASES = ("wide", "narrow", "wide-last-parameter", "invalid-redirect", "skipped",
         "failed-animation", "capacity-with-redirect", "capacity-without-redirect")


def fixture(case):
    creates = case in ("wide", "narrow", "wide-last-parameter")
    evaluates = creates or case == "failed-animation"
    hot = case in ("wide", "wide-last-parameter", "failed-animation", "capacity-without-redirect")
    expected = {"known_": 0, "known_bonus": 21} if hot else {"exact_only": 7, "known_bonus": 21}
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 2 && Map(arity_init) = 0 {{
    Map(arity_init) := 1;
    Map(exact_only) := 7;
    Map(known_bonus) := 21;
    PrintToConsole {{ text: "explod-arity defender ready" }}
}}
if RoundState = 2 && TeamSide = 1 {{
    if GameTime = 10 {{
        SaveFile {{ redirectid: (P2, ID); path: "probe.gob"; savedata: map; maps: "exact_only"; maps.include: {FILTERS}; }}
        PrintToConsole {{ text: "explod-arity count=%d evaluated=%d/%d"; params: NumExplod(7), Var(30), Var(31); }}
    }}
    if GameTime = 11 {{
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "explod-arity read exact=%.0f known=%.0f"; params: Map(exact_only), Map(known_bonus); }}
    }}
}}
""", expected, ["explod-arity defender ready",
                    f"explod-arity count={int(creates)} evaluated=" + ("5/12" if evaluates else "0/0"),
                    f"explod-arity read exact={0 if hot else 7} known=21"]


def cns(case):
    count = 11 if case == "narrow" else 12
    side_effect_slot = 11 if case == "wide-last-parameter" else 0
    expression = "(Var(31) := Var(30) + 7)"
    parameters = "\n".join(f"shaderparam.p{i} = {expression if i == side_effect_slot else i + 1}" for i in range(count))
    condition = "GameTime = 99" if case == "skipped" else "GameTime = 8"
    redirect = {"invalid-redirect": "redirectid = 9009", "capacity-without-redirect": ""}.get(case, "redirectid = ID")
    animation = 99999 if case == "failed-animation" else 0
    return f"""[Statedef -2]
[State -2, explod]
type = Explod
trigger1 = RoundState = 2 && TeamSide = 1 && {condition}
{redirect}
{parameters}
anim = {animation}
id = (Var(30) := 5) + 2
removetime = -1
shader = ""
"""


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, "t42-explod-shader-arity", "explod-arity ", cns,
                          lambda case: "ExplodMax = 0" if case.startswith("capacity-") else None))
