"""Assemble the same playable CNS, AIR, sprites and sounds for the Go and Godot round examples."""
import argparse
import json
from pathlib import Path
import re
import shutil
import struct
import xml.etree.ElementTree as ET
import zipfile

HERE = Path(__file__).resolve().parent
REFERENCE = HERE.parent
ROOT = REFERENCE.parents[1]
SHARED = ROOT / "samples/Shared/HitConfirm"
FIGHTER = "chars/hit-confirm/fighter.def"
STAGE = "stages/hit-confirm.def"
ROBOT = "chars/hit-confirm/robot.def"
ROBOT_STAGE = "stages/robot-duel.def"
CASES = {"fall": 70, "fall-fast": 54, "fall-probe-41": 50, "fall-probe-42": 50, "fall-probe-43": 50,
         "ko-reset": 120, "time": 62, "draw": 34, "two-kos": 112, "robot": 76, "normal-ko": 60, "keyboard": 343}


def add_ground_pose(archive):
    """Append one authored lying pose, rotated from the redistributable hurt sprite's original palette indices."""
    source = archive.read_bytes()
    sprites, count, palettes, _, data, length, shared = struct.unpack_from("<7I", source, 36)
    record = struct.Struct("<HHHHhhHBBIIHH")
    hurt = next(row for row in (record.unpack_from(source, sprites + i * record.size) for i in range(count))
                if row[0:2] == (5000, 0))
    _, _, width, height, _, _, _, encoding, depth, offset, size, palette, flags = hurt
    if encoding != 0 or depth != 8 or flags != 0 or size != width * height:
        raise ValueError("Training Dummy's authored ground pose requires its original raw indexed hurt sprite.")
    original = source[data + offset:data + offset + size]
    pixels = bytes(original[x * width + width - y - 1] for y in range(width) for x in range(height))
    entry = record.pack(5110, 0, height, width, height // 2, width, 0, 0, 8, length, len(pixels), palette, 0)
    end = sprites + count * record.size
    result = bytearray(source[:end] + entry + source[end:data + length] + pixels + source[data + length:])
    struct.pack_into("<II", result, 40, count + 1, palettes + record.size)
    struct.pack_into("<III", result, 52, data + record.size, length + len(pixels), shared + record.size + len(pixels))
    archive.write_bytes(result)


def make_game(game):
    game.mkdir()
    shutil.copytree(REFERENCE / "fixture/reference", game / "reference")
    for resource in ET.parse(SHARED / "HitConfirmContent.props").iter("EmbeddedResource"):
        logical = resource.get("LogicalName") or resource.findtext("LogicalName")
        for include in resource.get("Include").split(";"):
            source = SHARED / include.removeprefix("$(MSBuildThisFileDirectory)")
            name = logical.removeprefix("fixture/").replace("%(Filename)%(Extension)", source.name)
            destination = game / name
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(source, destination)
    char = game / "chars/hit-confirm"
    add_ground_pose(char / "trainingdummy.sff")
    definition = char / "fighter.def"
    definition.write_text(definition.read_text().replace("st3 = jump.cns", "st3 = jump.cns\nst4 = round.cns"))
    shutil.copyfile(HERE / "fighter/round.cns", char / "round.cns")
    guard = char / "guard.cns"
    guard.write_text(guard.read_text().replace("[State 5000, hit shake end]",
        "[State 5000, launched hit]\ntype = ChangeState\ntrigger1 = HitShakeOver && HitFall\nvalue = 5030\n\n"
        "[State 5000, hit shake end]"))
    air = char / "moves.air"
    air.write_text(air.read_text() + "\n" + (HERE / "fighter/round.air").read_text())
    body = char / "body.cns"
    body.write_text(body.read_text().replace("life = 1000", "life = 130\nliedown.time = 12")
                    .replace("[Movement]", "[Movement]\nair.gethit.trip.groundlevel = 0"))
    cmd = char / "fighter.cmd"
    cmd.write_text('[Command]\nname = "sweep"\ncommand = c\ntime = 1\nbuffer.time = 1\n\n' + cmd.read_text()
                   + '\n[State -1, sweep]\ntype = ChangeState\ntrigger1 = Ctrl && Command = "sweep"\nvalue = 230\n')
    fight = game / "reference/fight.def"
    fight.write_text(fight.read_text().replace("match.wins = 1", "match.wins = 2\nslow.time = 0\n"
        "over.hittime = 3\nover.waittime = 10\nover.wintime = 3\nover.forcewintime = 16\nover.time = 15\n"
        "fadeout.time = 30"))
    lua = game / "reference/match.lua"
    lua.write_text(lua.read_text().replace("reference-walker/reference-walker.def", "hit-confirm/fighter.def")
                   .replace("stages/reference-flat.def", STAGE)
                   .replace("setTeamMode(player, 0, 1)", "setTeamMode(player, 0, 1)\n    setMatchWins(player, 2)"))
    return game


def robot_game(game):
    char = game / "chars/hit-confirm"
    shutil.copyfile(HERE / "art/robot.sff", char / "robot.sff")
    shutil.copyfile(ROOT / "samples/SkeletalStage/art/CREDITS.md", char / "RobotExpressive-credits.txt")
    definition = (char / "fighter.def").read_text().replace("Hit Confirm", "Robot Duelist")
    (char / "robot.def").write_text(definition.replace("moves.air", "robot.air").replace("trainingdummy.sff", "robot.sff")
                                    + "\n[Palette Keymap]\na = 1\nb = 2\n")
    art = {0: [(0, 0), (0, 1), (0, 2)], 20: [(20, 0), (20, 1), (20, 2)],
           200: [(0, 0), (200, 1), (200, 2), (0, 0)], 220: [(0, 0), (200, 2), (200, 1), (0, 0)],
           230: [(200, 0), (200, 1), (0, 0)], 5120: [(5120, 0), (11, 0), (0, 0)], 180: [(180, 0), (0, 1)]}
    lines, action, index = [], None, 0
    for line in (char / "moves.air").read_text().splitlines():
        section = re.fullmatch(r"\[Begin Action (\d+)\]", line, flags=re.I)
        if section:
            action, index = int(section[1]), 0
        elif re.match(r"^\d+,\d+,", line) and action in art:
            g, n = art[action][index]
            line = f"{g},{n}," + line.split(",", 2)[2]
            index += 1
        lines.append(line)
    (char / "robot.air").write_text("\n".join(lines) + "\n")
    stage = (game / STAGE).read_text().replace("p1startx = -18", "p1startx = -52").replace("p2startx = 18", "p2startx = 52")
    (game / ROBOT_STAGE).write_text(stage)
    lua = game / "reference/match.lua"
    lua.write_text(lua.read_text().replace("hit-confirm/fighter.def", "hit-confirm/robot.def")
                   .replace(STAGE, ROBOT_STAGE).replace("selectChar(player, 0, 1)", "selectChar(player, 0, player)"))
    return game


def normalize_text_files(game):
    # The reference manifest identifies exact game bytes on Windows and Linux checkouts.
    for path in game.rglob("*"):
        if path.is_file() and (path.suffix in {".air", ".cmd", ".cns", ".def", ".ini", ".lua", ".txt"} or path.name == "LICENSE"):
            raw = path.read_bytes()
            if b"\r\n" in raw:
                path.write_bytes(raw.replace(b"\r\n", b"\n"))


def prepare(game, name):
    make_game(game)
    if name in ("robot", "keyboard"):
        robot_game(game)
    if name == "keyboard":
        normalize_text_files(game)
        return json.loads((HERE / "keyboard.json").read_bytes()), None
    char = game / "chars/hit-confirm"
    if name in ("ko-reset", "two-kos", "normal-ko"):
        body = char / "body.cns"
        body.write_text(body.read_text().replace("life = 130", "life = 40" if name == "normal-ko" else "life = 60"))
    if name == "fall-fast":
        cns = char / "round.cns"
        cns.write_text(cns.read_text().replace("fall = 1", "fall = 1\ndown.recovertime = 4"))
    limit = {"time": 24, "draw": 8}.get(name)
    if limit is not None:
        lua = game / "reference/match.lua"
        lua.write_text(lua.read_text().replace("setRoundTime(99 * 60)", f"setRoundTime({limit})"))
    inputs = [[0, 0] for _ in range(CASES[name])]
    if name != "draw":
        inputs[3][0] = 16 if name in ("time", "normal-ko") else 64
    if name == "robot":
        inputs[3] = [0, 0]
        for i in range(2,15):
            inputs[i] = [8, 4]
        inputs[17][0] = 64
    if name.startswith("fall-probe-"):
        inputs[int(name.rsplit("-", 1)[1])][1] = 32
    if name == "two-kos":
        inputs[61][0] = 64
    normalize_text_files(game)
    return {"schema": 1, "seed": 783, "inputs": inputs}, limit


def archive_game(game, dest):
    with zipfile.ZipFile(dest, "w", compression=zipfile.ZIP_DEFLATED) as archive:
        for path in sorted(game.rglob("*")):
            if path.is_file():
                info = zipfile.ZipInfo(path.relative_to(game).as_posix(), date_time=(1980, 1, 1, 0, 0, 0))
                info.create_system = 3
                info.external_attr = 0o600 << 16
                info.compress_type = zipfile.ZIP_DEFLATED
                archive.writestr(info, path.read_bytes())


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("case", choices=[*CASES, "play"])
    parser.add_argument("game", type=Path)
    parser.add_argument("--input", type=Path)
    parser.add_argument("--zip", type=Path)
    args = parser.parse_args()
    if args.case == "play":
        robot_game(make_game(args.game))
        normalize_text_files(args.game)
    else:
        tape, _ = prepare(args.game, args.case)
        args.input.write_text(json.dumps(tape) + "\n")
    if args.zip:
        archive_game(args.game, args.zip)
