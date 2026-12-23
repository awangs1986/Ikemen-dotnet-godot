"""Authoritative hit-confirm content shared by the playable Godot preset and original Go matches."""
import argparse
from dataclasses import dataclass
import json
from pathlib import Path
import shutil

HERE = Path(__file__).resolve().parent
REF = HERE.parent
SHARED = REF.parents[1] / "samples/Shared/HitConfirm"
FIGHTER = "chars/hit-confirm/fighter.def"
STAGE = "stages/hit-confirm.def"
COMMAND = "qcf_x"


@dataclass(frozen=True)
class Case:
    name: str
    finish: int | None
    result: str = "hit"
    mirror: bool = False
    first: int = 2
    last: int = 4
    slot: int = 1
    wrong_direction: bool = False
    rule: str = "hit"


CASES = [Case(f"hit-{n}", n) for n in range(5, 13)] + [
    Case("normal-only", None),
    Case("mirror-buffer", 8, mirror=True), Case("mirror-first", 9, mirror=True),
    Case("mirror-last", 10, mirror=True), Case("mirror-late", 11, mirror=True),
    Case("mirror-wrong-way", 9, mirror=True, wrong_direction=True), Case("second-player", 9, slot=2),
    Case("blocked-first", 9, result="guard"), Case("blocked-last", 10, result="guard"),
    Case("miss-first", 9, result="whiff"), Case("miss-last", 10, result="whiff"),
    Case("delayed-early", 9, first=4, last=5), Case("delayed-first", 10, first=4, last=5),
    Case("delayed-last", 11, first=4, last=5), Case("delayed-late", 12, first=4, last=5),
    Case("authored-guard", 9, result="guard", rule="guard"),
    Case("miss-inside-first", 6, result="whiff"), Case("miss-inside-last", 7, result="whiff"),
    Case("guard-inside", 8, result="guard"), Case("shifted-no-input", None, first=4, last=5),
]
BY_NAME = {c.name: c for c in CASES}


def prepare(game, case):
    shutil.copytree(REF / "fixture", game)
    folder = (game / FIGHTER).parent
    folder.mkdir()
    vendor = REF / "independent/third-party/FightersParadise"
    dummy = vendor / "assets/trainingdummy"
    for path in [*(SHARED / n for n in ("fighter.def", "fighter.cmd", "body.cns", "moves.cns", "moves.air")),
                 REF / "guard/fighter/guard.cns", REF / "movement/jump.cns",
                 REF / "fixture/chars/reference-walker/common.cns", vendor / "LICENSE",
                 dummy / "trainingdummy.sff", dummy / "trainingdummy.snd"]:
        shutil.copyfile(path, folder / path.name)
    script = folder / "moves.cns"
    text = script.read_text().replace("Time >= 2", f"Time >= {case.first}").replace("Time <= 4", f"Time <= {case.last}")
    if case.rule == "guard":
        text = text.replace("MoveHit > 0", "MoveGuarded > 0").replace("MoveGuarded = 0", "MoveHit = 0")
    script.write_bytes(text.encode())
    stage = (SHARED / "practice.def").read_text()
    a, b = (-21, 22) if case.result == "whiff" else (-18, 18)
    stage = stage.replace("p1startx = -18", f"p1startx = {b if case.mirror else a}")
    stage = stage.replace("p2startx = 18", f"p2startx = {a if case.mirror else b}")
    if case.mirror:
        stage = stage.replace("p1facing = 1", "p1facing = -1").replace("p2facing = -1", "p2facing = 1")
    (game / STAGE).write_bytes(stage.encode())
    lua = game / "reference/match.lua"
    lua.write_bytes(lua.read_text().replace('reference-walker/reference-walker.def', 'hit-confirm/fighter.def')
                    .replace('stages/reference-flat.def', STAGE).encode())
    for file in game.rglob("*"):
        if file.suffix in {".cns", ".cmd", ".air", ".def", ".ini", ".lua"}:
            raw = file.read_bytes()
            if b"\r\n" in raw:
                file.write_bytes(raw.replace(b"\r\n", b"\n"))
    tape = {"schema": 1, "seed": 783, "inputs": [[0, 0] for _ in range(35)]}
    slot = case.slot - 1
    tape["inputs"][3][slot] = 16
    right = (case.slot == 1) != case.mirror
    if case.result == "guard":
        for tick in (4, 5):
            tape["inputs"][tick][1-slot] = 8 if right else 4
    if case.finish is not None:
        direction = 8 if right != case.wrong_direction else 4
        for index, bits in enumerate((2, 2 | direction, direction | 128)):
            tape["inputs"][case.finish - 2 + index][slot] |= bits
    return tape


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("case", choices=BY_NAME)
    parser.add_argument("game", type=Path)
    parser.add_argument("input", type=Path)
    args = parser.parse_args()
    args.input.write_bytes((json.dumps(prepare(args.game, BY_NAME[args.case])) + "\n").encode())
