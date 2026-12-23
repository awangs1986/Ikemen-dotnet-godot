"""Compare real ModifyProjectile selection and shader packet effects through Gob."""
from verify_text_arity_linux import FILTERS, main

CASES = ("wide", "narrow", "all-matches", "implicit-miss", "explicit-miss-wide-first",
         "explicit-miss-scalar-first", "index-miss", "invalid-redirect", "skipped",
         "old-velocity-before-shader", "redirected-slot")
MATCHES = ("wide", "narrow", "all-matches", "old-velocity-before-shader", "redirected-slot")


def fixture(case):
    hot = case not in ("narrow", "explicit-miss-scalar-first", "invalid-redirect", "skipped")
    value = 6 if case in ("old-velocity-before-shader", "redirected-slot") else 12 if case in MATCHES else 0
    idx = -1 if case == "all-matches" else 2 if case == "index-miss" else 1
    target_id = 99 if "miss" in case and case != "index-miss" else 7
    if case in ("invalid-redirect", "skipped"):
        target_id, idx = 0, 0
    second = 6 if case in ("old-velocity-before-shader", "redirected-slot") else 2
    side = 2 if case == "redirected-slot" else 1
    scope = "P2, " if side == 2 else ""
    expected = {"known_": 0, "known_bonus": 21} if hot else {"exact_only": 7, "known_bonus": 21}
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 2 && Map(arity_init) = 0 {{
    Map(arity_init) := 1;
    Map(exact_only) := 7;
    Map(known_bonus) := 21;
    PrintToConsole {{ text: "modifyprojectile-arity defender ready" }}
}}
if RoundState = 2 && TeamSide = {side} && GameTime = 7 {{
    Projectile {{ projid: 7; projanim: 0; projremovetime: 30; velocity: 1,0; attr: S, NA; }}
    Projectile {{ projid: 7; projanim: 0; projremovetime: 30; velocity: 2,0; attr: S, NA; }}
}}
if RoundState = 2 && TeamSide = 1 {{
    if GameTime = 10 {{
        SaveFile {{ redirectid: (P2, ID); path: "probe.gob"; savedata: map; maps: "exact_only"; maps.include: {FILTERS}; }}
        PrintToConsole {{
            text: "modifyprojectile-arity count=%d selected=%d/%d value=%d scalar=%d velocities=%d/%d";
            params: ({scope}NumProjID(7)), Var(30), Var(31), Var(32), Var(33),
                    Floor({scope}ProjVar(7, 0, vel x)), Floor({scope}ProjVar(7, 1, vel x));
        }}
    }}
    if GameTime = 11 {{
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "modifyprojectile-arity read exact=%.0f known=%.0f"; params: Map(exact_only), Map(known_bonus); }}
    }}
}}
""", expected, ["modifyprojectile-arity defender ready",
                   f"modifyprojectile-arity count=2 selected={target_id}/{idx} value={value} scalar=0 velocities=1/{second}",
                   f"modifyprojectile-arity read exact={0 if hot else 7} known=21"]


def cns(case):
    count = 11 if case == "narrow" else 12
    if case in ("old-velocity-before-shader", "redirected-slot"):
        scope = "P2, " if case == "redirected-slot" else ""
        value = f"(Var(32) := Floor({scope}ProjVar(7, 1, vel x)))"
    else:
        value = "(Var(32) := Var(30) + Var(32) + 5)"
    params = "\n".join(f"shaderparam.p{i} = {value if i == count - 1 else i}" for i in range(count))
    condition = "GameTime = 99" if case == "skipped" else "GameTime = 8"
    redirect = {"implicit-miss": "", "invalid-redirect": "redirectid = 9009",
                "redirected-slot": "redirectid = P2, ID"}.get(case, "redirectid = ID")
    payload = {"old-velocity-before-shader": "velocity = 6,0", "redirected-slot": "velocity = 6,0",
               "explicit-miss-scalar-first": "projremovetime = (Var(33) := 20)",
               "implicit-miss": "projremovetime = (Var(33) := 20)"}.get(case, "")
    idx = -1 if case == "all-matches" else 2 if case == "index-miss" else 1
    identity = 99 if "miss" in case and case != "index-miss" else 7
    return f"""[Statedef -2]
[State -2, modifyprojectile]
type = ModifyProjectile
trigger1 = RoundState = 2 && TeamSide = 1 && {condition}
{redirect}
index = (Var(31) := {idx}) + IfElse(Var(30) = {identity}, 0, 20)
id = (Var(30) := {identity})
{params}
{payload}
"""


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, "t42-modifyprojectile-shader-arity", "modifyprojectile-arity ", cns))
