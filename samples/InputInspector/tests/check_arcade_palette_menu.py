"""Check an authored Arcade palette menu with a new external ACT and real fight sprites."""

import argparse
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile

from check_arcade_flow import SAMPLE
from check_selection_graphics import archive, prepare_selection, solid


STYLE = """
[Select Info]
paletteselect = 3
p1.face.applypal = 1
p1.cursor.preview.spr = 7100,1
p1.palmenu.pos = 140,176
p1.palmenu.bg.spr = 7100,0
p1.palmenu.bg.offset = 3,4
p1.palmenu.number.font = 1,0,1,246,200,87,255
p1.palmenu.number.offset = 12,13
p1.palmenu.text.font = 1,0,1,116,223,192,255
p1.palmenu.text.offset = 26,13
p1.palmenu.text.text = P
p1.palmenu.preview.anim = 17621
p1.palmenu.preview.offset = 4,3
p1.palmenu.preview.scale = 2,2
p1.palmenu.done.key = a
p1.palmenu.next.key = U, R
p1.palmenu.previous.key = D, L
p1.palmenu.cancel.key = m
"""

GLYPHS = {
    "1": ("..##..", ".###..", "...#..", "...#..", "...#..", ".####."),
    "2": (".####.", "#....#", "....#.", "..##..", ".#....", "######"),
    "3": ("#####.", ".....#", "..###.", ".....#", ".....#", "#####."),
    "P": ("#####.", "#....#", "#....#", "#####.", "#.....", "#....."),
}

FALLBACK_COLOR = (219, 68, 102)
SECOND_COLOR = (62, 155, 209)
ACT_MARK = (183, 64, 171)
ACT_FILL = (39, 152, 113)


def rgba_palette(mark):
    return bytes((0, 0, 0, 0, *mark, 255)) + bytes(254 * 4)


def indexed_archive(sprites, palettes):
    header = bytearray(512)
    header[:12] = b"ElecbyteSpr\0"
    header[13], header[15] = 1, 2
    sprites_table = bytearray()
    palettes_table = bytearray()
    local = bytearray()
    for group, number, rgba in palettes:
        palettes_table.extend(struct.pack("<HHHHII", group, number, 256, 0, len(local), len(rgba)))
        local.extend(rgba)
    for group, number, width, height, indices in sprites:
        assert len(indices) == width * height
        sprites_table.extend(struct.pack("<HHHHhhHBBIIHH", group, number, width, height, 0, 0, 0, 0, 8,
                                         len(local), len(indices), 0, 0))
        local.extend(indices)
    palette_offset = 512 + len(sprites_table)
    local_offset = palette_offset + len(palettes_table)
    struct.pack_into("<7I", header, 36, 512, len(sprites), palette_offset, len(palettes), local_offset, len(local), 0)
    return header + sprites_table + palettes_table + local


def cursor(number, rgb):
    width, height = 22, 18
    edge = bytes((*rgb, 255))
    pixels = b"".join(edge if x in (0, width - 1) or y in (0, height - 1) else bytes(4)
                      for y in range(height) for x in range(width))
    return number, width, height, pixels


def act(mark):
    # ACT stores its indexed RGB triplets in descending order.
    return bytes(ACT_FILL) * 254 + bytes(mark) + bytes(3)


def prepare_palette_menu(game, negative=None):
    prepare_selection(game)
    reference = game / "reference"
    motif = reference / "system.def"
    theme = (motif.read_text(encoding="utf-8")
             .replace("spr = authored-selection.sff", "spr = authored-palette-menu.sff")
             .replace("font1 =\n", "font1 = palette-menu-font.def\n", 1)
             .replace("p1.face.anim = 17620", "p1.face.anim = -1"))
    style = STYLE.replace("paletteselect = 3", "paletteselect = 0") if negative == "disabled-menu" else STYLE
    motif.write_text(theme + style, encoding="utf-8")
    (reference / "authored-palette-menu.sff").write_bytes(archive([
        solid(7000, 0, 22, 18, (20, 80, 105)),
        solid(7000, 1, 7, 6, (230, 70, 90)),
        (7000, *cursor(2, (244, 209, 23))),
        solid(7100, 0, 76, 24, (45, 74, 112)),
        (7100, *cursor(1, (241, 131, 79))),
    ]))
    glyphs = [(0, ord(ch), len(mask[0]), len(mask), bytes(dot == "#" for row in mask for dot in row))
              for ch, mask in GLYPHS.items()]
    (reference / "palette-menu-font.sff").write_bytes(indexed_archive(glyphs, [(0, 0, rgba_palette((255, 255, 255)))]))
    (reference / "palette-menu-font.def").write_text(
        "[Def]\ntype = bitmap\nsize = 4,6\nspacing = 2,0\ncolors = 255\nfile = palette-menu-font.sff\n",
        encoding="utf-8")

    fighters = game / "chars/hit-confirm"
    rider = fighters / "rider.def"
    definition = rider.read_text(encoding="utf-8").replace("b = 1", "b = 3")
    rider.write_text(definition.replace("[Palette Keymap]", "pal3 = colors/river.act\n\n[Palette Keymap]"), encoding="utf-8")
    air = fighters / "rider.air"
    with air.open("a", encoding="utf-8") as file:
        file.write("\n[Begin Action 17621]\n9000,4,0,0,-1\n")
    (fighters / "rider_preload.sff").write_bytes(indexed_archive([
        (9000, 0, 5, 7, bytes([1]) * 35),
        (9000, 1, 12, 10, bytes([1]) * 120),
        (9000, 4, 6, 5, bytes([1]) * 30),
    ], [(1, 1, rgba_palette(FALLBACK_COLOR)), (1, 2, rgba_palette(SECOND_COLOR))]))
    colors = fighters / "colors"
    colors.mkdir()
    mark = (208, 96, 76) if negative == "altered-act" else ACT_MARK
    (colors / "river.act").write_bytes(act(mark))


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--headless", action="store_true")
    parser.add_argument("--negative", choices=("disabled-menu", "altered-act"))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="arcade-palette-menu-") as temporary:
        game = Path(temporary)
        prepare_palette_menu(game, args.negative)
        display = ["--headless"] if args.headless else []
        try:
            result = subprocess.run([args.godot, *display, "--path", str(SAMPLE), "--fixed-fps", "60",
                                     "res://tests/ArcadePaletteMenuCheck.tscn", "--", "--ikemen-root", str(game),
                                     "-ikemen-seed", "783", "-width", "320", "-height", "240"],
                                    capture_output=True, text=True, timeout=40)
            print(result.stdout, end="")
            print(result.stderr, end="")
            if args.negative:
                messages = {
                    "disabled-menu": "expected Rider roster after palette opening",
                    "altered-act": "ACT fight colors" if args.headless else "initial ACT preview",
                }
                if result.returncode != 1 or messages[args.negative] not in result.stderr:
                    raise SystemExit(f"Negative case {args.negative} did not fail at its expected checkpoint.")
                print(f"PASS rejected {args.negative} at {messages[args.negative]}")
            else:
                result.check_returncode()
        finally:
            if args.evidence:
                args.evidence.mkdir(parents=True, exist_ok=True)
                for image in sorted(game.glob("palette-*.png")):
                    shutil.copy2(image, args.evidence / image.name)


if __name__ == "__main__":
    main()
