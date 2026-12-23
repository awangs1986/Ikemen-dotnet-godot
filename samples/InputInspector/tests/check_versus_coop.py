"""Drive the native Versus Co-op title entry and local controllers."""
import argparse
import json
from pathlib import Path
import re
import subprocess
import tempfile
from zipfile import ZipFile

from check_arcade_flow import prepare


SAMPLE = Path(__file__).resolve().parents[1]


def prepare_versus_coop(game, players, concurrent, release=None):
    prepare(game, loss=False)
    motif = game / "reference/system.def"
    definition = motif.read_text().replace("menu.itemname.camp", "menu.itemname.menuversus")
    definition = definition.replace("menu.itemname.menuversus = Camp", "menu.itemname.menuversus = VS Mode")
    definition = definition.replace("menu.itemname.menuversus.arcade = Solo", """menu.itemname.menuversus.versus = Duel
menu.itemname.menuversus.versuscoop = Versus Co-op
menu.itemname.menuversus.watch = Watch""")
    definition = definition.replace("title.arcade.text = Field Trials", f"""title.versuscoop.text = Cooperative Duel
coopqueue = {int(not concurrent)}
paletteselect = 1
p1.cursor.startcell = 0,0
p2.cursor.startcell = 0,2
p3.cursor.startcell = 1,0
p4.cursor.startcell = 1,1
teammenu.itemname.versuscoop.single = Single
teammenu.itemname.versuscoop.simul = Simul
teammenu.itemname.versuscoop.tag = Tag
teammenu.itemname.versuscoop.turns = Turns
p1.teammenu.done.key = a
p2.teammenu.done.key = a
fadein.time = 0
fadeout.time = 0""")
    definition = definition.replace("done.key = b", """done.key = b
orderselect.enabled = 1
time = 300""")
    definition += """
[Victory Screen]
enabled = 1
cpu.enabled = 1
time = 600
fadein.time = 0
fadeout.time = 0
cancel.key = b
"""
    motif.write_text(definition, encoding="utf-8")
    config = game / "save/config.ini"
    settings = re.sub(r"(?mi)^Players\s*=.*$", f"Players = {players}", config.read_text())
    if f"Players = {players}" not in settings:
        settings += f"\n[Config]\nPlayers = {players}\n"
    settings = settings.replace("EscOpensMenu = 0", "EscOpensMenu = 1", 1)
    settings = settings.replace("Time = 2", "Time = 10", 1)
    settings = settings.replace("Match.Wins = 2", "Match.Wins = 1\nSimul.Match.Wins = 1", 1)
    settings += "\n[Keys_P3]\na = b\n[Keys_P4]\na = v\nb = p\nright = z\ndown = x\n"
    if release is not None:
        settings = settings.replace("Cmd =", "Cmd = data/common.cmd")
        settings = settings.replace("Const =", "Const = data/common.const").replace("States =", "States = data/tag.zss")
        settings = settings.replace("Fx =", "Fx = data/gofx/gofx.def")
        settings = settings.replace("Simul.Match.Wins = 1", "Simul.Match.Wins = 1\nTag.Match.Wins = 1")
        with ZipFile(release) as archive:
            for name in ("data/common.cmd", "data/common.const", "data/tag.zss",
                         "data/gofx/gofx.def", "data/gofx/gofx.air", "data/gofx/gofx.sff", "data/gofx/gofx.snd",
                         "font/default-3x5.def", "font/default-3x5.sff"):
                archive.extract(name, game)
    config.write_text(settings, encoding="utf-8")

    moves = game / "chars/hit-confirm/moves.cns"
    moves.write_text(moves.read_text().replace("damage = 3000,0", "damage = 0,0"), encoding="utf-8")
    script = game / "chars/hit-confirm/arcade-mode.zss"
    probes = """
if GameMode = "versuscoop" && TeamSide = 2 && RoundState = 2 && Var(51) = 0 {
    Var(51) := 1;
    LifeSet { value: LifeMax / 2 }
}
if GameMode = "versuscoop" && RoundState = 2 && Var(52) = 0 {
    Var(52) := 1;
    ForceFeedback { time: 2; lo: 2048; hi: 1024 }
}
if GameMode = "versuscoop" && RoundState = 2 && Command = "tap_a" && Var(53) = 0 {
    Var(53) := 1;
    PrintToConsole { text: "versus co-op slot %d received A"; params: PlayerNo }
}
"""
    script.write_text(script.read_text().replace("[StateDef 5500", probes + "[StateDef 5500", 1), encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--release", type=Path, help="Ikemen GO Windows release ZIP for the mixed Simul/Tag run")
    args = parser.parse_args()
    scenarios = [("hidden", 3, ["--versus-coop-hidden"]), ("queued", 4, []),
                 ("concurrent", 4, ["--versus-coop-concurrent"])]
    if args.release is not None:
        scenarios.append(("mixed-tag", 4, ["--versus-coop-mixed-tag"]))
    with tempfile.TemporaryDirectory(prefix="ikemen-versus-coop-") as folder:
        for name, players, flags in scenarios:
            game = Path(folder) / name
            prepare_versus_coop(game, players, name == "concurrent", args.release if name == "mixed-tag" else None)
            run = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                                  "res://tests/VersusCoopCheck.tscn", "--", "--ikemen-root", str(game), *flags],
                                 capture_output=True, text=True, timeout=35)
            print(run.stdout, end="")
            print(run.stderr, end="")
            run.check_returncode()
            stats = game / "save/stats.json"
            if players < 4:
                if stats.exists():
                    raise AssertionError("A hidden Versus Co-op entry must not settle a match")
                continue
            # The queued fixture returns to selection and boots once more with the same save.
            # Neither the pause nor reopening a selector is another completed match.
            for attempt in range(1, 3 if name == "queued" else 2):
                if attempt > 1:
                    replay = subprocess.run(run.args, capture_output=True, text=True, timeout=35)
                    replay.check_returncode()
                seconds = (20 if name == "mixed-tag" else 10) * attempt
                expected_mode = {"playtime": seconds, "clear": attempt, "clearcount": {"grove": attempt}}
                saved = json.loads(stats.read_text(encoding="utf-8")) if stats.exists() else None
                if saved != {"playtime": seconds, "modes": {"versuscoop": expected_mode}}:
                    raise AssertionError(f"{name} settlement #{attempt}: {saved}")
            actual = [line for line in run.stdout.splitlines()
                      if line.startswith("versus co-op slot ") or line.endswith(" takes control")]
            expected = []
            for player in ((2, 4, 3, 1) if name == "mixed-tag" else (4, 3, 2, 1)):
                expected.extend((f"P{player} takes control", f"versus co-op slot {player} received A"))
            if actual != expected:
                raise AssertionError(f"{name}: expected {expected}, got {actual}")


if __name__ == "__main__":
    main()
