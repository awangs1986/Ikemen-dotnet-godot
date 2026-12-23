"""Render an authored Screenpack through the regular desktop entry in a graphical Godot session."""

import argparse
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile
import zlib

from check_screenpack_menu import SAMPLE, prepare


def truecolor_archive(colors):
    def chunk(kind, data):
        return struct.pack(">I", len(data)) + kind + data + struct.pack(">I", zlib.crc32(kind + data))

    size = 16
    header = bytearray(512)
    header[:12] = b"ElecbyteSpr\0"
    header[13], header[15] = 1, 2
    table = bytearray()
    pixels = bytearray()
    for number, color in enumerate(colors):
        row = bytes(color) * size if isinstance(color, tuple) else color
        png = (b"\x89PNG\r\n\x1a\n"
               + chunk(b"IHDR", struct.pack(">IIBBBBB", size, size, 8, 6, 0, 0, 0))
               + chunk(b"IDAT", zlib.compress((b"\x00" + row) * size))
               + chunk(b"IEND", b""))
        block = struct.pack("<I", size * size * 4) + png
        table.extend(struct.pack("<HHHHhhHBBIIHH", 7, number, size, size, 0, 0, 0, 12, 32,
                                 len(pixels), len(block), 0, 0))
        pixels.extend(block)
    struct.pack_into("<7I", header, 36, 512, len(colors), 512 + len(table), 0, 512 + len(table), len(pixels), 0)
    return header + table + pixels


def prepare_backdrops(game):
    prepare(game)
    reference = game / "reference"
    (reference / "title-check.sff").write_bytes(truecolor_archive([
        (10, 30, 80, 255), (18, 142, 50, 255), (164, 30, 36, 255), (249, 240, 22, 255),
        (100, 200, 40, 128), bytes(channel for x in range(16) for channel in (x * 8, 142, 50, 255)),
        (211, 77, 194, 255),
    ]))
    (reference / "option-check.sff").write_bytes(truecolor_archive([(18, 178, 180, 255)]))
    (reference / "bad-check.sff").write_bytes(b"invalid sprite archive\n")
    motif = reference / "system.def"
    theme = motif.read_text().replace("spr =\n", "spr = title-check.sff\n", 1)
    # This fixture reads background pixels immediately after input. Menu fades have a separate check.
    theme = theme.replace("[Option Info]\n", "[Option Info]\nfadein.time = 0\nfadeout.time = 0\n")
    theme = theme.replace("menu.itemname.return = Keep for This Session", """menu.itemname.menuvideo = Video Settings
menu.itemname.menuvideo.windowscalemode = Window Scale Mode
menu.valuename.bilinear = Smooth
menu.valuename.nearest = Sharp
menu.itemname.return = Keep for This Session""")
    motif.write_text(theme + """
[TitleBGdef]
spr = bad-check.sff
bgclearcolor = 24,48,96

[TitleBG Blend]
type = normal
spriteno = 7,0
start = -144,16
trans = add1
window = 22,22,29,29

[TitleBG Back]
type = normal
spriteno = 7,1
start = 144,16

[TitleBG Front]
type = normal
spriteno = 7,2
start = 144,16
layerno = 1

[TitleBG Marker]
type = normal
spriteno = 7,3
start = -166,44
velocity = 2,0

[TitleBG Sine Marker]
type = normal
spriteno = 7,6
start = 90,65
layerno = 1
sin.x = 6,4,-90
sin.y = 5,4,90

[TitleBG Unmasked]
type = normal
spriteno = 7,4
start = -160,76

[TitleBG Tile]
type = normal
spriteno = 7,1
start = 128,90
tile = 2,0
tilespacing = -16,0

[TitleBG Clip]
type = normal
spriteno = 7,2
start = 144,118
window = 311,124,309,121

[TitleBG MirroredClip]
type = normal
spriteno = 7,5
start = -146,101
scalestart = -1,1
window = 5,111,-8,105

[TitleBG Animated]
type = anim
actionno = 510
start = 137,147
layerno = 1
window = 305,147,319,164

[Begin Action 510]
7,1,0,0,3
7,2,2,0,2,,,2,1
-1,0,0,0,1

[OptionBGdef]
spr = option-check.sff
bgclearcolor = 40,32,72

[OptionBG Option]
type = normal
spriteno = 7,0
start = 144,16

[OptionBG Animated]
type = normal
actionno = 511
start = 144,90
window = 309,94,313,97

[Begin Action 511]
7,0,0,0,-1,,AS128D128
""", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="screenpack-backdrop-") as temporary:
        game = Path(temporary)
        prepare_backdrops(game)
        subprocess.run([args.godot, "--path", str(SAMPLE), "--fixed-fps", "60",
                        "res://tests/ScreenpackBackdropCheck.tscn", "--", "--ikemen-root", str(game),
                        "-width", "320", "-height", "240"], check=True, timeout=40)
        if args.evidence:
            args.evidence.mkdir(parents=True, exist_ok=True)
            for name in ("title-check.png", "options-check.png"):
                shutil.copy(game / name, args.evidence / name)


if __name__ == "__main__":
    main()
