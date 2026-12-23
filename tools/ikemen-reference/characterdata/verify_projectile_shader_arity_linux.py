"""Compare Projectile shader packet visits and actual projectiles through Go Gob saves."""
from verify_text_arity_linux import FILTERS, main

CASES = ("wide", "narrow", "wide-no-redirect", "width-high-operand", "invalid-redirect",
         "skipped", "invalid-animation-fallback", "capacity-with-redirect", "capacity-without-redirect", "self-visible")


def fixture(case):
    spawned = case in ("wide", "narrow", "wide-no-redirect", "width-high-operand", "invalid-animation-fallback", "self-visible")
    hot = spawned and case != "narrow" or case == "capacity-without-redirect"
    authored_action = 99999 if case == "invalid-animation-fallback" else 0
    markers = (5, 13 if case == "self-visible" else 12, authored_action, 0, 3) if spawned else (0, 0, 0, -1, 0)
    expected = {"known_": 0, "known_bonus": 21} if hot else {"exact_only": 7, "known_bonus": 21}
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 2 && Map(arity_init) = 0 {{
    Map(arity_init) := 1;
    Map(exact_only) := 7;
    Map(known_bonus) := 21;
    PrintToConsole {{ text: "projectile-arity defender ready" }}
}}
if RoundState = 2 && TeamSide = 1 {{
    if GameTime = 10 {{
        SaveFile {{ redirectid: (P2, ID); path: "probe.gob"; savedata: map; maps: "exact_only"; maps.include: {FILTERS}; }}
        if NumProjID(7) > 0 {{
            Var(34) := ProjVar(7, 0, anim);
            Var(35) := Floor(ProjVar(7, 0, vel x));
        }} else {{
            Var(34) := -1;
        }}
        PrintToConsole {{
            text: "projectile-arity count=%d evaluated=%d/%d/%d anim=%d vel=%d";
            params: NumProjID(7), Var(30), Var(31), Var(33), Var(34), Var(35);
        }}
    }}
    if GameTime = 11 {{
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "projectile-arity read exact=%.0f known=%.0f"; params: Map(exact_only), Map(known_bonus); }}
    }}
}}
""", expected, ["projectile-arity defender ready",
                    "projectile-arity count=%d evaluated=%d/%d/%d anim=%d vel=%d" % (int(spawned), *markers),
                    f"projectile-arity read exact={0 if hot else 7} known=21"]


def cns(case):
    count = 11 if case == "narrow" else 12
    index = 11 if case == "width-high-operand" else 0
    count_self = " + NumProjID(7)" if case == "self-visible" else ""
    expr = f"(Var(31) := Var(30) + 7 + (Var(33) < 0){count_self})"
    params = "\n".join(f"shaderparam.p{i} = {expr if i == index else (i + 1)}" for i in range(count))
    condition = "GameTime = 99" if case == "skipped" else "GameTime = 8"
    action = 99999 if case == "invalid-animation-fallback" else 0
    redirect = {"wide-no-redirect": "", "capacity-without-redirect": "",
                "invalid-redirect": "redirectid = 9009"}.get(case, "redirectid = ID")
    return f"""[Statedef -2]
[State -2, projectile]
type = Projectile
trigger1 = RoundState = 2 && TeamSide = 1 && {condition}
{redirect}
{params}
projid = (Var(30) := 5) + 2
projanim = (Var(33) := {action})
projremovetime = 30
velocity = 3,0
attr = S, NA
"""


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, "t42-projectile-shader-arity", "projectile-arity ", cns,
                          lambda case: "ProjectileMax = 0" if case.startswith("capacity-") else None))
