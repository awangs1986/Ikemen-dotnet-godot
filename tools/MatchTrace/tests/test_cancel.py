"""The authored confirmed-hit cancel through normal match input and the packaged Godot scene."""
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
SAMPLE = ROOT / "samples/WalkingMatch"
GODOT = os.environ.get("GODOT")
DOTNET = os.environ.get("DOTNET", "dotnet")
spec = importlib.util.spec_from_file_location("cancel_verify", ROOT / "tools/ikemen-reference/cancels/verify.py")
verify = importlib.util.module_from_spec(spec)
spec.loader.exec_module(verify)


class HitConfirmTests(unittest.TestCase):
    def test_shifted_windows_and_command_intervals_match_original_matches(self):
        project = ROOT / "tools/MatchTrace"
        subprocess.run([DOTNET, "build", project, "--nologo"], check=True, capture_output=True)
        with tempfile.TemporaryDirectory() as directory:
            verify.verify(DOTNET, project / "bin/Debug/net8.0/MatchTrace.dll", Path(directory))

    @unittest.skipUnless(GODOT, "set GODOT to the 4.7.2 .NET editor")
    def test_embedded_practice_accepts_a_buffered_quarter_circle(self):
        subprocess.run([DOTNET, "build", SAMPLE], check=True, capture_output=True)
        subprocess.run([GODOT, "--headless", "--path", SAMPLE, "--editor", "--import"], check=True, capture_output=True)
        with tempfile.TemporaryDirectory() as directory:
            work = Path(directory)
            tape, trace = work / "input.json", work / "trace.json"
            inputs = [[0, 0] for _ in range(35)]
            for tick, bits in ((3, 16), (6, 2), (7, 10), (8, 136)):
                inputs[tick][0] = bits
            tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": inputs}))
            play = subprocess.run([GODOT, "--headless", "--path", SAMPLE, "--fixed-fps", "60", "--",
                                   "--preset", "hit-confirm", "--input", tape, "--trace", trace, "--details", work / "detail.json"], text=True,
                                  capture_output=True, timeout=45)
            self.assertEqual(0, play.returncode, play.stderr)
            frames = json.loads(trace.read_bytes())["frames"]
            self.assertEqual(9, next(f["frame"] for f in frames if f["players"][0]["state"] == 220))
            self.assertEqual(887, frames[-1]["players"][1]["life"])
            data = json.loads((work / "detail.json").read_bytes())
            held = data[8]["player1"]["script_start"]
            self.assertEqual([200, 3, 1], [held["state"], held["state_time"], held["hit_pause_time"]])
            self.assertIn("qcf_x", held["completed_commands"])
            self.assertIn("qcf_x", data[9]["player1"]["script_start"]["commands"])
