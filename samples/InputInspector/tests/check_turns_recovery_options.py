"""Adjust the original Turns options, then exercise them in the next native match."""
import argparse
import os
from pathlib import Path
import subprocess
import tempfile

from check_arcade_opponent_palette import SAMPLE, prepare_opponent_palettes


def prepare_recovery(game):
    prepare_opponent_palettes(game)
    motif = game / "reference/system.def"
    motif.write_text(motif.read_text().replace("menu.itemname.menugame.aipalette = Arcade Palette", """menu.itemname.menugame.menuturns = Turns Settings
menu.itemname.menugame.menuturns.turnsrecoverybase = Turns Recovery Base
menu.itemname.menugame.menuturns.turnsrecoverybonus = Turns Recovery Bonus
menu.itemname.menugame.menuturns.back = Back""").replace("menu.itemname.savereturn = Save and Return",
        "menu.itemname.savereturn = Save and Return\nmenu.itemname.return = Return Without Saving"))
    config = game / "save/config.ini"
    config.write_text(config.read_text().replace("[Options]", "[Options]\nTurns.Recovery.Base = 0\nTurns.Recovery.Bonus = 99.5"))
    fighter = game / "chars/hit-confirm"
    with (fighter / "robot.air").open("a") as animation:
        animation.write("\n[Begin Action 9800]\n20,1,0,0,-1\n")
    with (fighter / "arcade-mode.zss").open("a") as states:
        states.write("""
[StateDef +1]
if TeamSide = 1 && RoundState = 2 && GameOption(Options.Turns.Recovery.Base) = 0.5
    && GameOption(Options.Turns.Recovery.Bonus) = 100 && Anim != 9800 {
    ChangeAnim { value: 9800 }
}
""")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-turns-recovery-") as folder:
        for name, modes in (("in-session", [["--return-without-saving"]]),
                            ("saved", [[], ["--reopen"]]), ("off-grid", [["--legacy-off-grid"]])):
            game = Path(folder) / name
            prepare_recovery(game)
            if name == "off-grid":
                config = game / "save/config.ini"
                config.write_text(config.read_text().replace("Turns.Recovery.Bonus = 99.5", "Turns.Recovery.Bonus = 27.7"))
            for flags in modes:
                subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                    "res://tests/ArcadeGameSettingsCheck.tscn", "--", "--ikemen-root", str(game),
                    "-ikemen-seed", "783", "--turns-recovery", *flags], check=True, timeout=40)


if __name__ == "__main__":
    main()
