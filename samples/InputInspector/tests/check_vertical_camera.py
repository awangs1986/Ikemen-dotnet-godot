"""Check 2D layers and a grounded fighter during vertical scroll in desktop quick match."""

import argparse
import json
import os
from pathlib import Path
import subprocess
import tempfile

from check_arcade_flow import SAMPLE
from check_offset import prepare as prepare_markers
from check_selection_graphics import archive, solid


def prepare(game):
    tape = prepare_markers(game)
    stage = game / "stages/robot-duel.def"
    stage.write_text(stage.read_text().replace("[Camera]", """[Camera]
boundhigh = -12
verticalfollow = 1""", 1) + """
[BG fixed marker]
type = normal
spriteno = 1, 0
start = -140, 70
delta = 0, 0

[BG scrolling marker]
type = normal
spriteno = 2, 0
start = -110, 70
delta = 0, 0.5

[BG scripted marker]
type = normal
spriteno = 3, 0
start = -80, 70
delta = 0, 0
id = 2000
""")
    stage.with_name("offset-stage.sff").write_bytes(archive([
        solid(0, 0, 1, 1, (17, 31, 49)),
        solid(1, 0, 9, 5, (39, 213, 93)),
        solid(2, 0, 9, 5, (211, 91, 33)),
        solid(3, 0, 9, 5, (61, 169, 239)),
    ]))
    (game / "chars/hit-confirm/offset.zss").write_text("""[StateDef -3]
if RoundState = 2 {
    var(55) := var(55) + 1;
    if var(55) = 1 {
        ChangeAnim { value: 990; }
    }
    if TeamSide = 1 && var(55) >= 8 {
        ModifyStageBG { id: 2000; delta.y: 0.5; }
        PosSet { y: -48; }
    }
}
""")
    tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * 70}) + "\n")
    return tape


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path, required=True)
    args = parser.parse_args()
    args.evidence.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="fight-vertical-camera-") as temporary:
        game = Path(temporary)
        tape = prepare(game)
        result = subprocess.run([args.godot, "--path", SAMPLE, "--fixed-fps", "60", "--audio-driver", "Dummy",
                                 "res://tests/FightStageCheck.tscn", "--", "--ikemen-root", game,
                                 "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def",
                                 "-s", "stages/robot-duel.def", "-p1.ai", "0", "-p2.ai", "0",
                                 "-width", "320", "-height", "240", "-ikemen-input", tape,
                                 "--vertical-camera-check", args.evidence.resolve()],
                                capture_output=True, text=True, timeout=40)
        print(result.stdout, end="")
        if result.returncode or "PASS vertical camera moves fighters" not in result.stdout:
            raise SystemExit(result.stderr or "The rendered camera checks did not finish.")


if __name__ == "__main__":
    main()
