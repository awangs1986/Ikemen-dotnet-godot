"""Compare the real ModifyText pre-scan and early-stop widths in fixed Linux Ikemen GO."""
from verify_text_arity_linux import FILTERS, main

CASES = ("wide", "narrow", "missing-prescan", "missing-params-first",
         "missing-scalar-first", "invalid-redirect", "skipped")


def fixture(case):
    wide = case != "narrow"
    args = ["(Var(30) := Var(30) + 1)", "Var(30)",
            *map(str, range(3, 25 if wide else 24)), "(Var(32) := Var(30) + 5)"]
    width = len(args)
    existing = case in ("wide", "narrow")
    redirect = {"missing-prescan": "", "invalid-redirect": "redirectid: 9009;"}.get(case, "redirectid: ID;")
    condition = "GameTime = 99" if case == "skipped" else "GameTime = 8"
    scalar = "removetime: (Var(33) := Var(30));" if case == "missing-scalar-first" else ""
    actual_id = 7 if existing else 19
    hot = case in ("wide", "missing-prescan", "missing-params-first")
    marks = (1, 9, 10, 15, 0) if existing else (1, 9, 9, 0, 0)
    if case in ("invalid-redirect", "skipped"):
        marks = (1, 0, 0, 0, 0)
    expected = {"known_": 0, "known_bonus": 21} if hot else {"exact_only": 7, "known_bonus": 21}
    witnesses = [
        "modify-arity defender ready",
        "modify-arity count=%d index=%d id=%d params=%d scalar=%d" % marks,
        f"modify-arity read exact={0 if hot else 7} known=21",
    ]
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 2 && Map(arity_init) = 0 {{
    Map(arity_init) := 1;
    Map(exact_only) := 7;
    Map(known_bonus) := 21;
    PrintToConsole {{ text: "modify-arity defender ready" }}
}}
if RoundState = 2 && TeamSide = 1 {{
    if GameTime = 7 {{
        Text {{ id: 7; text: "initial"; removetime: -1; font: 0; }}
    }}
    if {condition} {{
        ModifyText {{
            params: {', '.join(args)};
            {redirect}
            {scalar}
            id: IfElse((Var(30) := Var(31)) = 9, {actual_id}, 98);
            text: "{' '.join(['%d'] * width)}";
            index: (Var(31) := 9) - 9;
        }}
    }}
    if GameTime = 10 {{
        SaveFile {{ redirectid: (P2, ID); path: "probe.gob"; savedata: map; maps: "exact_only"; maps.include: {FILTERS}; }}
        PrintToConsole {{ text: "modify-arity count=%d index=%d id=%d params=%d scalar=%d";
            params: NumText(7), Var(31), Var(30), Var(32), Var(33); }}
    }}
    if GameTime = 11 {{
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "modify-arity read exact=%.0f known=%.0f"; params: Map(exact_only), Map(known_bonus); }}
    }}
}}
""", expected, witnesses


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, "t42-modifytext-arity", "modify-arity "))
