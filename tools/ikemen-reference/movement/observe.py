"""Run the pinned reference recorder with additional end-of-tick movement observations."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from movement_cases import CASES, REFERENCE, prepare


def build(args):
    # Preserve the 08 hooks and add only reads of the already-completed engine frame.
    with tempfile.TemporaryDirectory() as tmp:
        tool = Path(tmp)
        for name in ("reference.py", "observer.patch"):
            shutil.copyfile(REFERENCE / name, tool / name)
        shim = (REFERENCE / "observer.go").read_text()
        fields = '''
    Velocity [3]float32 `json:"velocity"`
    Size     [4]float32 `json:"size_box"`
    Limits   [2]float32 `json:"screen_limits"`
    LocalScale float32  `json:"local_scale"`
    WalkForward bool    `json:"holdfwd"`
'''
        shim = shim.replace("type capturePlayer struct {", "type capturePlayer struct {" + fields)
        anchor = "Life: c.life, HitPauseTime: c.hitPauseTime,"
        data = '''
            Velocity: c.vel, Size: c.sizeToBox(), LocalScale: c.localscl,
            Limits: [2]float32{s.xmin / c.localscl, s.xmax / c.localscl},
            WalkForward: c.cmd[c.playerNo].GetState("holdfwd"),
'''
        assert shim.count(anchor) == 1
        (tool / "observer.go").write_text(shim.replace(anchor, anchor + data))
        subprocess.run([sys.executable, str(tool / "reference.py"), "build", "--archive", str(args.archive.resolve()),
                        "--go", str(args.go.resolve()), "--output", str(args.output.resolve())], check=True)


def capture(args):
    cases = {}
    with tempfile.TemporaryDirectory() as tmp:
        for name in CASES:
            folder = Path(tmp) / name
            folder.mkdir()
            game, tape, trace = folder / "game", folder / "tape.json", folder / "trace.json"
            prepare(game, tape, name)
            run = subprocess.run([sys.executable, str(REFERENCE / "reference.py"), "record",
                "--build", str(args.build.resolve()), "--fixture", str(game), "--input", str(tape),
                "--output", str(trace)], capture_output=True, text=True, timeout=45)
            if run.returncode:
                raise RuntimeError(f"{name}: {run.stdout[-1200:]}\n{run.stderr[-1800:]}")
            cases[name] = json.loads(trace.read_bytes())
    # A compact row per tick keeps the raw positions and frame boundaries inspectable.
    with args.output.open("w") as file:
        for name, trace in cases.items():
            file.write(json.dumps({"case": name, "seed": trace["seed"], "provenance": trace["provenance"]}) + "\n")
            for row in trace["frames"]:
                file.write(json.dumps({"case": name, **row}, separators=(",", ":")) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    compiler = commands.add_parser("build")
    compiler.add_argument("--archive", type=Path, required=True)
    compiler.add_argument("--go", type=Path, required=True)
    collector = commands.add_parser("capture")
    collector.add_argument("--build", type=Path, required=True)
    for p in (compiler, collector):
        p.add_argument("--output", type=Path, required=True)
    options = parser.parse_args()
    (build if options.action == "build" else capture)(options)
