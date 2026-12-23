"""Prepare R18 engine fixtures with the stock reference walker and isolated digital inputs."""
import importlib.util
import json
from pathlib import Path
import shutil

HERE = Path(__file__).resolve().parent.parent
HITS = ("trade", "trade-mirror", "edge", "outside")
MOVES = ("cross", "cross-mirrored", "left-corner", "right-corner")
OWNERS = ("different-owner", "same-owner", "ordinary-follow", "second-defender-owned")
EXTRA = ("edge-mirror", "outside-mirror", *(key + "-mirror" for key in OWNERS),
         "cancel", "cancel-mirror", "separate", "separate-mirror")
CASES = HITS + MOVES + OWNERS + EXTRA
ARGS = ["-nojoy", "-nosound", "-config", "reference/config.ini"]
NATIVE = [*ARGS, "-p2", "receiver/reference-walker.def", "-s", "stages/reference-flat.def",
          "-fight", "reference/fight.def", "-rounds", "1"]


def load(root, path):
    spec = importlib.util.spec_from_file_location("contact_fixture", root / path)
    module = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(module)
    return module


def change(path, old, new):
    text = path.read_text(encoding="utf8")
    if text.count(old) != 1:
        raise ValueError(f"Expected a single {old!r} in {path}")
    path.write_text(text.replace(old, new), encoding="utf8", newline="\n")


def pair(game):
    first, second = game / "chars/reference-walker", game / "chars/receiver"
    lua = game / "reference/match.lua"
    if (game / "chars/second").exists():
        (game / "chars/second").rename(second)
        change(lua, "second/reference-walker.def", "receiver/reference-walker.def")
    else:
        shutil.copytree(first, second)
        change(lua, "for player = 1, 2 do",
               'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
        change(lua, "selectChar(player, 0, 1)", "selectChar(player, player - 1, 1)")


def shots(game, separate):
    # projectile-release, root vs root. Both Clsn2 boxes match 4733/4734.
    # For the negative arm, change only the opposing shot's vertical origin.
    fighter = game / "chars/reference-walker"
    change(fighter / "reference-walker.def", "st = walker.cns", "st = walker.cns\nst1 = shots.zss")
    stage = game / "stages/reference-flat.def"
    for player, x in ((1, -52), (2, 52)):
        change(stage, f"p{player}startx = {60 if player == 2 else -60}", f"p{player}startx = {x}")
    with (fighter / "walker.air").open("a", encoding="utf8", newline="\n") as f:
        f.write("""
[Begin Action 4733]
0,0,0,0,1
Clsn2: 1
Clsn2[0] = -3,-4,3,4
0,0,0,0,2
0,0,0,0,5

[Begin Action 4734]
Clsn2Default: 1
Clsn2[0] = -3,-4,3,4
0,0,0,0,30
""")
    script = "[Statedef -4]\n"
    for side, shot, anim, x, y, speed, duration in ((1,72,4733,50,-50,1,5), (2,73,4734,52,-62 if separate else -50,0,6)):
        script += f"""if !IsHelper && TeamSide = {side} {{
    if GameTime = 6 {{
        Projectile {{ projid: {shot}; projanim: {anim}; projcancelanim: -1; projhitanim: -1; projremanim: -1;
            offset: {x},{y}; velocity: {speed},0; projremovetime: {duration}; projpriority: 1; projhits: 1; }}
    }}
    if GameTime >= 6 {{
        PrintToConsole {{ text: "[r18] %d %d %d %d %d %d"; params: GameTime, TeamSide, NumProjID({shot}), ProjCancelTime({shot}), ProjHitTime({shot}), ProjGuardedTime({shot}) }}
    }}
}}
"""
    (fighter / "shots.zss").write_text(script, encoding="utf8", newline="\n")


def prepare(game, mode, root=HERE):
    if mode not in CASES:
        raise ValueError(mode)
    game = Path(game)
    base = mode.removesuffix("-mirror")
    if mode in MOVES:
        path = game.with_suffix(".movement.json")
        load(root, "movement/movement_cases.py").prepare(game, path, mode)
        tape = json.loads(path.read_bytes())
    elif base in OWNERS:
        tape = load(root, "headless/helper_same_tick_state_owner_cases.py").prepare(game, base)
    elif base in ("cancel", "separate"):
        shutil.copytree(root / "fixture", game)
        shots(game, base == "separate")
        tape = dict(seed=783, inputs=[[0, 0] for _ in range(13)])
    else:
        tape = load(root, "hits/cases.py").prepare(game, mode if mode in HITS else base)
    pair(game)
    if mode in EXTRA and mode.endswith("-mirror"):
        stage = game / "stages/reference-flat.def"
        for slot in (1, 2):
            for key in ("startx", "facing"):
                lhs = f"p{slot}{key} = "
                old, = (line for line in stage.read_text().splitlines() if line.startswith(lhs))
                change(stage, old, lhs + str(-int(old[len(lhs):])))
    for file in game.rglob("*"):
        if file.is_file() and file.suffix != ".sff":
            raw = file.read_bytes()
            if b"\r\n" in raw:
                file.write_bytes(raw.replace(b"\r\n", b"\n"))
    inputs = tape.get("inputs", [[0, 0] for _ in range(8)])
    return dict(schema=1, id="r18-" + mode, entry="engine", seed=tape["seed"], arguments=ARGS,
                input=[dict(domain="battle", tick=t, players=buttons) for t, buttons in enumerate(inputs) if any(buttons)],
                limits=dict(battle=len(inputs), ui=0), prevent_frame_skip=True, observe_helpers=True, observe_damage=True)


PHYSICAL = tuple(key + "-reflected" for key in OWNERS)


def prepare_reflected(game, mode, root=HERE):
    """Keep the original stage-only mirror as a negative control. Reflect both absolute Helper facings."""
    if mode not in PHYSICAL:
        raise ValueError(mode)
    scene = prepare(game, mode.removesuffix("-reflected") + "-mirror", root)
    for slot in ("reference-walker", "receiver"):
        path = Path(game) / "chars" / slot / "same-tick-owner.zss"
        text = path.read_text(encoding="utf8")
        if text.count("postype: none; pos: 0,0; facing: 1") != 2:
            raise ValueError("Changed Helper definitions")
        path.write_text(text.replace("postype: none; pos: 0,0; facing: 1",
                                     "postype: none; pos: 0,0; facing: -1"), encoding="utf8", newline="\n")
    scene["id"] = "r18-" + mode
    return scene
