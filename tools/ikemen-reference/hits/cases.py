"""Assemble independent game directories from the walking fixture and the standing normal."""
import argparse
import json
from pathlib import Path
import shutil

HERE = Path(__file__).resolve().parent
REFERENCE = HERE.parent
FIGHTER = "chars/reference-walker/reference-walker.def"
CASES = ("near", "edge", "outside", "mirror", "trade", "trade-mirror", "changed", "priority", "repeat",
         "scaled", "rearmed", "runtime")


def prepare(directory, name):
    shutil.copytree(REFERENCE / "fixture", directory)
    character = directory / "chars/reference-walker"
    for extension in ("cmd", "cns", "air"):
        target = character / ("walker." + extension)
        content = target.read_text()
        if extension == "cmd":
            content = (HERE / "fighter/button.cmd").read_text() + "\n" + content
        content += "\n" + (HERE / "fighter" / ("strike." + extension)).read_text()
        if name == "changed" and extension == "cns":
            content = content.replace("damage = 45,0", "damage = 12 + 5,0").replace("pausetime = 3,5", "pausetime = 1,3")
        if name == "scaled" and extension == "cns":
            content = (content.replace("xscale = 1", "xscale = 1.25").replace("yscale = 1", "yscale = .75")
                       .replace("[Size]", "[Size]\ndraw.offset = 3,-2"))
        if name == "scaled" and extension == "air":
            content = content.replace("0,0,0,0,1\n", "0,0,80,-51,1,H\n")
        if name == "rearmed" and extension == "cns":
            content = content.replace("trigger1 = Time = 0\nattr", "trigger1 = Time = 0\ntrigger2 = Time = 3\nattr")
        if name == "runtime" and extension == "cns":
            content = (content.replace("damage = 45,0", "damage = 17 + Random % 11, 0")
                       .replace("attack = 100", "attack = 150").replace("defence = 100", "defence = 120")
                       .replace("ground.velocity = 0,0", "ground.velocity = -2.25,0")
                       .replace("ground.slidetime = 0", "ground.slidetime = 7")
                       .replace("trigger1 = AnimTime = 0", "trigger1 = AnimTime = 0\n"
                                "trigger2 = MoveHit = 1 && MoveContact = 1 && MoveGuarded = 0 && HitPauseTime = 0"))
        target.write_text(content)
    reverse = name in ("mirror", "trade-mirror")
    p1, p2 = (-21, 21) if name == "edge" else (-21, 22) if name == "outside" else (-18, 18)
    stage = directory / "stages/reference-flat.def"
    stage.write_text(stage.read_text().replace("p1startx = -60", f"p1startx = {p2 if reverse else p1}")
                     .replace("p2startx = 60", f"p2startx = {p1 if reverse else p2}")
                     .replace("p1facing = 1", f"p1facing = {-1 if reverse else 1}")
                     .replace("p2facing = -1", f"p2facing = {1 if reverse else -1}"))
    if name == "priority":
        other = directory / "chars/second"
        shutil.copytree(character, other)
        cns = other / "walker.cns"
        cns.write_text(cns.read_text().replace("attr = S, NA", "attr = S, NA\npriority = 6, hit"))
        lua = directory / "reference/match.lua"
        lua.write_text(lua.read_text().replace("for player = 1, 2 do",
                       'assert(addChar("second/reference-walker.def"))\nfor player = 1, 2 do')
                       .replace("selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)"))
    # A checkout or text writer may use CRLF on Windows. Match the input bytes
    # identified in the pinned observer provenance, including unmodified inputs.
    for path in directory.rglob("*"):
        if path.suffix in {".cmd", ".cns", ".air", ".def", ".ini", ".lua"}:
            raw = path.read_bytes()
            if b"\r\n" in raw:
                path.write_bytes(raw.replace(b"\r\n", b"\n"))
    both = name in ("trade", "trade-mirror", "priority")
    return {"schema": 1, "seed": 783, "inputs": [
        [16 if frame == 3 or (name == "repeat" and frame == 17) else 0, 16 if both and frame == 3 else 0]
        for frame in range(34 if name == "repeat" else 21)
    ]}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("case", choices=CASES)
    parser.add_argument("game", type=Path)
    parser.add_argument("input", type=Path)
    args = parser.parse_args()
    args.input.write_text(json.dumps(prepare(args.game, args.case)) + "\n")
