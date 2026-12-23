"""Check an authored Arcade selection surface through the regular desktop game."""

import argparse
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile
import wave
import zlib

from check_arcade_flow import SAMPLE, continue_sounds, prepare
from check_screenpack_text import GLYPHS, bitmap_archive


STYLE = """
[Select Info]
pos = 32,70
cell.size = 22,18
cell.spacing = 7,9
cell.bg.spr = 7000,0
cell.random.spr = 7000,1
p1.cursor.active.spr = 7000,2
p1.cursor.tween.factor = 0,0
portrait.offset = 3,4
portrait.scale = 1,1
p1.face.pos = 196,115
p1.face.offset = 4,3
p1.face.scale = 2,2
p1.face.anim = 17620
p1.face.layerno = 2
p1.face2.spr = 9001,0
p1.face2.pos = 180,106
p1.face2.window = 183,107,215,130
p1.face2.layerno = 2
p1.face2.projection = perspective
p1.face2.yangle = 50
p1.face2.focallength = 180
p1.face2.random.spr = 7000,3
p1.face2.random.offset = -14,-8
p1.face2.random.layerno = 2
p1.face2.random.yangle = 0
p1.face2.random.window = 0,0,0,0
p1.name.font = 0,0,1,230,210,165,255
p1.name.offset = 208,163

[SelectBGdef]
bgclearcolor = 9,27,45
"""

# Separate preload portraits keep the shared, independently authored fight sprite
# with distinct battle palettes. Face colors differ from thumbnail colors.
FIGHTERS = {
    "grove": ("AB", (145, 20, 180), (96, 40, 246)),
    "rider": ("CD", (49, 205, 220), (219, 68, 102)),
    "warden": ("EF", (255, 125, 30), (238, 180, 20)),
    "keeper": ("TO", (46, 181, 59), (12, 165, 111)),
}


def png(width, height, rgba):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    stride = width * 4
    assert len(rgba) == stride * height
    rows = b"".join(b"\0" + rgba[row:row + stride] for row in range(0, len(rgba), stride))
    return (b"\x89PNG\r\n\x1a\n"
            + chunk(b"IHDR", struct.pack(">IIBBBBB", width, height, 8, 6, 0, 0, 0))
            + chunk(b"IDAT", zlib.compress(rows))
            + chunk(b"IEND", b""))


def archive(sprites):
    header = bytearray(512)
    header[:12] = b"ElecbyteSpr\0"
    header[13], header[15] = 1, 2
    table = bytearray()
    pixels = bytearray()
    for group, number, width, height, rgba in sprites:
        block = struct.pack("<I", len(rgba)) + png(width, height, rgba)
        table.extend(struct.pack("<HHHHhhHBBIIHH", group, number, width, height, 0, 0, 0, 12, 32,
                                 len(pixels), len(block), 0, 0))
        pixels.extend(block)
    data_offset = len(header) + len(table)
    struct.pack_into("<7I", header, 36, 512, len(sprites), data_offset, 0, data_offset, len(pixels), 0)
    return header + table + pixels


def solid(group, number, width, height, rgb):
    return group, number, width, height, bytes((*rgb, 255)) * (width * height)


def prepare_selection(game, project_grid=False, session=False):
    prepare(game, loss=False)
    reference = game / "reference"
    motif = reference / "system.def"
    theme = (motif.read_text()
             # The release theme inherits title commands from the engine defaults.
             .replace("menu.done.key = a\n", "", 1)
             .replace("spr =\n", "spr = authored-selection.sff\n", 1)
             .replace("font0 =\n", "font0 = selection-font.def\n", 1)
             .replace("portrait.spr = 0, 0", "portrait.spr = 9000, 0")
             .replace("p1.face.spr = 0, 0", "p1.face.spr = 9000, 1"))
    projection = """
[Select Info]
cell.*-1.xangle = 30
cell.*-1.projection = perspective
cell.*-1.focallength = 48
""" if project_grid else ""
    session_style = "\n[Select Info]\ncell.random.switchtime = 60\n" if session else ""
    motif.write_text(theme + STYLE + projection + session_style, encoding="utf-8")
    cursor_color = bytes((244, 209, 23, 255))
    rim = b"".join(cursor_color if x in (0, 21) or y in (0, 17) else b"\0" * 4
                   for y in range(18) for x in range(22))
    (reference / "authored-selection.sff").write_bytes(archive([
        solid(7000, 0, 22, 18, (20, 80, 105)),
        solid(7000, 1, 7, 6, (230, 70, 90)),
        (7000, 2, 22, 18, rim),
        solid(7000, 3, 11, 7, (214, 80, 46)),
    ]))
    (reference / "selection-font.sff").write_bytes(bitmap_archive())
    (reference / "selection-font.def").write_text(
        "[Def]\ntype = bitmap\nsize = 4,6\nspacing = 2,0\ncolors = 255\nfile = selection-font.sff\n",
        encoding="utf-8")
    (game / "selection-glyphs.json").write_text(json.dumps(GLYPHS) + "\n", encoding="utf-8")

    fighters = game / "chars/hit-confirm"
    for file, (name, portrait, face) in FIGHTERS.items():
        definition = fighters / f"{file}.def"
        old = f'displayname = "{file.title()}"'
        source = definition.read_text()
        if old not in source:
            raise ValueError(f"Unexpected authored definition: {definition}")
        source = source.replace(old, f'displayname = "{name}"')
        portraits = [solid(9000, 0, 5, 7, portrait), solid(9000, 1, 12, 10, face)]
        # The pattern locates perspective sampling inside the quad, independently of its outline.
        rear = (30, 121, 77) if file == "grove" else (66, 110, 220)
        stripe = (245, 159, 50) if file == "grove" else (248, 102, 172)
        pixels = b"".join(bytes((*(stripe if 18 <= x < 36 else rear), 255)) for y in range(28) for x in range(72))
        portraits.append((9001, 0, 72, 28, pixels))
        if file == "rider":
            # Deliberately map B to a slot other than its default index 2.
            source = source.replace("anim = robot.air", "anim = rider.air").replace("b = 2", "b = 1")
            battle_actions = (fighters / "robot.air").read_text(encoding="utf-8")
            (fighters / "rider.air").write_text(battle_actions + "\n[Begin Action 17620]\n"
                                                "9000,2,0,0,9\n9000,3,0,0,11\n", encoding="utf-8")
            portraits.extend([solid(9000, 2, 12, 10, (182, 89, 43)),
                              solid(9000, 3, 12, 10, (48, 166, 203))])
        definition.write_text(source, encoding="utf-8")
        (fighters / f"{file}_preload.sff").write_bytes(archive(portraits))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--headless", action="store_true", help="Check navigation, VS pairing and the match palette.")
    parser.add_argument("--project-grid", action="store_true", help="Check perspective on the second roster row.")
    parser.add_argument("--session", action="store_true", help="Verify random selections across roster cancel and re-entry.")
    parser.add_argument("--select-music", action="store_true", help="Give the session a single authored select BGM candidate.")
    parser.add_argument("--title-music", action="store_true", help="Check the title music draw when leaving a full shuffle.")
    parser.add_argument("--random-cue", choices=("overlap", "restart"), help="Verify playback of repeated random cues.")
    args = parser.parse_args()
    if args.select_music and not args.session:
        parser.error("--select-music requires --session")
    if args.title_music and not args.select_music:
        parser.error("--title-music requires --select-music")
    with tempfile.TemporaryDirectory(prefix="screenpack-selection-graphics-") as temporary:
        game = Path(temporary)
        prepare_selection(game, args.project_grid, session=args.session)
        if args.select_music:
            motif = game / "reference" / "system.def"
            with motif.open("a", encoding="utf-8") as definition:
                definition.write("\n[Music]\nselect.bgm = select.wav\n")
                if args.title_music:
                    definition.write("title.bgm = title.wav\n")
            if args.title_music:
                for name, rate in (("title", 8000), ("select", 12000)):
                    with wave.open(str(motif.parent / f"{name}.wav"), "wb") as stream:
                        stream.setparams((1, 1, rate, 0, "NONE", "not compressed"))
                        stream.writeframes(bytes([128, 144, 128, 112]) * (rate // 4))
        if args.random_cue:
            reference = game / "reference"
            motif = reference / "system.def"
            theme = motif.read_text().replace("snd =\n", "snd = selection.snd\n", 1)
            motif.write_text(theme + f"""
[Select Info]
p1.cursor.move.snd = 85,0
p1.random.move.snd = 85,1
random.move.snd.cancel = {int(args.random_cue == "restart")}
""", encoding="utf-8")
            (reference / "selection.snd").write_bytes(continue_sounds(repetitions=60))
        try:
            display = ["--headless"] if args.headless else []
            subprocess.run([args.godot, *display, "--path", str(SAMPLE), "--fixed-fps", "60",
                            "res://tests/ArcadeSelectionGraphicsCheck.tscn", "--", "--ikemen-root", str(game),
                            "-ikemen-seed", "783", "-width", "320", "-height", "240",
                            *(["--project-grid-check"] if args.project_grid else []),
                            *(["--random-session-check"] if args.session else []),
                            *(["--random-session-music"] if args.select_music else []),
                            *(["--random-session-title-music"] if args.title_music else []),
                            *([f"--random-cue-{args.random_cue}"] if args.random_cue else [])],
                           check=True, timeout=40)
        finally:
            if args.evidence:
                args.evidence.mkdir(parents=True, exist_ok=True)
                for image in game.glob("selection-*.png"):
                    shutil.copy2(image, args.evidence / image.name)


if __name__ == "__main__":
    main()
