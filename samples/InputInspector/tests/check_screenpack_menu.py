"""Challenge the normal desktop game with a custom Screenpack and external settings."""

import argparse
import configparser
import os
from shutil import copyfile
from pathlib import Path
import subprocess
import sys
import tempfile
from zipfile import ZipFile

SAMPLE = Path(__file__).resolve().parents[1]

MENU = """
[Title Info]
footer.overlay.alpha = 0,255
footer.title.font = -1
footer.info.font = -1
menu.title.uppercase = 0
menu.done.key = a
menu.itemname.versus = Local Duel
menu.itemname.spacer1 = -
menu.itemname.options = Rulebook
menu.itemname.extras = Extras Test
menu.itemname.extras.samplearchive = Records Test
menu.itemname.exit = Exit Test

[Option Info]
menu.add.key = R
menu.itemname.menugame = Match Rules
menu.itemname.menugame.roundtime = Clock
menu.itemname.return = Keep for This Session
menu.itemname.savereturn = Write Settings

[Demo Mode]
enabled = 0
"""

TITLE_VISIBILITY = """
[Title Info]
footer.overlay.alpha = 0,255
footer.title.font = -1
footer.info.font = -1
footer.version.font = -1
menu.done.key = a
menu.itemname.menuarcade = Arcade
menu.itemname.menuarcade.arcade = Single
menu.itemname.menuarcade.back = Back
menu.itemname.menuversus = VS Mode
menu.itemname.menuversus.versus = Duel
menu.itemname.menuversus.versuscoop = Versus Co-Op
menu.itemname.menuversus.freebattle = Quick
menu.itemname.menuversus.back = Back
menu.itemname.storymode = Story
menu.itemname.storymode.back = Back
menu.itemname.menumission = Mission
menu.itemname.menumission.survival = Survival
menu.itemname.menumission.bonusgames = BONUS GAMES
menu.itemname.menumission.back = Back
menu.itemname.menumission.bonusgames.back = Back
menu.itemname.exit = Exit

[Demo Mode]
enabled = 0
"""


def prepare(game, default_options=False):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    motif = game / "reference" / "system.def"
    theme = motif.read_text().replace("fight = fight.def", "fight = fight.def\nselect = lists.zip/lists/custom.def")
    menu = MENU
    if default_options:
        title, remainder = menu.split("[Option Info]", 1)
        _, demo = remainder.split("[Demo Mode]", 1)
        menu = title + "[Option Info]\nmenu.pos = 80,36\nmenu.item.spacing = 0,11\n\n[Demo Mode]" + demo
    motif.write_text(theme + menu, encoding="utf-8")
    with ZipFile(motif.parent / "lists.zip", "x") as archive:
        archive.write(motif.parent / "select.def", "lists/custom.def")
    config = game / "save" / "config.ini"
    settings = config.read_text()
    if default_options:
        settings += "\n[Options]\nDifficulty = 4\n"
    config.write_text(settings + "\n[Custom]\nTestCustomKey = retained\n", encoding="utf-8")

def prepare_title_visibility(game, populated):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    motif = game / "reference" / "system.def"
    motif.write_text(motif.read_text() + TITLE_VISIBILITY, encoding="utf-8")
    config = game / "save" / "config.ini"
    settings = config.read_text().replace("[Config]\n", f"[Config]\nLanguage = en\nPlayers = {4 if populated else 3}\n", 1)
    config.write_text(settings, encoding="utf-8")
    roster = motif.with_name("select.def")
    if populated:
        roster.write_text("""[Characters]
hit-confirm/robot.def, name = Slate trial, exclude = 1, bonus = 1
hit-confirm/fighter.def, name = Brass trial, bonus = 1.0
missing-fighter, bonus = 1
RandomSelect, bonus = 1
[StoryMode]
name = river_road
displayname = River Road
path = story/river.lua
name = hidden_road
displayname = Hidden Road
unlock = false
[en.StoryMode]
name = mountain_road
displayname = Mountain Road
[fr.StoryMode]
name = foreign_road
displayname = Foreign Road
""", encoding="utf-8")
    else:
        roster.write_text(roster.read_text() + "missing-fighter, bonus = 1\nRandomSelect, bonus = 1\n[StoryMode]\nname =\n",
                          encoding="utf-8")


def prepare_audio_options(game):
    from check_screenpack_text import menu_sounds

    prepare(game, default_options=True)
    motif = game / "reference/system.def"
    theme = motif.read_text().replace("snd =\n", "snd = menu-cues.snd\n", 1)
    for section in ("Title Info", "Option Info"):
        theme = theme.replace(f"[{section}]\n", f"[{section}]\ncursor.move.snd = 1,0\ncursor.done.snd = 1,1\n")
    motif.write_text(theme, encoding="utf-8")
    sounds = menu_sounds()
    (motif.parent / "menu-cues.snd").write_bytes(sounds)
    fighter = game / "chars/hit-confirm"
    (fighter / "trainingdummy.snd").write_bytes(sounds)
    with (fighter / "fighter.cmd").open("a", encoding="utf-8") as cmd:
        cmd.write("""
[Statedef -2]
[State -2, Verify the active volume setting]
type = PlaySnd
trigger1 = RoundState = 2 && SoundVar(1,group) = -1
value = 1,0
channel = 1
volumescale = 50
loop = 1
""")
    # This fixture measures the centered voice; stereo gains have their own fight test.
    with (game / "save/config.ini").open("a", encoding="utf-8") as config:
        config.write("\n[Sound]\nMasterVolume = 199\nWavVolume = 99\nStereoEffects = 0\n")


def prepare_menu_ranking(game):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
    motif = game / "reference/system.def"
    motif.write_text(motif.read_text() + """
[Title Info]
menu.done.key = a, s
menu.hiscore.key = s
menu.itemname.menuarcade = Arcade
menu.itemname.menuarcade.arcade = Solo
menu.itemname.menuarcade.teamarcade = Team
menu.itemname.menuarcade.back = Back
menu.itemname.exit = Exit

[Hiscore Info]
enabled = 1
time = 120
fadein.time = 2
fadeout.time = 2

[Demo Mode]
enabled = 0
""")
    copyfile(SAMPLE / "tests/fixtures/advance-rectangles.ttf", motif.with_name("ranking-fixture.ttf"))
    motif.with_name("f-6x9.def").write_text("[Def]\ntype = truetype\nsize = 0,9\nfile = ranking-fixture.ttf\n")
    stats = game / "save/stats.json"
    stats.write_text('{"modes":{"arcade":{"ranking":[{"score":1700,"name":"AJA","chars":["robot"]}]}}}\n')
    return stats


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--default-options", action="store_true", help="Use the built-in Options rows with an authored layout.")
    parser.add_argument("--shaders", type=Path, help="Exercise the Shaders menu with assets from the original Windows ZIP.")
    parser.add_argument("--title-visibility", action="store_true", help="Check roster and player gated title branches.")
    parser.add_argument("--audio-options", action="store_true", help="Check active menu and match gains and saved volumes.")
    parser.add_argument("--audio-ducking", action="store_true", help="Check live Audio Ducking switches, save and restart.")
    parser.add_argument("--startup-audio", action="store_true", help="Check the master volume startup arguments.")
    parser.add_argument("--debug-mode", action="store_true", help="Check the original Debug Mode controls and explicit saving.")
    parser.add_argument("--players", action="store_true", help="Check the Players option and saved input profiles.")
    parser.add_argument("--keyboard-options", action="store_true", help="Check keyboard capture, rollback and save.")
    parser.add_argument("--menu-ranking", action="store_true", help="Browse a published ranking from the title menus.")
    args = parser.parse_args()

    def run(game, *checks, root_flag="--ikemen-root"):
        subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                        "res://tests/ScreenpackMenuCheck.tscn", "--", root_flag, str(game), *checks],
                       check=True, timeout=30)

    with tempfile.TemporaryDirectory(prefix="godot-screenpack-check-") as scratch:
        if args.title_visibility:
            for populated in (False, True):
                game = Path(scratch) / ("populated" if populated else "empty")
                prepare_title_visibility(game, populated)
                run(game, "--title-populated-check" if populated else "--title-empty-check")
            return
        game = Path(scratch) / "game"
        if args.shaders:
            prepare(game, default_options=True)
            config = game / "save/config.ini"
            with config.open("a") as settings:
                settings.write("\n[Video]\nExternalShaders =\n")
            with ZipFile(args.shaders) as archive:
                for path in ("font/f-6x9.def", "font/f-6x9.sff", "external/shaders/HQ2x.vert"):
                    archive.extract(path, game)
                run(game, "--shaders-missing-check")
                for name in ("HQ2x", "HQ4x", "Scanline"):
                    for suffix in (".frag", ".vert"):
                        path = f"external/shaders/{name}{suffix}"
                        archive.extract(path, game)
            run(game, "--shaders-check")
            print("PASS ordered shader toggles, unsaved return and explicit save with real restart exit")
            run(game, "--shaders-restart-check")
            print("PASS reopening restores shader priorities, and Disable and restart clear the saved shader chain")
            return
        if args.menu_ranking:
            stats = prepare_menu_ranking(game)
            before = stats.read_bytes()
            run(game, "--menu-ranking-check")
            if stats.read_bytes() != before:
                raise AssertionError("Browsing a published ranking rewrote the save.")
            return
        if args.startup_audio:
            prepare_audio_options(game)
            for volume, flags in (
                (25, ["-setvolume", "25"]),
                (125, ["-setvolume", "125"]),
                (199, ["-setvolume", "-unused", "ignored"]),
                (0, ["-setvolume", "broken", "-nosound"]),
            ):
                run(game, "--startup-audio-check", str(volume), *flags, root_flag="--ikemen-launch-root")
            for flags in (["-setvolume"], ["-setvolume", "2.5"]):
                result = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--",
                                         "--ikemen-launch-root", str(game), *flags],
                                        capture_output=True, text=True, timeout=15)
                if result.returncode != 2 or "for -setvolume" not in result.stderr:
                    raise AssertionError(f"{flags}: {result.returncode}, {result.stderr}")
                config = configparser.ConfigParser()
                config.read(game / "save/config.ini")
                if config.getint("Sound", "MasterVolume") != 199:
                    raise AssertionError(f"{flags} rewrote the configured master volume.")
                print(f"PASS {flags} reports a startup error and preserves the saved volume", flush=True)
            return
        if args.audio_options:
            prepare_audio_options(game)
            run(game, "--audio-options-check")
            return
        if args.audio_ducking:
            prepare_audio_options(game)
            with (game / "save/config.ini").open("a", encoding="utf-8") as settings:
                settings.write("AudioDucking = 0\n")
            run(game, "--audio-ducking-check")
            run(game, "--audio-ducking-restart-check")
            return
        if args.debug_mode:
            prepare(game, default_options=True)
            config = game / "save/config.ini"
            config.write_text(config.read_text() + "\n[Debug]\nAllowDebugMode = 1\nAllowDebugKeys = 0\n")
            run(game, "--debug-mode-check")
            return
        if args.players:
            prepare(game, default_options=True)
            config = game / "save/config.ini"
            with config.open("a") as settings:
                settings.write("\n[Config]\nPlayers = 4\n[Keys_P4]\nx = F6\n[Joystick_P4]\nRumbleOn = 1\n")
            run(game, "--players-check")
            settings = configparser.ConfigParser(strict=False, interpolation=None)
            settings.read(config, encoding="utf-8-sig")
            assert settings.getint("Config", "Players") == 6
            assert settings["Keys_P1"]["x"] == "r"
            assert settings["Keys P4"]["x"] != "F6"
            assert not settings.getboolean("Joystick P4", "RumbleOn")
            for player in range(1, 9):
                section = f"Joystick_P{player}" if player <= 2 else f"Joystick P{player}"
                assert settings.getint(section, "Joystick") == player - 1
            for player in range(3, 9):
                assert not settings.has_section(f"Keys_P{player}") and not settings.has_section(f"Joystick_P{player}")
            print("PASS removed/recreated profiles use defaults and the original first-player mapping survives")
            return
        if args.keyboard_options:
            prepare(game, default_options=True)
            font = game / "reference"
            copyfile(SAMPLE / "tests/fixtures/advance-rectangles.ttf", font / "keyboard-fixture.ttf")
            (font / "f-6x9.def").write_text("[Def]\ntype = truetype\nsize = 0,9\nfile = keyboard-fixture.ttf\n")
            run(game, "--keyboard-options-check")
            return
        prepare(game, args.default_options)
        checks = ["--default-options-check"] if args.default_options else []
        run(game, *checks)

if __name__ == "__main__":
    main()
