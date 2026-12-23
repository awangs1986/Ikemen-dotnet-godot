"""Render a self-authored TrueType countdown through the normal quick-match scene."""

import argparse
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
from zipfile import ZipFile

from check_fight_hud import SAMPLE, prepare


def prepare_true_type_countdown(game, tape, *, subpixel=False):
    prepare(game, tape)
    reference = game / "reference"
    shutil.copyfile(Path(__file__).with_name("fixtures") / "countdown-rectangles.ttf",
                    reference / "countdown-rectangles.ttf")
    (reference / "countdown-rectangles.def").write_text(
        "[Def]\ntype = truetype\nsize = 0,20\nfile = countdown-rectangles.ttf\n", encoding="utf-8")
    fight = reference / "fight.def"
    definition = fight.read_text(encoding="utf-8")
    old = """pos = 140,62
counter.font = 4,0,1,235,101,89
counter99.font = 4,0,1,70,210,130
counter99.offset = 1,5"""
    if definition.count(old) != 1:
        raise ValueError("The quick-match timer fixture changed.")
    definition = definition.replace("font4 = authored-timer.def", "font4 = countdown-rectangles.def", 1)
    offset = "counter99.offset = .5,0\n" if subpixel else ""
    fight.write_text(definition.replace(old, f"""pos = 140,80
counter.font = 4,0,1,32,64,96,128
counter99.font = 4,0,1,32,64,96,128
{offset}counter99.palfx.time = 3
counter99.palfx.hue = 256
counter99.palfx.invertall = 1
counter99.palfx.color = 128
counter99.palfx.add = 16,8,0
counter99.palfx.mul = 256,128,256"""), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--subpixel", action="store_true", help="Check the two half-coverage edges at a fractional offset.")
    args = parser.parse_args()
    evidence_zip = SAMPLE.parents[1] / ".scratch/ikemen-godot-port/evidence/61/windows-x64/evidence.zip"
    with ZipFile(evidence_zip) as baseline, tempfile.TemporaryDirectory(prefix="countdown-truetype-") as temporary:
        game = Path(temporary) / "game"
        prepare_true_type_countdown(game, baseline.read("reference/keyboard.json"), subpixel=args.subpixel)
        try:
            result = subprocess.run([
                args.godot, "--rendering-method", "gl_compatibility", "--audio-driver", "Dummy",
                "--path", str(SAMPLE), "--fixed-fps", "60", "res://tests/FightHudCheck.tscn", "--",
                "--ikemen-root", str(game), "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def",
                "-s", "stages/robot-duel.def", "-p1.ai", "0", "-p2.ai", "0", "-rounds", "2", "-draws", "0",
                "-time", "99", "-p1.pal", "1", "-p2.pal", "2", "-width", "320", "-height", "240",
                "-ikemen-input", str(game / "keyboard.json"), "-ikemen-trace", str(game / "battle.json"),
                "--countdown-truetype-check",
                *(["--countdown-truetype-subpixel-check"] if args.subpixel else []),
            ], capture_output=True, text=True, timeout=40)
            print(result.stdout, end="")
            print(result.stderr, end="")
            result.check_returncode()
            if "PASS TrueType countdown applies authored PalFX for three steps and restores font paint" not in result.stdout:
                raise AssertionError("TrueType countdown reached no graphical verdict.")
            if (game / "battle.json").read_bytes() != baseline.read("raw/final-keys-30/battle.json"):
                raise AssertionError("TrueType countdown changed the frozen battle trace.")
            print("PASS TrueType countdown preserves the 343-frame trace")
        finally:
            if args.evidence:
                args.evidence.mkdir(parents=True, exist_ok=True)
                for image in game.glob("*-countdown-truetype.png"):
                    shutil.copyfile(image, args.evidence / image.name)
                if (game / "battle.json").is_file():
                    shutil.copyfile(game / "battle.json", args.evidence / "battle.json")


if __name__ == "__main__":
    main()
