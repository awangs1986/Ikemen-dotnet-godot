"""Reconstruct the GT11/GT13 projectile experiments using the public Reference Walker.

Run with a new output directory and --side go or --side candidate. By default
all six arms are written to <output>/<arm>/{scenario.json,game/}. Use --case
to select one arm. These fixtures recreate the phase-window experiment cases
with the Reference Walker. No engine is launched.
"""
import argparse
import json
from pathlib import Path

REFERENCE = Path(__file__).resolve().parents[1]
CASES = ("hit", "miss", "guard", "protected", "normal", "pause")
SIDES = ("go", "candidate")
WALKER = "chars/reference-walker/"
RECEIVER = "chars/receiver/"
FILES = (
    "reference/config.ini", "reference/fight.def", "reference/match.lua",
    "reference/system.def", "stages/reference-flat.def",
    *(WALKER + name for name in ("common.cns", "reference-walker.def", "walker.air",
                                 "walker.cmd", "walker.cns", "walker.sff")),
)
GO_HOOK = b"hook = { run = function(...) end }\n"
CANDIDATE_ARGS = ["-p2", "receiver/reference-walker.def", "-s", "stages/reference-flat.def",
                  "-fight", "reference/fight.def", "-rounds", "1"]


def _read(relative):
    path = REFERENCE / relative
    if path.resolve(strict=True) != path or not path.is_file():
        raise ValueError(f"Redirected fixture input {relative}")
    raw = path.read_bytes()
    return raw if path.suffix == ".sff" else raw.replace(b"\r\n", b"\n")


def _replace(files, key, old, new):
    if files[key].count(old) != 1:
        raise ValueError(f"Expected one {old!r} in {key}")
    files[key] = files[key].replace(old, new)


def _shots(mode):
    script = "[Statedef -4]\n"
    if mode == "pause":
        script += "if !IsHelper && TeamSide = 1 && GameTime = 8 { Pause { time: 2; movetime: 0 } }\n"
    air = ""
    # Both projectiles spawn at GT6. Only 91 has an initial inactive element.
    for team, shot, offset, damage, delay in ((1, 90, 104, 150, 0),
                                             (2, 91, 58 if mode == "miss" else 104, 25, 5)):
        air += f"\n[Begin Action {900+shot}]\n"
        if delay:
            air += f"0,0,0,0,{delay}\n"
        air += "Clsn1: 1\nClsn1[0] = -5,-5,5,5\n0,0,0,0,-1\n"
        script += f"""if !IsHelper && TeamSide = {team} && GameTime = 6 {{
    Projectile {{ projid: {shot}; projanim: {900+shot}; offset: {offset},-9; velocity: 0,0;
        projhits: 1; projremovetime: 24; pausetime: 0,0; guard.pausetime: 0,0;
        attr: S, NP; damage: {damage},7; hitflag: MAF; guardflag: MA;
        ground.type: High; ground.hittime: 8; ground.velocity: 0,0; guard.velocity: 0;
        sparkno: -1; guard.sparkno: -1; hitsound: -1; guardsound: -1; }}
}}
"""
    script += """if !IsHelper && GameTime >= 6 && GameTime <= 13 {
    PrintToConsole { text: "[gt11] %d %d %d %d %d"; params: GameTime, TeamSide, NumProjID(90), NumProjID(91), Life }
}
"""
    return air.encode(), script.encode()


def _content(mode):
    files = {key: _read("fixture/" + key) for key in FILES}
    _replace(files, WALKER + "walker.cns", b"life = 1000", b"life = 130")
    files[WALKER + "walker.cns"] += b"\n" + _read("guard/fighter/guard.cns")
    files[WALKER + "walker.cmd"] = _read("guard/fighter/guard.cmd") + b"\n" + files[WALKER + "walker.cmd"]
    _replace(files, WALKER + "reference-walker.def", b"st = walker.cns",
             b"st = walker.cns\nst1 = reconstructed.zss")
    for action, duration in ((120, 1), (130, -1), (140, 2), (150, -1),
                             (5000, -1), (5001, -1), (5050, -1), (210, -1)):
        files[WALKER + "walker.air"] += (
            f"\n[Begin Action {action}]\nClsn2Default: 1\nClsn2[0] = -10,-22,10,0\n0,0,0,0,{duration}\n"
        ).encode()
    files[WALKER + "walker.cns"] += b"\n[Statedef 5050]\ntype = A\nmovetype = H\nphysics = N\nanim = 5050\nctrl = 0\n"
    air, script = _shots(mode)
    files[WALKER + "walker.air"] += air
    files[WALKER + "reconstructed.zss"] = script
    for key, raw in list(files.items()):
        if key.startswith(WALKER):
            files[RECEIVER + key.removeprefix(WALKER)] = raw
    _replace(files, "stages/reference-flat.def", b"p1startx = -60", b"p1startx = -52")
    _replace(files, "stages/reference-flat.def", b"p2startx = 60", b"p2startx = 52")
    over = 3 if mode in ("protected", "pause") else 10
    speed = "1" if mode == "normal" else "0.25"
    _replace(files, "reference/fight.def", b"[Round]",
             f"[Round]\nover.hittime = {over}\nslow.time = 60\nslow.fadetime = 0\nslow.speed = {speed}".encode())
    _replace(files, "reference/match.lua", b"for player = 1, 2 do",
             b'assert(addChar("receiver/reference-walker.def"))\nfor player = 1, 2 do')
    _replace(files, "reference/match.lua", b"selectChar(player, 0, 1)", b"selectChar(player, player - 1, 1)")
    return files


def prepare(folder: Path, mode: str, side: str):
    """Write one scene and its two-player content to a fresh directory."""
    if mode not in CASES or side not in SIDES:
        raise ValueError("Unknown projectile fixture or host")
    files = _content(mode)
    arguments = ["-nojoy", "-nosound", "-config", "reference/config.ini"]
    if side == "go":
        files["reference/match.lua"] = GO_HOOK + files["reference/match.lua"]
    else:
        # Native startup recognizes reference/match.lua by path. Override only P2
        # to retain DefaultMatch startup and its four unpublished opening ticks.
        arguments += CANDIDATE_ARGS
        for key in tuple(files):
            if key.startswith(WALKER):
                name = "robot.def" if key.endswith("reference-walker.def") else key.removeprefix(WALKER)
                files["chars/hit-confirm/" + name] = files.pop(key)
    scene = dict(schema=1, id="reconstructed-gt11-" + mode, entry="engine", seed=783,
                 arguments=arguments,
                 input=[dict(domain="battle", tick=t, players=[4, 0]) for t in (6, 7)] if mode == "guard" else [],
                 limits=dict(battle=13, ui=0), prevent_frame_skip=True, observe_helpers=True)
    folder.mkdir(parents=True, exist_ok=False)
    for key, raw in files.items():
        target = folder / "game" / key
        target.parent.mkdir(parents=True, exist_ok=True)
        with target.open("xb") as stream:
            stream.write(raw)
    with (folder / "scenario.json").open("xb") as stream:
        stream.write((json.dumps(scene, indent=2) + "\n").encode())
    return scene


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("output", type=Path)
    parser.add_argument("--side", required=True, choices=SIDES)
    parser.add_argument("--case", choices=CASES)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=False)
    modes = (args.case,) if args.case else CASES
    for mode in modes:
        prepare(args.output / mode, mode, args.side)


if __name__ == "__main__":
    main()
