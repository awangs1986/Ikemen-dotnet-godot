"""Walk Team Co-op through the roster and exercise independent human slots in battle."""
import argparse
from pathlib import Path
import subprocess
import tempfile

from check_arcade_flow import prepare


SAMPLE = Path(__file__).resolve().parents[1]


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-cooperative-arcade-") as folder:
        game = Path(folder) / "game"
        prepare(game, loss=False)
        motif = game / "reference/system.def"
        definition = motif.read_text()
        definition = definition.replace("menu.itemname.camp.arcade = Solo", "menu.itemname.camp.teamcoop = Team Co-op\nmenu.itemname.camp.arcade = Solo")
        definition = definition.replace("title.arcade.text = Field Trials", """title.teamcoop.text = Cooperative Trials
coopqueue = 1
paletteselect = 0
teammenu.itemname.teamcoop.single = Single
teammenu.itemname.teamcoop.simul = Simul
teammenu.itemname.teamcoop.tag = Tag
p1.teammenu.done.key = a
p2.teammenu.done.key = a
fadein.time = 0
fadeout.time = 0""")
        motif.write_text(definition, encoding="utf-8")
        config = game / "save/config.ini"
        controls = "\n[Keys_P3]\na = b\n[Keys_P4]\na = v\n"
        config.write_text(config.read_text().replace("Team.Duplicates = false", "Team.Duplicates = true") + controls,
                          encoding="utf-8")
        roster = game / "reference/select.def"
        roster.write_text(roster.read_text().replace("time=1", "time=12"), encoding="utf-8")
        moves = game / "chars/hit-confirm/moves.cns"
        moves.write_text(moves.read_text().replace("damage = 3000,0", "damage = 0,0"), encoding="utf-8")
        rules = """
if GameMode = "teamcoop" && TeamSide = 1 && RoundState = 2 && Var(52) = 0 {
    Var(52) := 1;
    ForceFeedback { time: 2; lo: 2048; hi: 1024 }
}
if GameMode = "teamcoop" && TeamSide = 1 && RoundState = 2 && Command = "tap_a" && Var(53) = 0 {
    Var(53) := 1;
    PrintToConsole { text: "cooperative slot %d received A"; params: PlayerNo }
}
"""
        script = game / "chars/hit-confirm/arcade-mode.zss"
        script.write_text(script.read_text().replace("[StateDef 5500", rules + "[StateDef 5500", 1), encoding="utf-8")
        for players in (2, 4):
            flags = ["--four-cooperative-players"] if players == 4 else []
            run = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                                  "res://tests/CooperativeArcadeCheck.tscn", "--", "--ikemen-root", str(game),
                                  "-ikemen-seed", "783", *flags], capture_output=True, text=True, timeout=35)
            print(run.stdout, end="")
            print(run.stderr, end="")
            run.check_returncode()
            actual = [line for line in run.stdout.splitlines()
                      if line.startswith("cooperative slot ") or line.endswith(" takes control")]
            expected = []
            for controller in range(1, players + 1):
                expected.extend((f"P{controller} takes control", f"cooperative slot {2 * controller - 1} received A"))
            if actual != expected:
                raise AssertionError(f"Independent Simul attack input: expected {expected}, got {actual}")


if __name__ == "__main__":
    main()
