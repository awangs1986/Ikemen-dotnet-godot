"""Exercise the official Survival menu and observe ordered encounters and their initial health."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile
import wave


SAMPLE = Path(__file__).resolve().parents[1]


def prepare(root, cooperative=False):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(root)], check=True, timeout=30)
    motif = root / "reference/system.def"
    with motif.open("a", encoding="utf-8") as stream:
        stream.write("""
[Title Info]
menu.done.key = a
menu.itemname.menumission = Mission
menu.itemname.menumission.survival = Survival
menu.itemname.menumission.survivalcoop = Survival Co-op
menu.itemname.menumission.timeattack = Time Attack
menu.itemname.menumission.back = Back

[Select Info]
rows = 1
columns = 3
p1.cursor.startcell = 0,0
teammenu.itemname.survival.single = Single
teammenu.itemname.survival.simul = Simul
teammenu.itemname.survivalcoop.single = Single
teammenu.itemname.survivalcoop.simul = Simul
teammenu.itemname.survivalcoop.tag = Tag
coopqueue = 1
p1.teammenu.done.key = a
p2.teammenu.done.key = b
paletteselect = 0
stage.randomselect = 0
fadein.time = 0
fadeout.time = 0
title.survival.text = Survival

[VS Screen]
time = 300

[Survival Results Screen]
show.time = 120
fadein.time = 6
fadeout.time = 16
winstext.font = f-6x9.def, 0, 0, 255, 255, 255
winstext.text = Rounds survived: %i
cancel.key = b

[Demo Mode]
enabled = 0
""")
    (root / "reference/select.def").write_text("""[Characters]
hit-confirm/robot.def, order = 2, ordersurvival = 0
hit-confirm/fighter.def, order = 3, ordersurvival = 2, ai = 3, time = 1, rounds = 5
hit-confirm/second.def, order = 1, ordersurvival = 3, ai = 4, time = 1, rounds = 5
[ExtraStages]
stages/robot-duel.def
stages/hit-confirm.def
[Options]
survival.maxmatches = 0,1,1
""", encoding="utf-8")
    config = root / "save/config.ini"
    config.write_text(config.read_text().replace("Time = 99", "Time = 15\nDifficulty = 6\nMatch.Wins = 2\nMatch.MaxDrawGames = 2"),
                      encoding="utf-8")
    fighters = root / "chars/hit-confirm"
    (fighters / "second.def").write_text((fighters / "fighter.def").read_text().replace(
        "Brass Sentinel", "Second Survival Target"), encoding="utf-8")
    for name in ("robot", "fighter", "second"):
        definition = fighters / (name + ".def")
        definition.write_text(definition.read_text().replace("[Files]\n", "[Files]\nst5 = survival.zss\n"), encoding="utf-8")
    (fighters / "survival.zss").write_text("""[Statedef -2]
if GameMode = "survival" && TeamSide = 1 && MatchNo = 1 {
    NotHitBy { playerno: 2; slot: 0; time: 2 }
    if RoundState = 4 && Var(56) = 0 {
        Var(56) := 1;
        PrintToConsole { text: "survival-first-finish life=%d"; params: Life }
    }
}
if GameMode = "survival" && RoundState = 2 && Var(55) = 0 {
    Var(55) := 1;
    PrintToConsole { text: "survival-match number=%d side=%d life=%d ai=%d start=%d persist=%d"; params: MatchNo, TeamSide, Life, AILevel, Floor(Pos X), GameVar(persistlife) }
    PrintToConsole { text: "survival-rules music=%d rounds=%d"; params: GameVar(persistmusic), GameVar(persistrounds) }
    if TeamSide = 1 && MatchNo = 1 {
        LifeSet { value: 77 }
    } else if TeamSide = 2 && MatchNo = 1 || TeamSide = 1 && MatchNo = 2 {
        LifeSet { value: 1 }
    }
}
""", encoding="utf-8")
    if cooperative:
        script = fighters / "survival.zss"
        rules = script.read_text().replace('GameMode = "survival"', 'GameMode = "survivalcoop"')
        rules = rules.replace("[Statedef -2]", """[Statedef -2]
if GameMode = "survivalcoop" && PlayerNo = 3 && TeamSide = 1 && RoundState = 2 && Var(56) = 0 {
    Var(56) := 1;
    PrintToConsole { text: "survival cooperative member on match %d life=%d"; params: MatchNo, Life }
    if MatchNo = 1 { LifeSet { value: 61 } }
}
""", 1)

        rules = rules.replace("if TeamSide = 1 && MatchNo = 1 {", "if PlayerNo = 1 && MatchNo = 1 {")
        script.write_text(rules, encoding="utf-8")


def prepare_music(root, rule):
    prepare(root)
    stage = root / "stages/hit-confirm.def"
    with stage.open("a", encoding="utf-8") as output:
        second_track = "first.wav" if rule == "continue" else "second.wav"
        output.write("\n[Music]\nround1.bgmusic = first.wav\n")
        if rule != "roster-stage":
            output.write(f"round2.bgmusic = {second_track}\n")
        if rule == "after-life":
            output.write("life.bgmusic = second.wav\n")
        if rule == "after-victory":
            output.write("victory.bgmusic = second.wav\n")
    if rule in ("roster", "roster-stage"):
        roster = root / "reference/select.def"
        entries = roster.read_text().replace("stages/hit-confirm.def\n", "stages/hit-confirm.def, round2.music = second.wav\n")
        if rule == "roster":
            entries = entries.replace("ai = 4, time = 1, rounds = 5",
                                      "ai = 4, time = 1, rounds = 5, round2.music = roster.wav")
        roster.write_text(entries)
    for filename, rate in (("first.wav", 48000), ("second.wav", 22050), ("roster.wav", 32000)):
        with wave.open(str(stage.parent / filename), "wb") as stream:
            stream.setparams((1, 1, rate, 0, "NONE", "not compressed"))
            stream.writeframes(bytes([128, 160, 128, 96]) * rate)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--cooperative-only", action="store_true")
    parser.add_argument("--music-only", action="store_true")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-survival-mode-") as scratch:
        if args.music_only:
            for rule in ("switch", "continue", "after-life", "after-victory", "roster-stage", "roster"):
                root = Path(scratch) / rule
                prepare_music(root, rule)
                subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                                "res://tests/SurvivalModeCheck.tscn", "--", "--ikemen-root", str(root),
                                f"--survival-music={rule}"], check=True, timeout=40)
            return
        for controller in (() if args.cooperative_only else (1, 2)):
            root = Path(scratch) / f"p{controller}"
            prepare(root)
            extra = ["--survival-player2"] if controller == 2 else []
            game = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                                   "res://tests/SurvivalModeCheck.tscn", "--", "--ikemen-root", str(root), *extra],
                                  capture_output=True, text=True, timeout=40)
            print(game.stdout, end="")
            print(game.stderr, end="", file=sys.stderr)
            game.check_returncode()
            assert "survival-first-finish life=77" in game.stdout.splitlines(), "First match did not settle at 77 life."
            expected = [
                "survival-match number=1 side=1 life=130 ai=0 start=-18 persist=1",
                "survival-match number=1 side=2 life=130 ai=3 start=18 persist=1",
                "survival-match number=2 side=1 life=77 ai=0 start=-18 persist=1",
                "survival-match number=2 side=2 life=130 ai=4 start=18 persist=1",
            ]
            actual = [line for line in game.stdout.splitlines() if line.startswith("survival-match ")]
            if actual != expected:
                raise ValueError(f"Unexpected scripted Survival observations: {actual}")
            if game.stdout.splitlines().count("survival-rules music=1 rounds=1") != len(expected):
                raise ValueError("Survival's music and round persistence flags were not visible to the fighter scripts.")

        root = Path(scratch) / "cooperative"
        prepare(root, cooperative=True)
        game = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                               "res://tests/SurvivalModeCheck.tscn", "--", "--ikemen-root", str(root),
                               "--survival-coop"], capture_output=True, text=True, timeout=40)
        print(game.stdout, end="")
        print(game.stderr, end="", file=sys.stderr)
        game.check_returncode()
        if "survival cooperative member on match 2 life=61" not in game.stdout.splitlines():
            raise ValueError("The second local member did not carry life to the next Survival Co-op match.")


if __name__ == "__main__":
    main()
