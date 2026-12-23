"""Authored cross-localcoord Helper throw fixtures; the Reference Walker notice applies."""
import argparse
import importlib.util
import json
from pathlib import Path
import shutil

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("reference_hits_cases", HERE.parent / "hits" / "cases.py")
cases = importlib.util.module_from_spec(spec)
spec.loader.exec_module(cases)
RECEIVER = "chars/receiver/reference-walker.def"
MODES = ("main", "whiff", "interrupt", "round-bound")


def prepare(root, mode):
    if mode not in MODES:
        raise ValueError(f"Unknown Helper throw fixture {mode}")
    cases.prepare(root, "near")
    attacker = (root / cases.FIGHTER).parent
    receiver = (root / RECEIVER).parent
    shutil.copytree(attacker, receiver)
    definition = receiver / "reference-walker.def"
    receiver_sources = ("st1 = break-throw.zss\nst2 = state-witness.zss" if mode == "interrupt"
                        else "st1 = state-witness.zss")
    definition.write_text(definition.read_text().replace("320,240", "640,480")
                          .replace("st = walker.cns", "st = walker.cns\n" + receiver_sources))
    definition = attacker / "reference-walker.def"
    attacker_sources = "st = walker.cns\nst1 = helper-throw.zss"
    if mode == "round-bound":
        attacker_sources += "\nst2 = helper-round-bound.zss"
        shutil.copyfile(HERE / "helper-throw-round-bound.zss", attacker / "helper-round-bound.zss")
    definition.write_text(definition.read_text().replace("st = walker.cns", attacker_sources))
    shutil.copyfile(HERE / "helper-throw-a02.zss", attacker / "helper-throw.zss")
    shutil.copyfile(HERE / "helper-throw-witness.zss", receiver / "state-witness.zss")
    if mode == "interrupt":
        shutil.copyfile(HERE / "helper-throw-interrupt.zss", receiver / "break-throw.zss")
    air = attacker / "walker.air"
    air.write_text(air.read_text() + "\n[Begin Action 881]\n0,0,3,1,2\n0,0,-5,0,2\n0,0,9,0,-1\n")
    lua = root / "reference/match.lua"
    lua.write_text(lua.read_text().replace("for player = 1, 2 do",
                   'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
                   .replace("selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)"))
    if mode == "whiff":
        stage = root / "stages/reference-flat.def"
        stage.write_text(stage.read_text().replace("p2startx = 18", "p2startx = 120"))
    return {"schema": 1, "id": f"t44-native-helper-throw-{mode}", "entry": "engine", "seed": 1729,
            "arguments": ["-nojoy", "-nosound", "-config", "reference/config.ini"],
            "input": [{"domain": "battle", "tick": 3, "players": [0, 128]}] if mode == "interrupt" else [],
            "limits": {"battle": 18, "ui": 0}, "prevent_frame_skip": True, "observe_helpers": True}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("mode", choices=MODES)
    parser.add_argument("game", type=Path)
    parser.add_argument("scene", type=Path)
    args = parser.parse_args()
    args.scene.write_text(json.dumps(prepare(args.game, args.mode), indent=2) + "\n")
