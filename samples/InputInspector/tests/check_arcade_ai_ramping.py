"""Exercise the native AI Ramping menu and observe its level in the next Arcade match."""

import argparse
import os
from pathlib import Path
import subprocess
import tempfile

from check_arcade_opponent_palette import SAMPLE, prepare_opponent_palettes


def prepare_ramp(game):
    prepare_opponent_palettes(game)
    theme = game / "reference/system.def"
    theme.write_text(theme.read_text().replace("menugame.aipalette = Arcade Palette", "menugame.airamping = AI Ramping")
        .replace("valuename.default = Preferred", "valuename.no = Fixed")
        .replace("valuename.random = Shuffle", "valuename.yes = Variable")
        .replace("menu.itemname.savereturn = Save and Return",
                 "menu.itemname.savereturn = Save and Return\nmenu.itemname.return = Return Without Saving"))
    roster = game / "reference/select.def"
    roster.write_text(roster.read_text().replace(", ai=0", ""))
    config = game / "save/config.ini"
    config.write_text(config.read_text().replace("AI.RandomColor = 0",
        "AI.Ramping = 0\narcade.AIramp.start = 2,-2\n\n[Options]\nDifficulty = 5"))
    fighter = game / "chars/hit-confirm"
    with (fighter / "robot.air").open("a", encoding="utf-8") as animation:
        # Distinct sprite groups avoid a false positive from the normal idle animation.
        animation.write("""
[Begin Action 9803]
20,0,0,0,-1

[Begin Action 9805]
20,1,0,0,-1
""")
    states = fighter / "arcade-mode.zss"
    states.write_text(states.read_text(encoding="utf-8").replace("[StateDef -2]", """[StateDef -2]
if AILevel > 0 && Anim != 9800 + AILevel {
    ChangeAnim { value: 9800 + AILevel }
}
""", 1), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="native-arcade-ramping-") as folder:
        for name, flags in (
            ("off", []),
            ("on", ["--arcade-ramping-on"]),
            ("in-session", ["--arcade-ramping-on", "--return-without-saving"]),
        ):
            game = Path(folder) / name
            prepare_ramp(game)
            subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                "res://tests/ArcadeGameSettingsCheck.tscn", "--", "--ikemen-root", str(game), "-ikemen-seed", "783",
                "--arcade-ramping", *flags], check=True, timeout=40)


if __name__ == "__main__":
    main()
