"""Compare the default and -r motif's actual startup frames in a graphical Godot session."""
import argparse
import subprocess
import sys
import tempfile
from pathlib import Path

PROJECT = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(PROJECT))
from prepare_duel import prepare


def check(godot, root):
    game = root / "game"
    prepare(game)
    config = game / "save/config.ini"
    config.write_text(config.read_text().replace("Air =\n", "Air = stance.air\n"))
    air = game / "chars/hit-confirm/robot.air"
    air.write_text(air.read_text().replace("[Begin Action 0]", "[Begin Action 999]"))
    motif = game / "reference/system.def"
    alternate = game / "alternate"
    alternate.mkdir()
    (alternate / "system.def").write_text(motif.read_text().replace("fight = fight.def", "fight = reference/fight.def"))
    # The same two fighters use a common standing action supplied by their theme.
    # Only the selected image differs. The fight settings are shared by both themes.
    (game / "reference/stance.air").write_text("[Begin Action 0]\n0,0,0,0,-1\n")
    (alternate / "stance.air").write_text("[Begin Action 0]\n200,1,0,0,-1\n")

    def capture(folder, options):
        output = root / folder
        output.mkdir()
        args = [godot, "--path", str(PROJECT), "--resolution", "320x240", "--audio-driver", "Dummy",
                "--fixed-fps", "60", "--quit-after", "5", "--write-movie", str(output / "frame.png"), "--",
                "--ikemen-root", str(game), "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def",
                "-s", "robot-duel", "-ikemen-seed", "783", *options]
        run = subprocess.run(args, text=True, timeout=45, stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        if run.returncode:
            raise RuntimeError(run.stdout)
        return (output / "frame00000004.png").read_bytes()

    first = capture("default", [])
    selected = capture("selected", ["-r", "alternate/system.def"])
    if first == selected:
        raise SystemExit("Both rendered frames show the same standing sprites after selecting different motif AIR.")
    # Moving exactly the selected art into the default theme must recreate its pixels.
    (game / "reference/stance.air").write_bytes((alternate / "stance.air").read_bytes())
    if capture("control", []) != selected:
        raise SystemExit("The selected frame differs beyond its standing sprites.")
    print("PASS default motif, selected motif and same-art control through the desktop renderer")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as tmp:
        check(args.godot, Path(tmp))
