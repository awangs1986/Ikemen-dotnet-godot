"""Native LIFE42-style Windows probes for the active caller and LifeAdd floor."""
from state_matrix import ARGUMENTS, candidate_arguments
import state_matrix

CASES = tuple(f"{version}-{branch}" for version in ("legacy", "ikemen")
              for branch in ("implicit", "absolute", "stay", "killzero"))


def mark(label):
    return (
        f'PrintToConsole {{ text: "[r23life] {label} %d %d %d %d %d %d %d %d"; '
        "params: GameTime, PlayerNo, ID, StateNo, (StateOwner, ID), Life, Alive, Var(43); }"
    )


def role_script(case, player):
    _, branch = case.split("-")
    out = ["[Statedef -4]"]
    out.append("if GameTime >= 5 { " + mark("before") + " }")
    if player == 1:
        initial = 7 if branch == "killzero" else 500
        out.append(f"if GameTime = 7 {{ DefenceMulSet {{ value: 2; multype: 1; onhit: 0; }} "
                   f"LifeSet {{ value: {initial}; }} SelfState {{ value: 4880; readplayerid: (P2, ID); }} }}")
        out.append("[Statedef 4881; type: S; movetype: I; physics: N; ctrl: 0;]")
    else:
        out.append("[Statedef 4880; type: S; movetype: I; physics: N; ctrl: 0;]")
        out.append("if Time = 1 {")
        out.append(mark("borrowed"))
        if branch != "stay":
            out.append("SelfState { value: 4881; continue: 1; }")
        absolute = " absolute: 1;" if branch in ("absolute", "killzero") else ""
        amount = -20 if branch == "killzero" else 20
        out.append(f"LifeAdd {{ value: (Var(43) := Var(43) + 1) * ({amount}); kill: 0;{absolute} }}")
        out.append(mark("applied"))
        out.append("}")
    return "\n".join(out) + "\n"


def scene(case):
    tape = state_matrix.scene("borrow-active")
    tape.update(id="r23statelife-" + case)
    return tape


def prepare(game, case, bundle):
    if case not in CASES:
        raise ValueError(case)
    state_matrix.prepare(game, "borrow-active", bundle)
    for player, actor in enumerate(("reference-walker", "receiver"), 1):
        folder = game / "chars" / actor
        definition = folder / "reference-walker.def"
        if (player == 1) == case.startswith("ikemen-"):
            raw = definition.read_bytes().replace(b"[Info]\n", b"[Info]\nikemenversion = 1.0\n")
            definition.write_bytes(raw)
        (folder / "subjects.zss").write_bytes(role_script(case, player).encode())
    return scene(case)
