"""Wait through real idle fights, Arcade ranking and the title intro."""
import argparse
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import wave

SAMPLE = Path(__file__).resolve().parents[1]
MOTIF = """
[Title Info]
menu.itemname.versus = VS Mode
menu.itemname.exit = Exit
fadein.time = 0
fadeout.time = 0

[Demo Mode]
title.waittime = 12
fight.endtime = 20
intro.waitcycles = 1
fadein.time = 0
fadeout.time = 0

[Hiscore Info]
enabled = 1
time = 16
fadein.time = 0
fadeout.time = 0
"""


TITLE_FADE_MOTIF = """
[Title Info]
menu.itemname.versus = VS Mode
menu.itemname.exit = Exit
fadein.time = 0
fadeout.time = 10
fadeout.col = 53,101,157

[Demo Mode]
title.waittime = 600
fight.endtime = 1500
fadein.time = 0
"""


def check_title_fade(game, godot):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    motif = game / "reference/system.def"
    motif.write_text(motif.read_text().replace("fadeout.time = 0\n", "", 1) + TITLE_FADE_MOTIF)
    subprocess.run([godot, "--headless", "--fixed-fps", "60", "--path", str(SAMPLE),
                    "res://tests/DesktopMenuCheck.tscn", "--", "--ikemen-root", str(game),
                    "--demo-title-fade-check"], check=True, timeout=30)


def check_intro_music(game, godot):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    motif = game / "reference/system.def"
    theme = motif.read_text().replace("fight = fight.def", "fight = fight.def\nintro.storyboard = cycle-intro.def")
    demo = MOTIF.replace("intro.waitcycles = 1", "intro.waitcycles = 0\nfight.stopbgm = 0\nfight.playbgm = 0")
    motif.write_text(theme + demo + "\n[Music]\ntitle.bgm = title.wav\n")
    (game / "reference/cycle-intro.def").write_text(
        "[SceneDef]\nstopmusic = 0\n[Scene 0]\nclearcolor = 41,75,103\nend.time = 12\n")
    roster = game / "reference/select.def"
    roster.write_text(roster.read_text().replace("stages/hit-confirm.def", "stages/hit-confirm.def, includestage = 0"))
    with wave.open(str(game / "reference/title.wav"), "wb") as track:
        track.setparams((1, 1, 8000, 0, "NONE", "not compressed"))
        track.writeframes(bytes([128]) * 8000)
    subprocess.run([godot, "--headless", "--fixed-fps", "60", "--path", str(SAMPLE),
                    "res://tests/DemoIntroMusicCheck.tscn", "--", str(game)], check=True, timeout=30)


def check_menu_music(scratch, godot, cue):
    action = "replay = Replay" if cue == "replay" else "options = Options"
    leave = ("menu.itemname.back = Back" if cue == "replay" else
             "menu.itemname.return = Return Without Saving\nmenu.itemname.savereturn = Save and Return")
    for variant, music in (("missing", None), ("same", "title.wav"), ("multiple", f"{cue}.wav, title.wav")):
        game = scratch / variant
        subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
        with (game / "reference/system.def").open("a", encoding="utf-8") as motif:
            motif.write(f"""
[Title Info]
menu.done.key = a
menu.itemname.{action}
menu.itemname.exit = Exit

[{cue.title()} Info]
fadein.time = 0
fadeout.time = 0
menu.done.key = a
{leave}

[Demo Mode]
enabled = 0

[Music]
title.bgm = title.wav, other.wav
""")
            if music:
                motif.write(f"{cue}.bgm = {music}\n")
        for name, rate in (("title", 16000), (cue, 22050), ("other", 32000)):
            with wave.open(str(game / "reference" / f"{name}.wav"), "wb") as track:
                track.setparams((1, 1, rate, 0, "NONE", "not compressed"))
                track.writeframes(bytes([128, 160, 128, 96]) * rate)
        result = subprocess.run([godot, "--headless", "--fixed-fps", "60", "--path", str(SAMPLE),
                                 "res://tests/DemoIntroMusicCheck.tscn", "--", str(game), f"--{cue}-music", variant],
                                check=True, text=True, stdout=subprocess.PIPE, timeout=30)
        print(result.stdout, end="")
        if f"PASS {cue} music {variant}" not in result.stdout.splitlines():
            raise ValueError(f"Incomplete menu music check: {variant}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--title-fade-only", action="store_true", help="Check the fixed title-to-demo fade.")
    parser.add_argument("--option-music-only", action="store_true", help="Check title and option music draws.")
    parser.add_argument("--replay-music-only", action="store_true", help="Check the empty Replay Select menu, without opening a tape.")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-demo-intermission-") as folder:
        if args.option_music_only or args.replay_music_only:
            if args.option_music_only:
                check_menu_music(Path(folder) / "options", args.godot, "option")
            if args.replay_music_only:
                check_menu_music(Path(folder) / "replay", args.godot, "replay")
            return
        check_title_fade(Path(folder) / "title-fade", args.godot)
        if args.title_fade_only:
            return
        check_intro_music(Path(folder) / "intro-music", args.godot)
        for name, saved, move_focus in (("ranking", True, False), ("no-ranking", False, False), ("move-focus", True, True)):
            game = Path(folder) / name
            subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
            motif = game / "reference/system.def"
            motif.write_text(motif.read_text().replace("fight = fight.def", "fight = fight.def\nintro.storyboard = cycle-intro.def") + MOTIF)
            (game / "reference/cycle-intro.def").write_text("[Scene 0]\nclearcolor = 41,75,103\nend.time = 12\n")
            stats = game / "save/stats.json"
            if saved:
                stats.write_text(json.dumps({"modes": {"arcade": {"ranking": [
                    {"score": 1300, "name": "ACE", "chars": ["robot"]},
                ]}}}) + "\n")
            before = stats.read_bytes() if saved else None
            run = subprocess.run([args.godot, "--headless", "--fixed-fps", "60", "--path", str(SAMPLE),
                                  "res://tests/DesktopMenuCheck.tscn", "--", "--ikemen-root", str(game),
                                  "--demo-intermission-check",
                                  *(["--demo-focus-reset-check"] if move_focus else [])],
                                 check=False, capture_output=True, text=True, timeout=30)
            expected = "PASS moving title focus" if move_focus else "PASS the second idle demo"
            if run.returncode or expected not in run.stdout:
                raise RuntimeError(f"{game.name} stopped with {run.returncode}\n{run.stdout}\n{run.stderr}")
            after = stats.read_bytes() if stats.exists() else None
            if before != after:
                raise AssertionError(f"{game.name}: the idle demonstration changed Arcade standings")
            print(f"{game.name}: {next(line for line in run.stdout.splitlines() if line.startswith('PASS '))}")


if __name__ == "__main__":
    main()
