"""R19 engine fixtures. The WITNESS through expand block is from tools/check_cpu_throw_paths.py."""
import importlib.util
from pathlib import Path

HERE = Path(__file__).resolve().parent.parent
MODES = ("main", "whiff", "interrupt", "round-bound")


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


WITNESS = """
[Statedef -2]
ignoreHitPause if TeamSide = 2 && !IsHelper && RoundState >= 2 {
    PrintToConsole { text: "[throw-motion] %d %d %d %d %d %d %d %d %d %d %d %d";
        params: GameTime, StateNo, Time, (StateOwner, ID), InCustomState, Anim, AnimPlayerNo, SpritePlayerNo, InCustomAnim, Ctrl, GetHitVar(IsBound), HitPauseTime }
}
"""

LAND = """
[Statedef 5050; type: A; movetype: H; physics: N; ctrl: 0; anim: 5000; velset: 0,1.5;]
if Pos Y >= 0 {
    PosSet { y: 0 }
    ChangeState { value: 5100 }
}
[Statedef 5100; type: L; movetype: H; physics: N; ctrl: 0; anim: 5000; velset: 0,0;]
if Time = 2 { ChangeState { value: 5120 } }
[Statedef 5120; type: S; movetype: I; physics: N; ctrl: 0; anim: 0;]
if Time = 2 { ChangeState { value: 0; ctrl: 1 } }
"""

ACTION = {
    "turn": "Turn {}",
    "pause": "Pause { time: 3; movetime: 0 }",
    "super": "SuperPause { time: 3; movetime: 0; anim: -1; unhittable: 0; p2defmul: 1 }",
    "freeze": "ModifyPlayer { hitpausetime: 3 }",
    "freeze-target": "ModifyPlayer { redirectid: (Target, ID); hitpausetime: 3 }",
}
NAMES = (*MODES, *ACTION, "initial-pause", "wall-right", "wall-left", "landing", "recovery")


def replace(text, old, new):
    require(text.count(old) == 1, "expected one anchor: " + old)
    return text.replace(old, new)


def expand(game, label, scene):
    file = game / "chars/reference-walker/helper-throw.zss"
    script = file.read_text()
    scene["id"] = "t44-cpu-" + label
    if label in ACTION:
        script = replace(script, "ChangeAnim { value: 200", "if Time = 2 && var(51) = 0 { var(51) := 1; " + ACTION[label] + " }\nChangeAnim { value: 200")
    elif label == "initial-pause":
        script = replace(script, "pausetime: 0,0", "pausetime: 3,3")
    elif label in ("landing", "recovery"):
        if label == "landing":
            script = replace(script, "SelfState { value: 0; anim: 0; ctrl: 1 }", "SelfState { value: 5050; ctrl: 0 }")
        receiver = game / "chars/receiver/state-witness.zss"
        receiver.write_text(receiver.read_text() + LAND)
        scene["limits"]["battle"] = 25
        scene["input"].append({"domain": "battle", "tick": 18, "players": [0, 16]})
    elif label.startswith("wall-"):
        d = 1 if label.endswith("right") else -1
        stage = game / "stages/reference-flat.def"
        text = stage.read_text()
        for field, old, value in (("boundleft", -160, 0), ("boundright", 160, 0),
                                  ("p1startx", -18, 108*d), ("p2startx", 18, 144*d),
                                  ("p1facing", 1, d), ("p2facing", -1, -d)):
            text = replace(text, f"{field} = {old}", f"{field} = {value}")
        stage.write_text(text)
        script = replace(script, "postype: none; pos: 0,0; facing: 1", f"postype: none; pos: {126*d},0; facing: {d}")
        script = replace(script, "time: 5; pos: 23,-3", "time: 5; pos: 40,-3")
    else:
        raise ValueError(label)
    file.write_text(script)


CASES = tuple(name + suffix for name in NAMES for suffix in ("-base", ""))


def prepare(game, mode, root=HERE):
    if mode not in CASES:
        raise ValueError(mode)
    label = mode.removesuffix("-base")
    name = label if label in MODES else "interrupt" if label == "recovery" else "main"
    spec = importlib.util.spec_from_file_location("throw_fixture", root / "headless/helper_throw_cases.py")
    fixture = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(fixture)
    require(tuple(fixture.MODES) == MODES, "Helper throw variants changed")
    scene = fixture.prepare(game, name)
    if label not in MODES:
        expand(game, label, scene)
    if mode == label:
        receiver = game / "chars/receiver/state-witness.zss"
        receiver.write_text(receiver.read_text() + WITNESS)
    scene.update(id="r19-" + label, observe_damage=True)
    return scene
