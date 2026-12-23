"""Compare actual received HitDef.forcecrouch reaction, with non-forced controls."""
from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main


CASES = ("omitted", "enabled", "explicit-zero", "trip", "lethal")


def fixture(case):
    force = "" if case == "omitted" else f"forcecrouch: {int(case != 'explicit-zero')};"
    reaction = "Trip" if case == "trip" else "High"
    damage = 200 if case == "lethal" else 45
    return f"""[Statedef -3]
if RoundState = 2 && GameTime = 6 {{
    PosSet {{ x: 10 * (2 * TeamSide - 3); }}
}}
if RoundState = 2 && GameTime = 7 && TeamSide = 1 {{
    ChangeState {{ value: 1820; }}
}}
if TeamSide = 2 && GameTime >= 9 && GameTime <= 13 {{
    PrintToConsole {{
        text: "forced-crouch tick=%d state=%d crouch=%d anim=%d life=%d";
        params: GameTime, StateNo, Floor(StateType = C), Anim, Life;
    }}
}}
[Statedef 1820; type: S; movetype: A; physics: N; anim: 200; ctrl: 0;]
if Time = 0 {{
    HitDef {{
        attr: S, NA; damage: {damage},0; hitflag: MAF; guardflag: MA;
        pausetime: 3,5; ground.type: {reaction}; ground.hittime: 9; ground.velocity: 0,0;
        sparkno: -1; guard.sparkno: -1; hitsound: -1; guardsound: -1; {force}
    }}
}}
[Statedef 5000; anim: 20; movetype: H; physics: N; ctrl: 0;]
[Statedef 5010; anim: 11; movetype: H; physics: N; ctrl: 0;]
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("forced-crouch ")]
    first, contact, received = rows[:3]
    state = {"enabled": 5010, "trip": 5070}.get(case, 5000)
    crouch = int(case in ("enabled", "lethal"))
    action = {"enabled": 11, "trip": 5070}.get(case, 5000)
    life = 0 if case == "lethal" else 85
    if first != "forced-crouch tick=9 state=0 crouch=0 anim=0 life=130":
        raise ValueError(f"{case}/{engine}: no untouched standing defender: {first}")
    if contact != f"forced-crouch tick=10 state={state} crouch={crouch} anim=0 life=130":
        raise ValueError(f"{case}/{engine}: wrong immediate posture or state: {contact}")
    # StateDef initialization after contact can override the posture. The hit
    # itself must set it before entry; compare the action and life separately.
    received = " ".join(field for field in received.split() if not field.startswith("crouch="))
    if received != f"forced-crouch tick=11 state={state} anim={action} life={life}":
        raise ValueError(f"{case}/{engine}: wrong aftermath of genuine contact: {received}")
    return [first, contact, received]


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture))
