"""Walk a content-defined Bonus Games entry through the normal desktop game."""

import argparse
import json
from pathlib import Path
import subprocess
import tempfile
import wave

from check_freebattle_simul import SAMPLE, prepare as prepare_simul


def prepare(root):
    prepare_simul(root)
    motif = root / "reference/system.def"
    theme = motif.read_text().replace("menu.itemname.menuversus = VS Mode", "menu.itemname.menumission = Mission")
    theme = theme.replace("menu.itemname.menuversus.freebattle = Quick Match", """menu.itemname.menumission.bonusgames = Bonus Games
menu.itemname.menumission.bonusgames.back = Back""")
    theme = theme.replace("menu.itemname.menuversus.replay = Replay\n", "")
    theme = theme.replace("menu.itemname.menuversus.back = Back", "menu.itemname.menumission.back = Back")
    motif.write_text(theme.replace("title.freebattle.text = Quick Match", "title.bonus.text = Fixture Bonus"))
    select = root / "reference/select.def"
    select.write_text(select.read_text()
                      .replace("north.def, ai = 0", "north.def, music = player.wav, victory.music = winner.wav 92")
                      .replace("ridge.def, ai = 0", "ridge.def, bonus = 1, exclude = 1")
                      .replace("stages/hit-confirm.def\n", "stages/hit-confirm.def, round1.music = alternate.wav\n")
                      .replace("vale.def, ai = 0", "vale.def, stages/hit-confirm.def, includestage = 0, bonus = 1, "
                               "exclude = 1, ai = 3, time = 1, rounds = 1, "
                               "round1.music = home.wav 80 100 200, round1.music = other-home.wav 70 150 250, "
                               "life.music = home-low.wav"))
    stage = root / "stages/hit-confirm.def"
    with stage.open("a") as definition:
        definition.write("\n[Music]\nbgmusic = stage.wav\nlife.bgmusic = stage-low.wav\n")
    # Distinct stream metadata lets the scene verify the resources the BGM voice opened.
    for name, rate in (("stage", 24000), ("alternate", 22050), ("player", 16000),
                       ("home", 48000), ("other-home", 32000), ("winner", 44100),
                       ("stage-low", 8000), ("home-low", 12000)):
        directory = stage.parent / "sound"
        directory.mkdir(exist_ok=True)
        with wave.open(str(directory / f"{name}.wav"), "wb") as stream:
            stream.setparams((1, 1, rate, 0, "NONE", "not compressed"))
            stream.writeframes(bytes([128, 160, 128, 96]) * (rate // 4))
    config = root / "save/config.ini"
    config.write_text(config.read_text().replace("Match.Wins = 1", "Match.Wins = 2", 1))
    for path in (root / "chars/hit-confirm").glob("*-watch.zss"):
        path.write_text(f'''[Statedef -2]
if GameMode = "bonus" && RoundState = 2 && Var(55) = 0 {{
    Var(55) := 1;
    PrintToConsole {{ text: "bonus-route {path.stem.removesuffix('-watch')} side=%d ai=%d home=%d x=%d time=%d"; params: TeamSide, AILevel, IsHomeTeam, Floor(Pos X), TimeRemaining + TimeElapsed }}
}}
if GameMode = "bonus" && RoundState = 2 && TeamSide = 2 {{
    CtrlSet {{ value: 0 }}
    LifeSet {{ value: 1 }}
}}
if GameMode = "bonus" && RoundState = 2 && RoundNo > 1 && TeamSide = 1 && Var(56) = 0 {{
    Var(56) := 1;
    PrintToConsole {{ text: "unexpected bonus round" }}
}}
''')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-bonus-games-") as current:
        root = Path(current)
        prepare(root)
        game = subprocess.run([args.godot, "--headless", "--fixed-fps", "60", "--path", str(SAMPLE),
                               "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(root), "--bonus-route"],
                              capture_output=True, text=True, timeout=45)
        print(game.stdout, end="")
        print(game.stderr, end="")
        game.check_returncode()
        matches = [line for line in game.stdout.splitlines() if line.startswith("bonus-route ")]
        assert matches == ["bonus-route north side=1 ai=0 home=0 x=-18 time=60",
                           "bonus-route vale side=2 ai=3 home=1 x=18 time=60"], matches
        assert "unexpected bonus round" not in game.stdout
        stats = json.loads((root / "save/stats.json").read_text())
        assert stats == {"playtime": 1, "modes": {"bonus": {"playtime": 1, "clear": 1,
                                                            "clearcount": {"north": 1}}}}, stats
        print("PASS Bonus Games saves playtime and the selected fighter's clear count on settlement")


if __name__ == "__main__":
    main()
