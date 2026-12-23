"""Drive the same scene used for local play at two render speeds; all logic ticks must match Go."""
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

from test_match import DOTNET, FIGHTER, REF, ROOT, prepare, CASES

GODOT = os.environ.get("GODOT")
SAMPLE = ROOT / "samples/WalkingMatch"


@unittest.skipUnless(GODOT, "set GODOT to the Godot 4.7.2 .NET editor for scene verification")
class GodotMatchTests(unittest.TestCase):
    def test_scene_physics_frames_match_both_original_runs_at_both_render_rates(self):
        subprocess.run([DOTNET, "build", str(SAMPLE / "WalkingMatch.csproj")], check=True, capture_output=True)
        subprocess.run([GODOT, "--headless", "--path", str(SAMPLE), "--editor", "--import"],
                       timeout=60, check=True, capture_output=True)
        original = json.loads((REF / "matches/original.json").read_bytes())
        with tempfile.TemporaryDirectory() as directory:
            work = Path(directory)
            for name in ("walk", "opposed", "shared-rng"):
                if name == "walk":
                    path = REF / "fixture"
                    tape = REF / "cases/walk.json"
                    expected = json.loads((REF / "evidence/walk.json").read_bytes())["frames"]
                else:
                    path = work / name
                    prepare(path, name)
                    seed, inputs = CASES[name]
                    tape = work / (name + ".json")
                    tape.write_text(json.dumps({"schema": 1, "seed": seed, "inputs": inputs}))
                    expected = original[name]["trace"]["frames"]
                renders = []
                for fps in (30, 120):
                    with self.subTest(name=name, fps=fps):
                        out = work / f"{name}-{fps}.json"
                        run = subprocess.run([GODOT, "--headless", "--path", str(SAMPLE), "--fixed-fps", str(fps),
                            "--", "--root", str(path), "--input", str(tape), "--trace", str(out)],
                            text=True, capture_output=True, timeout=30)
                        self.assertEqual(run.returncode, 0, run.stderr)
                        self.assertNotIn("ERROR:", run.stderr)
                        self.assertEqual(expected, json.loads(out.read_bytes())["frames"])
                        renders.append(int(next(line.split()[1] for line in run.stdout.splitlines()
                                                if line.startswith("RENDER_FRAMES "))))
                self.assertLess(renders[0], renders[1])
