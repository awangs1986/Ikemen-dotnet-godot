"""Verify authored CPU default and randomized palettes in real Arcade and Team Arcade Single bouts."""

import argparse
import os
from pathlib import Path
import re
import subprocess
import tempfile

from check_arcade_flow import SAMPLE, prepare

TITLE = """
menu.itemname.options = Options
menu.itemname.arcade = Arcade
menu.itemname.teamarcade = Team Arcade
"""

OPTIONS = """
[Option Info]
fadein.time = 0
fadeout.time = 0
menu.itemname.menugame = Game Settings
menu.itemname.menugame.aipalette = Arcade Palette
menu.itemname.menugame.back = Back
menu.itemname.savereturn = Save and Return
menu.valuename.default = Preferred
menu.valuename.random = Shuffle
menu.done.key = a
menu.add.key = R
menu.subtract.key = L
"""


def prepare_opponent_palettes(game):
    prepare(game, loss=False, team=True)
    theme = game / "reference/system.def"
    source = re.sub(r"(?m)^menu\.itemname\.camp.*\n", "", theme.read_text())
    theme.write_text(source.replace("menu.itemname.exit = Exit", TITLE + "menu.itemname.exit = Exit") + OPTIONS)
    # One opponent matches the original palette oracle's two roster RNG draws.
    roster = game / "reference/select.def"
    roster.write_text(roster.read_text().replace("arcade.maxmatches = 1,1", "arcade.maxmatches = 1,0"))
    warden = game / "chars/hit-confirm/warden.def"
    source = warden.read_text().replace("[Info]", "[Info]\npal.defaults = 2, 3")
    source = source.replace("[Palette Keymap]", "pal3 = colors/cool.act\n\n[Palette Keymap]")
    warden.write_text(source)
    act = warden.parent / "colors/cool.act"
    act.parent.mkdir()
    act.write_bytes(bytes([16, 222, 96]) * 255 + bytes(3))
    with (game / "save/config.ini").open("a") as config:
        config.write("\n[Arcade]\nAI.RandomColor = 0\n")


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    args = cli.parse_args()
    with tempfile.TemporaryDirectory(prefix="arcade-opponent-palette-") as folder:
        for mode in ("arcade", "team"):
            for policy in ("default", "random"):
                game = Path(folder) / (mode + "-" + policy)
                prepare_opponent_palettes(game)
                # 29a480a2 aligns with upstream defaultMotif.ini / options.lua silent BGM draws
                # (title, option, title, select) before the 2 roster draws (pre=6 total).
                subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                    "res://tests/ArcadeGameSettingsCheck.tscn", "--", "--ikemen-root", str(game),
                    "-ikemen-seed", "788", *(["--palette-team"] if mode == "team" else []),
                    *(["--palette-random"] if policy == "random" else [])], check=True, timeout=40)


if __name__ == "__main__":
    main()
