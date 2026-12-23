"""Prepare the original character and game data for the flat two-player movement cases."""
import json
from pathlib import Path
import shutil

HERE = Path(__file__).resolve().parent
REFERENCE = HERE.parent
FIGHTER = "chars/reference-walker/reference-walker.def"
CASES = ("cross", "cross-mirrored", "right-corner", "left-corner", "weighted", "scroll",
         "hurt-edge", "no-hurt", "size-only", "embedded", "scaled-jump")


def prepare(root, tape, name):
    if name not in CASES:
        raise ValueError(f"unknown movement case {name}")
    shutil.copytree(REFERENCE / "fixture", root)
    char = root / "chars/reference-walker"
    for suffix in ("air", "cns"):
        with (char / f"walker.{suffix}").open("a") as file:
            file.write("\n" + (HERE / f"jump.{suffix}").read_text())
    stage = root / "stages/reference-flat.def"
    text = stage.read_text()
    p1, p2 = -26, 26
    inputs = [[0, 0] for _ in range(48)]
    if name == "scaled-jump":
        definition = char / "reference-walker.def"
        definition.write_text(definition.read_text().replace("320,240", "640,480"))
        cns = char / "walker.cns"
        # Exercise the localcoord-scaled defaults and an explicit, asymmetric air size box.
        keys = ("yaccel =", "ground.front =", "ground.back =", "air.front =", "air.back =", "height =")
        cns.write_text("\n".join(line for line in cns.read_text().splitlines() if not line.startswith(keys))
                       .replace("[Size]", "[Size]\nair.sizebox = 19,3,-16,-70") + "\n")
        inputs[3] = [1, 0]
    elif name.startswith("cross"):
        jumper = int(name.endswith("mirrored"))
        inputs[3][jumper] = 1
        for frame in range(36, 43):
            inputs[frame][jumper] = 8 if jumper else 4
            inputs[frame][1-jumper] = 4 if jumper else 8
    elif name == "embedded":
        # Match the Godot editor's embedded stage and approach on foot before jumping.
        p1, p2 = -60, 60
        inputs = [[0, 0]] * 2 + [[8, 0]] * 18 + [[1, 0]] + [[0, 0]] * 33 + [[4, 8]] * 6 + [[0, 0]] * 2
    elif name in ("hurt-edge", "no-hurt", "size-only"):
        p1, p2 = -12, 12
        inputs = [[0, 0]] * 2 + [[8, 4]] * 4 + [[0, 0]] * 2
        cns = char / "walker.cns"
        cns.write_text(cns.read_text().replace("walk.fwd = 2.75", "walk.fwd = 2"))
        if name != "hurt-edge":
            air = char / "walker.air"
            air.write_text(air.read_text().replace("Clsn2Default: 1\nClsn2[0] = -10,-22,10,0", "Clsn2Default: 0"))
        if name == "size-only":
            with cns.open("a") as file:
                file.write("\n[Statedef -2]\n[State -2, push without Clsn2]\ntype = AssertSpecial\n"
                           "trigger1 = 1\nflag = SizePushOnly\n")
    else:
        left = name == "left-corner"
        p1, p2 = (-136, -108) if left else (108, 136)
        inputs = [[0, 0]] * 2 + [[8, 4]] * 6
        inputs += ([[0, 4]] if left else [[8, 0]]) * 48 + [[0, 0]] * 2
        if name != "scroll":
            text = text.replace("boundleft = -160", "boundleft = 0").replace("boundright = 160", "boundright = 0")
        if name == "weighted":
            # Non-unit localcoord, asymmetric boxes and unequal mass exercise both weighted passes.
            second = root / "chars/second"
            shutil.copytree(char, second)
            definition = second / "reference-walker.def"
            definition.write_text(definition.read_text().replace("320,240", "640,480"))
            cns = second / "walker.cns"
            cns.write_text(cns.read_text().replace("[Size]", "[Size]\nweight = 150\npushfactor = 0.75")
                           .replace("ground.back = 12", "ground.back = 14").replace("ground.front = 12", "ground.front = 18"))
            air = second / "walker.air"
            air.write_text(air.read_text().replace("-10,-22,10,0", "-30,-44,30,0"))
            script = root / "reference/match.lua"
            script.write_text(script.read_text().replace("assert(addStage(", 'assert(addChar("second/reference-walker.def"))\nassert(addStage(')
                              .replace("selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)"))
    stage.write_text(text.replace("p1startx = -60", f"p1startx = {p1}").replace("p2startx = 60", f"p2startx = {p2}"))
    tape.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": inputs}) + "\n")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("case", choices=CASES)
    parser.add_argument("game", type=Path)
    parser.add_argument("tape", type=Path)
    args = parser.parse_args()
    prepare(args.game, args.tape, args.case)
