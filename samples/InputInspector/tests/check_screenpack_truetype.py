"""Render an original geometric TrueType font with kern and liga features through the title."""

import argparse
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from check_screenpack_menu import SAMPLE

THEME = """
[Title Info]
title.text = AVV AV
title.font = 0,0,0,255,255,255,255
title.offset = 160,48
footer.overlay.alpha = 0,255
footer.title.font = -1
footer.info.font = -1
footer.version.font = -1
menu.pos = 160,120
menu.boxcursor.visible = 0
menu.boxbg.visible = 0
menu.itemname.exit = AVV AV

[TitleBGdef]
bgclearcolor = 10,20,30

[Demo Mode]
enabled = 0
"""


def prepare_true_type(game):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    reference = game / "reference"
    theme = reference / "system.def"
    theme.write_text(theme.read_text().replace("font0 =\n", "font0 = advance-rectangles.def\n", 1) + THEME,
        encoding="utf-8")
    shutil.copyfile(Path(__file__).with_name("fixtures") / "advance-rectangles.ttf", reference / "advance-rectangles.ttf")
    (reference / "advance-rectangles.def").write_text(
        "[Def]\ntype = truetype\nsize = 0,20\nfile = advance-rectangles.ttf\n", encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="screenpack-truetype-") as directory:
        game = Path(directory)
        prepare_true_type(game)
        try:
            subprocess.run([args.godot, "--rendering-method", "gl_compatibility", "--audio-driver", "Dummy",
                "--path", str(SAMPLE), "--fixed-fps", "60", "res://tests/ScreenpackTextCheck.tscn", "--",
                "--ikemen-root", str(game), "--check-truetype-advances"], check=True, timeout=40)
        finally:
            if args.evidence and (game / "text-truetype.png").is_file():
                shutil.copyfile(game / "text-truetype.png", args.evidence)


if __name__ == "__main__":
    main()
