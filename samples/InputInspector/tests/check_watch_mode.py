"""Exercise the CPU Match menu and observe selected fighters, AI levels and settlement."""

import argparse
from pathlib import Path
import subprocess
import sys
import tempfile


SAMPLE = Path(__file__).resolve().parents[1]


def prepare(root, title_fade=0, select_while_fading=False, team_mode=None):
    subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(root)], check=True, timeout=30)
    motif = root / "reference/system.def"
    if title_fade:
        motif.write_text(motif.read_text().replace("fadeout.time = 0", f"fadeout.time = {title_fade}", 1), encoding="utf-8")
    select_fade = 120 if select_while_fading else 0
    palette_mode = 3 if select_while_fading else 0
    team_item = team_mode or "simul"
    with motif.open("a", encoding="utf-8") as stream:
        stream.write(f"""
[Title Info]
menu.done.key = a
menu.itemname.menuwatch = Viewing Hall
menu.itemname.menuwatch.watch = CPU Match
menu.itemname.menuwatch.replay = Replay
menu.itemname.menuwatch.back = Back

[Select Info]
rows = 1
columns = 2
p1.cursor.startcell = 0,0
p2.cursor.startcell = 0,1
teammenu.itemname.watch.single = Single
teammenu.itemname.watch.{team_item} = {team_item.title()}
p1.teammenu.done.key = a
p2.teammenu.done.key = b
paletteselect = {palette_mode}
p1.palmenu.done.key = b
stage.randomselect = 0
fadein.time = {select_fade}
fadeout.time = 0
title.watch.text = Viewing Hall

[VS Screen]
time = 12
fadein.time = 0
fadeout.time = 0
orderselect.enabled = {int(team_mode is not None)}
p1.key = a
p3.key = b
p2.key = a
p4.key = b

[Demo Mode]
enabled = 0
""")
    (root / "reference/select.def").write_text("""[Characters]
hit-confirm/robot.def, ai = 3
hit-confirm/fighter.def
[ExtraStages]
stages/robot-duel.def
stages/hit-confirm.def
""", encoding="utf-8")
    config = root / "save/config.ini"
    options = "Time = 1\nDifficulty = 6\nMatch.Wins = 1\nMatch.MaxDrawGames = 0"
    if team_mode:
        options += "\nTeam.Duplicates = 0\nTag.Match.Wins = 1\nSimul.Match.Wins = 1"
    config.write_text(config.read_text().replace("Time = 99", options), encoding="utf-8")
    fighters = root / "chars/hit-confirm"
    for name in ("robot", "fighter"):
        definition = fighters / (name + ".def")
        definition.write_text(definition.read_text().replace("[Files]\n", "[Files]\nst5 = watch.zss\n"), encoding="utf-8")
    log = ('text: "watch-match slot=%d size=%d level=%d"; params: PlayerNo, TeamSize, AILevel'
           if team_mode else 'text: "watch-match side=%d level=%d start=%d"; params: TeamSide, AILevel, Floor(Pos X)')
    (fighters / "watch.zss").write_text(f"""[Statedef -2]
if GameMode = "watch" && RoundState >= 2 && Var(55) = 0 {{
    Var(55) := 1;
    PrintToConsole {{ {log} }}
}}
""", encoding="utf-8")


def run_check(godot, root, expected, *flags):
    game = subprocess.run([godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                           "res://tests/WatchModeCheck.tscn", "--", "--ikemen-root", str(root), *flags],
                          capture_output=True, text=True, timeout=45)
    print(game.stdout, end="")
    print(game.stderr, end="", file=sys.stderr)
    game.check_returncode()
    actual = [line for line in game.stdout.splitlines() if line.startswith("watch-match ")]
    if sorted(actual) != sorted(expected):
        raise ValueError(f"Unexpected scripted Watch observations: {actual}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-watch-mode-") as scratch:
        cases = ((1, 0, True, False, False), (2, 0, True, True, False), (2, 1, True, True, False),
                 (2, 2, True, False, False), (2, 4, True, False, False), (2, 0, False, False, False),
                 (1, 0, True, False, True))
        for controller, fade, held, carried, select_while_fading in cases:
            root = Path(scratch) / f"p{controller}-fade{fade}-held{held}-selectfade{select_while_fading}"
            prepare(root, title_fade=fade, select_while_fading=select_while_fading)
            extra = ["--watch-held-entry"] if held else ["--watch-short-entry"]
            if controller == 2:
                extra.append("--watch-player2")
            if carried:
                extra.append("--watch-expect-carried-confirm")
            if select_while_fading:
                extra.append("--watch-select-while-fading")
            print(f"Watch entry from controller {controller}, title fade {fade}, held {held}, carried {carried}, "
                  f"select while fading {select_while_fading}", flush=True)
            expected = ["watch-match side=1 level=3 start=-18", "watch-match side=2 level=6 start=18"]
            run_check(args.godot, root, expected, *extra)
        for team_mode in ("simul", "tag"):
            root = Path(scratch) / team_mode
            prepare(root, team_mode=team_mode)
            print(f"CPU Match {team_mode} on both sides", flush=True)
            expected = [f"watch-match slot={slot} size=2 level={level}" for slot, level in enumerate((3, 6, 6, 3), 1)]
            run_check(args.godot, root, expected, "--watch-teams")


if __name__ == "__main__":
    main()
