"""Exercise the receiver-root AIR/SFF route for LifebarAction anim s."""
import os
import re
import shutil

from verify_animation_checkpoint_arity_linux import copy_private_fixture
from verify_checkpoint_helper_linux import INPUT_COUNT, main

CASES = ("default", "own", "redirected", "invalid-redirect", "static-over-own")


def stage(base, _stock):
    fight = base / "reference/fight.def"
    os.link(base / "chars/hit-confirm/robot.sff", base / "reference/fight-hud.sff")
    source = fight.read_text().replace("spr =\n", "sff = fight-hud.sff\n", 1)
    action = "[Action]\nteam1.pos = 120,44\nteam2.pos = 200,44\n\n"
    source, count = re.subn(r"(?ims)^\[Action\]\s*\r?\n.*?(?=^\[|\Z)", action, source, count=1)
    if not count:
        source += "\n" + action
    fight.write_text(source + "\n[Begin Action 4460]\n0,1,0,0,2\n0,1,0,0,-1\n")


def characters(base, first, second):
    for index, path in enumerate((first, second), 1):
        definition = base / path
        folder = definition.parent
        air = f"probe-player-{index}.air"
        sff = f"probe-player-{index}.sff"
        (folder / air).write_text((folder / "robot.air").read_text() +
            f"\n[Begin Action 4460]\n{0 if index == 1 else 20},0,0,0,2\n20,{1 if index == 1 else 2},0,0,-1\n")
        shutil.copyfile(folder / "robot.sff", folder / sff)
        text = definition.read_text().replace("anim = robot.air", f"anim = {air}").replace(
            "sprite = robot.sff", f"sprite = {sff}")
        if index == 2:
            text = text.replace("localcoord = 320,240", "localcoord = 640,480")
        definition.write_text(text)


def fixture(case):
    prefix = "" if case == "default" else "s"
    redirect = {"redirected": "redirectid: (P2, ID);",
                "invalid-redirect": "redirectid: (Var(46) := 9009);"}.get(case, "")
    sprite = "spr: 0,1;" if case == "static-over-own" else ""
    return f"""[Statedef -3]
if RoundState = 2 && TeamSide = 1 && GameTime = 8 {{
    LifebarAction {{ {redirect} {sprite} anim: {prefix}(Var(45) := 4460); time: 12; }}
    PrintToConsole {{
        text: "lifebar-own-air animation=%d redirect=%d";
        params: Var(45), Var(46);
    }}
}}
""", [[0, 0] for _ in range(INPUT_COUNT)], {}


def observed(case, console, engine):
    rows = [line for line in console.splitlines() if line.startswith("lifebar-own-air ")]
    animation = 0 if case == "invalid-redirect" else 4460
    redirect = 9009 if case == "invalid-redirect" else 0
    if rows != [f"lifebar-own-air animation={animation} redirect={redirect}"]:
        raise ValueError(f"{case}/{engine}: wrong AIR script operands or redirect: {rows}")
    return rows


if __name__ == "__main__":
    raise SystemExit(main(CASES, fixture, observed, copy_fixture_file=copy_private_fixture,
                          opponent_script=lambda case: fixture(case)[0], setup_base=stage, setup_characters=characters))
