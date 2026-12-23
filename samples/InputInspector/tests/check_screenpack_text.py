"""Check an authored bitmap-font Screenpack through the desktop game's title and settings."""

import argparse
import configparser
import io
import json
import math
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile
import wave

from check_screenpack_backdrop import truecolor_archive

from check_screenpack_menu import SAMPLE

sys.path.insert(0, str(SAMPLE))
from prepare_duel import SAMPLE_KEYS


GLYPHS = {
    "A": ["..##..", ".#..#.", "#....#", "######", "#....#", "#....#"],
    "B": ["####..", "#...#.", "####..", "#...#.", "#...#.", "####.."],
    "C": [".####.", "#.....", "#.....", "#.....", "#.....", ".####."],
    "D": ["####..", "#...#.", "#....#", "#....#", "#...#.", "####.."],
    "E": ["######", "#.....", "#####.", "#.....", "#.....", "######"],
    "F": ["######", "#.....", "#####.", "#.....", "#.....", "#....."],
    "O": [".####.", "#....#", "#....#", "#....#", "#....#", ".####."],
    "T": ["######", "..##..", "..##..", "..##..", "..##..", "..##.."],
    "Z": ["######", "....#.", "...#..", "..#...", ".#....", "######"],
}

THEME = """
[Title Info]
title.text = T
title.font = 0,0,0,255,255,255,255
title.offset = 36,36
footer.overlay.col = 60,100,140
footer.overlay.alpha = 128,64
footer.overlay.window = 0,231,320,240
footer.title.text = A
footer.title.font = 0,0,1,191,191,191,255
footer.title.offset = 8,239
footer.info.text = E
footer.info.font = 0,0,0,255,255,255,255
footer.info.layerno = 1
footer.info.window = 159,235,163,240
footer.version.text = F
footer.version.font = 0,0,-1,255,255,255,255
footer.version.offset = 311,239
footer.version.layerno = -1
cursor.move.snd = 1,0
cursor.done.snd = 1,1
cursor.done.options.snd = 1,2
menu.done.key = a
menu.pos = 77,80
menu.item.offset = 3,0
menu.item.active.offset = 3,0
menu.item.spacing = 9,20
menu.item.font = 0,0,1,30,210,190,255
menu.item.active.font = 0,0,1,210,50,90,255
menu.boxcursor.visible = 0
menu.window.visibleitems = 3
menu.window.margins.y = 7,0
menu.tween.factor = 0.25
menu.itemname.versus = A
menu.itemname.spacer1 = Z
menu.itemname.rules = B
menu.itemname.rules.options = D
menu.itemname.rules.back = Z
menu.itemname.extras = C
menu.itemname.extras.record = E
menu.itemname.extras.back = D
menu.itemname.exit = D

[Select Info]
cell.spacing = 2

[Option Info]
fadein.time = 0
fadeout.time = 0
title.text = O
title.font = 0,0,1,255,255,255,255
title.offset = 35,50
cancel.snd = 2,1
menu.pos = 154,90
menu.item.offset = 2,0
menu.item.active.offset = 2,0
menu.item.spacing = 5,22
menu.item.font = 0,0,1,230,140,40,255
menu.item.active.font = 0,0,1,155,70,230,255
menu.boxcursor.visible = 0
menu.boxbg.visible = 0
menu.window.visibleitems = 2
menu.window.margins.y = 7,3
menu.tween.factor = 0
menu.itemname.return = E
menu.itemname.savereturn = F

[TitleBGdef]
spr = footer-layers.sff
bgclearcolor = 10,20,30

[TitleBG Footer Background]
type = normal
spriteno = 7,0
start = 150,231

[TitleBG Footer Foreground]
type = normal
spriteno = 7,1
start = -3,230
layerno = 1

[OptionBGdef]
bgclearcolor = 30,20,10

[Demo Mode]
enabled = 0
"""


def bitmap_archive(glyphs=GLYPHS):
    sprite_table = bytearray()
    palette = bytes((0, 0, 0, 0, 255, 255, 255, 255)) + bytes(254 * 4)
    local_data = bytearray(palette)
    for ch, mask in glyphs.items():
        width, height = len(mask[0]), len(mask)
        pixels = bytes(dot == "#" for line in mask for dot in line)
        sprite_table.extend(struct.pack("<HHHHhhHBBIIHH", 0, ord(ch), width, height,
                                       0, 0, 0, 0, 8, len(local_data), len(pixels), 0, 0))
        local_data.extend(pixels)
    palette_offset = 512 + len(sprite_table)
    palette_table = struct.pack("<HHHHII", 0, 0, 256, 0, 0, len(palette))
    local_offset = palette_offset + len(palette_table)
    header = bytearray(512)
    header[:12] = b"ElecbyteSpr\0"
    header[13], header[15] = 1, 2
    struct.pack_into("<7I", header, 36, 512, len(glyphs), palette_offset, 1, local_offset, len(local_data), 0)
    return header + sprite_table + palette_table + local_data


def menu_sounds():
    samples = [(1, 0, 22050, 440), (1, 1, 24000, 550), (1, 2, 32000, 660), (2, 1, 44100, 330)]
    sounds = bytearray(b"ElecbyteSnd\0" + struct.pack("<III", 0, len(samples), 24))
    for index, (group, number, rate, hz) in enumerate(samples):
        output = io.BytesIO()
        with wave.open(output, "wb") as stream:
            stream.setparams((1, 2, rate, 0, "NONE", "not compressed"))
            stream.writeframes(b"".join(struct.pack("<h", int(6000 * math.sin(2 * math.pi * hz * frame / rate)))
                                        for frame in range(rate)))
        payload = output.getvalue()
        next_offset = len(sounds) + 16 + len(payload) if index + 1 < len(samples) else 0
        sounds.extend(struct.pack("<IIII", next_offset, len(payload), group, number) + payload)
    return sounds


def prepare_text(game):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    reference = game / "reference"
    (reference / "painted-font.sff").write_bytes(bitmap_archive())
    (reference / "footer-layers.sff").write_bytes(truecolor_archive([(190, 120, 60, 255), (90, 130, 170, 255)]))
    (reference / "menu-cues.snd").write_bytes(menu_sounds())
    (reference / "painted-font.def").write_text(
        "[Def]\ntype = bitmap\nsize = 4,6\nspacing = 2,0\noffset = 0,0\ncolors = 255\nfile = painted-font.sff\n",
        encoding="utf-8")
    motif = reference / "system.def"
    definition = motif.read_text().replace("font0 =\n", "font0 = painted-font.def\n", 1)
    motif.write_text(definition.replace("snd =\n", "snd = menu-cues.snd\n", 1) + THEME, encoding="utf-8")
    (game / "glyph-masks.json").write_text(json.dumps(GLYPHS, indent=2) + "\n", encoding="utf-8")


def prepare_infobox(game):
    config = game / "save/config.ini"
    config.write_text(config.read_text().replace("[Config]", "[Config]\nLanguage = fr\nFirstRun = 1", 1)
                      .replace("b = g", "b = F6", 1))
    defaults = game / "resources/defaultConfig.ini"
    defaults.parent.mkdir()
    embedded = SAMPLE.parents[1] / "src/Ikemen.Core/Desktop/Resources/DefaultConfig.ini"
    defaults.write_text(embedded.read_text(encoding="utf-8") + SAMPLE_KEYS, encoding="utf-8")
    motif = game / "reference/system.def"
    motif.write_text(motif.read_text() + """
[InfoBox]
title.text = T
title.font = 0,0,1
title.offset = 25,124
text.font = 0,0,1
text.offset = 25,140
overlay.alpha = 0,128

[InfoBox Text]
E

[fr.InfoBox]
keycode = F2

[fr.InfoBox Text]
B

C

[Warning Info]
done.snd = 1,1
cancel.snd = 2,1
""", encoding="utf-8")

def prepare_fades(game):
    prepare_text(game)
    motif = game / "reference/system.def"
    theme = motif.read_text().replace("fadein.time = 0", "fadein.time = 8", 1)
    theme = theme.replace("fadeout.time = 0", "fadeout.time = 8", 1)
    theme = theme.replace("menu.itemname.versus = A", """
fadein.col = 70,40,10
fadeout.col = 100,160,220
menu.itemname.camp = A
menu.itemname.camp.arcade = B
menu.itemname.camp.back = D
""".strip())
    # This fixture measures Title Info; the Arcade roster exit has its own timed test.
    motif.write_text(theme + "\n[Select Info]\nfadeout.time = 0\n", encoding="utf-8")


def prepare_air_fades(game):
    prepare_text(game)
    reference = game / "reference"
    (reference / "transitions.sff").write_bytes(truecolor_archive(
        [(220, 18, 24, 255), (25, 42, 215, 255), (14, 203, 37, 255)]))
    motif = reference / "system.def"
    theme = motif.read_text().replace("spr =\n", "spr = transitions.sff\n", 1)
    theme = theme.replace("[Title Info]\nfadein.time = 0\nfadeout.time = 0", "[Title Info]", 1)
    theme = theme.replace("[Title Info]\ntitle.text", """[Title Info]
fadein.anim = 700
fadein.time = 40
fadein.col = 71,40,14
fadein.localcoord = 640,480
fadeout.anim = 701
fadeout.time = 40
fadeout.col = 100,160,220
title.text""", 1)
    theme = theme.replace("[Option Info]\nfadein.time = 0\nfadeout.time = 0", """[Option Info]
fadein.anim = 702
fadein.time = 0
fadeout.anim = 703
fadeout.time = 40
fadeout.col = 100,160,220""", 1)
    motif.write_text(theme + """
[Begin Action 700]
7,0, 0,0, 3
7,1, 0,0, 4
7,2, 0,0, -1

[Begin Action 701]
7,1, 0,0, 3
7,0, 0,0, 3
7,2, 0,0, -1

[Begin Action 702]
7,1, 0,0, 3
7,0, 0,0, 4
7,2, 0,0, -1

[Begin Action 703]
7,0, 0,0, 3
7,1, 0,0, 3
7,2, 0,0, -1
""", encoding="utf-8")


def prepare_boxes(game):
    prepare_text(game)
    motif = game / "reference/system.def"
    title, options = motif.read_text().split("[Option Info]", 1)
    options = options.replace("menu.boxcursor.visible = 0", """menu.boxcursor.visible = 1
menu.boxcursor.coords = -8,-10,40,4
menu.boxcursor.col = 150,220,240
menu.boxcursor.pulse = 96,1,1
menu.boxcursor.tween.factor = 0.5
menu.boxcursor.tween.wrap.snap = 1
menu.itemname.menugame =
menu.itemname.menuvideo =
menu.itemname.menuaudio =
menu.itemname.menuinput =
menu.itemname.menuengine =
menu.itemname.menunetplay =
menu.itemname.default =
menu.itemname.spacer1 =
menu.itemname.spacer2 =""", 1)
    options = options.replace("menu.boxbg.visible = 0", """menu.boxbg.visible = 1
menu.boxbg.col = 0,0,0
menu.boxbg.alpha = 0,128""", 1)
    motif.write_text(title + "[Option Info]" + options, encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--infobox", action="store_true", help="Exercise the authored title InfoBox on two boots.")
    parser.add_argument("--fades", action="store_true", help="Check title fade samples and input boundaries.")
    parser.add_argument("--option-fades", action="store_true", help="Check Options fade colors, input gating and return.")
    parser.add_argument("--air-fades", action="store_true", help="Check AIR transitions through Title and Options.")
    parser.add_argument("--boxes", action="store_true", help="Check the menu panel and animated focus box.")
    parser.add_argument("--screenshots", action="store_true", help="Exercise the original F12 key and client image.")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="screenpack-font-render-") as temporary:
        game = Path(temporary)
        if args.boxes:
            prepare_boxes(game)
        elif args.fades:
            prepare_fades(game)
        elif args.air_fades:
            prepare_air_fades(game)
        else:
            prepare_text(game)
        if args.option_fades:
            motif = game / "reference/system.def"
            motif.write_text(motif.read_text().replace(
                "[Option Info]\nfadein.time = 0\nfadeout.time = 0",
                "[Option Info]\nfadein.time = 4\nfadeout.time = 4\nfadein.col = 70,40,10\nfadeout.col = 110,160,210"))
        if args.infobox:
            prepare_infobox(game)
        if args.screenshots:
            config = game / "save/config.ini"
            config.write_text(config.read_text().replace("[Config]", (
                "[Config]\nWindowTitle = Captured <Title>\nScreenshotFolder = screens\\inner"), 1))
            directory = game / "screens/inner"
            directory.mkdir(parents=True)
            (directory / "Captured__Title_000.png").write_text("existing screenshot")
        command = [args.godot, "--path", str(SAMPLE), "--fixed-fps", "60", "--audio-driver", "Dummy",
                   "res://tests/ScreenpackTextCheck.tscn", "--", "--ikemen-root", str(game), "-width", "320", "-height", "240"]
        try:
            # The fixture checks cue playback state, independently of the host's sound device.
            if args.screenshots:
                subprocess.run([*command, "-ikemen-screenshot-check"], check=True, timeout=40)
            elif args.boxes:
                subprocess.run([*command, "-ikemen-menu-box-check"], check=True, timeout=40)
            elif args.fades:
                subprocess.run([*command, "-ikemen-title-fade"], check=True, timeout=40)
                subprocess.run([*command, "-ikemen-title-fade-skip"], check=True, timeout=40)
            elif args.option_fades:
                subprocess.run([*command, "-ikemen-option-fade"], check=True, timeout=40)
            elif args.air_fades:
                subprocess.run([*command, "-ikemen-air-fades"], check=True, timeout=40)
            elif args.infobox:
                subprocess.run([*command, "-ikemen-info-box-check"], check=True, timeout=40)
                config = game / "save/config.ini"
                saved = configparser.ConfigParser(interpolation=None)
                saved.optionxform = str
                saved.read(config, encoding="utf-8-sig")
                assert saved["Keys_P1"]["b"] == "g"
                assert all(saved[f"Joystick_P{player}"]["RumbleOn"] == "0" for player in range(1, 5))
                saved["Joystick_P1"]["RumbleOn"] = "1"
                with config.open("w", encoding="utf-8") as output:
                    saved.write(output)
                subprocess.run([*command, "-ikemen-info-box-restart"], check=True, timeout=40)
                saved.clear()
                saved.read(config, encoding="utf-8-sig")
                assert saved["Joystick_P1"]["RumbleOn"] == "1"
            else:
                subprocess.run(command, check=True, timeout=40)
        finally:
            if args.evidence:
                args.evidence.mkdir(parents=True, exist_ok=True)
                for image in game.glob("text-*.png"):
                    shutil.copy2(image, args.evidence / image.name)


if __name__ == "__main__":
    main()
