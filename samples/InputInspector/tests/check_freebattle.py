"""Run the original Quick Match menu through the native Godot desktop entry point."""
import argparse
from pathlib import Path
import subprocess
import sys
import tempfile

from check_watch_mode import SAMPLE, prepare as prepare_base


def prepare(root, victory_screen=False):
    prepare_base(root)
    motif = root / "reference/system.def"
    motif.write_text(motif.read_text().replace("menuwatch", "menuversus").replace("Viewing Hall", "VS Mode")
        .replace("menuversus.watch = CPU Match", "menuversus.freebattle = Quick Match")
        .replace(".watch.", ".freebattle.").replace("title.freebattle.text = VS Mode", "title.freebattle.text = Quick Match")
        .replace("time = 12", "time = 50"))
    if victory_screen:
        motif.write_text(motif.read_text() + """
[Victory Screen]
enabled = 1
cpu.enabled = 1
fadein.time = 4
fadeout.time = 4
time = 60
""")
    select = root / "reference/select.def"
    select.write_text(select.read_text().replace("hit-confirm/fighter.def", "hit-confirm/fighter.def, ai = 4"))
    character = root / "chars/hit-confirm/watch.zss"
    states = """[Statedef -2]
if GameMode = "freebattle" && RoundState >= 2 && Var(55) = 0 {
    Var(55) := 1;
    PrintToConsole { text: "quick-match side=%d level=%d home=%d start=%d"; params: TeamSide, AILevel, IsHomeTeam, Floor(Pos X) }
}
if GameMode = "freebattle" && RoundState = 2 && TeamSide = 1 && InputTime(F) = 1 {
    PrintToConsole { text: "quick-match controller moved the fighter" }
}
"""
    if victory_screen:
        states += """
ignoreHitPause if !IsHelper && GameMode = "freebattle" && RoundState = 2 && TeamSide = 2 {
    LifeSet { value: 10 }
}
"""
    character.write_text(states, encoding="utf-8")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--victory-screen", action="store_true")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-freebattle-") as scratch:
        for controller in (1, 2):
            root = Path(scratch) / str(controller)
            prepare(root, args.victory_screen)
            motif = root / "reference/system.def"
            motif.write_text(motif.read_text().replace("teammenu.itemname.freebattle.simul = Simul",
                "teammenu.itemname.freebattle.tag = Tag"), encoding="utf-8")
            flags = ["--controller-two"] if controller == 2 else []
            if args.victory_screen: flags.append("--expect-victory")
            result = subprocess.run([args.godot, "--headless", "--path", str(SAMPLE), "--fixed-fps", "60",
                "res://tests/FreeBattleCheck.tscn", "--", "--ikemen-root", str(root), *flags],
                capture_output=True, text=True, timeout=40)
            print(result.stdout, end="")
            print(result.stderr, end="", file=sys.stderr)
            result.check_returncode()
            observed = [line for line in result.stdout.splitlines() if line.startswith("quick-match ")]
            expected = ["quick-match side=1 level=0 home=0 start=-18", "quick-match side=2 level=4 home=1 start=18",
                "quick-match inactive controller sampled", "quick-match controller moved the fighter"]
            if observed != expected:
                raise ValueError(f"Unexpected observations for physical controller {controller}: {observed}")


if __name__ == "__main__":
    main()
