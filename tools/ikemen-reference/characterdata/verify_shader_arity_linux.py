"""Test actual ShaderSet packet widths through Go Gob outputs and script readback."""
from verify_text_arity_linux import FILTERS, main

CASES = ("wide", "narrow", "no-redirect", "invalid-redirect", "skipped")


def fixture(case):
    count = 11 if case == "narrow" else 12
    condition = "GameTime = 99" if case == "skipped" else "GameTime = 8"
    redirect = {"no-redirect": "", "invalid-redirect": "redirectid: 9009;"}.get(case, "redirectid: ID;")
    params = " ".join(f"shaderparam.p{i}: {i + 1};" for i in range(1, count))
    executed = case not in ("invalid-redirect", "skipped")
    hot = executed and count == 12
    expected = {"known_": 0, "known_bonus": 21} if hot else {"exact_only": 7, "known_bonus": 21}
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 2 && Map(arity_init) = 0 {{
    Map(arity_init) := 1;
    Map(exact_only) := 7;
    Map(known_bonus) := 21;
    PrintToConsole {{ text: "shader-arity defender ready" }}
}}
if RoundState = 2 && TeamSide = 1 {{
    if {condition} {{
        ShaderSet {{
            {params}
            shaderparam.p0: (Var(31) := Var(30) + 7);
            {redirect}
            time: (Var(30) := 5);
            shader: "";
        }}
    }}
    if GameTime = 10 {{
        SaveFile {{ redirectid: (P2, ID); path: "probe.gob"; savedata: map; maps: "exact_only"; maps.include: {FILTERS}; }}
        PrintToConsole {{ text: "shader-arity evaluated=%d/%d"; params: Var(30), Var(31); }}
    }}
    if GameTime = 11 {{
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "shader-arity read exact=%.0f known=%.0f"; params: Map(exact_only), Map(known_bonus); }}
    }}
}}
""", expected, ["shader-arity defender ready", "shader-arity evaluated=" + ("5/12" if executed else "0/0"),
                   f"shader-arity read exact={0 if hot else 7} known=21"]


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, "t42-shaderset-arity", "shader-arity "))
