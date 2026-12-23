"""Check the Red Life setting through the desktop menu and the next Arcade fight."""
import argparse
import os
from pathlib import Path
import subprocess
import tempfile

from check_arcade_opponent_palette import SAMPLE, prepare_opponent_palettes


def prepare_red_life(game):
    prepare_opponent_palettes(game)
    motif = game / "reference/system.def"
    motif.write_text(motif.read_text().replace("[Option Info]\n", "[Option Info]\nfadein.time = 0\nfadeout.time = 0\n")
        .replace("menugame.aipalette = Arcade Palette", "menugame.redlife = Red Life")
        .replace("menu.itemname.savereturn = Save and Return",
                 "menu.itemname.savereturn = Save and Return\nmenu.itemname.return = Return Without Saving"))
    with (game / "chars/hit-confirm/arcade-mode.zss").open("a") as states:
        states.write("""
[StateDef +1]
if TeamSide = 1 && RoundNo = 1 && RoundState = 2 && Var(56) = 0 {
    Var(56) := 1;
    LifeSet { value: 65 }
    RedLifeSet { value: 100 }
    PrintToConsole { text: "red-life-option life=%d red=%d"; params: Life, RedLife }
}
""")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-red-life-option-") as temporary:
        for save in (False, True):
            game = Path(temporary) / ("saved" if save else "unsaved")
            prepare_red_life(game)
            for reopened in (False, True):
                case = ("saved" if save else "unsaved") + (" after restart" if reopened else " in-session")
                flags = [] if save else ["--return-without-saving"]
                if reopened:
                    flags.append("--reopen")
                result = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                    "res://tests/ArcadeGameSettingsCheck.tscn", "--", "--ikemen-root", str(game),
                    "-ikemen-seed", "783", "--red-life", *flags], capture_output=True, text=True, timeout=40)
                if result.returncode:
                    print(result.stdout, end="")
                    print(result.stderr, end="")
                    result.check_returncode()
                expected = 100 if reopened and not save else 65
                actual = [line for line in result.stdout.splitlines() if line.startswith("red-life-option ")]
                if actual != [f"red-life-option life=65 red={expected}"]:
                    raise ValueError(f"Unexpected Red Life in {case} match: {actual}\n{result.stdout}\n{result.stderr}")
                print(f"PASS {case} Red Life reaches the next Arcade fight (Life=65, RedLife={expected})")


if __name__ == "__main__":
    main()
