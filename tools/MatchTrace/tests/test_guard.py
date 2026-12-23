"""Original standing guard and actionable follow-up frames via the two-player CLI."""
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
GUARD = ROOT / "tools/ikemen-reference/guard"
DOTNET = os.environ.get("DOTNET", "dotnet")
PROJECT = ROOT / "tools/MatchTrace"
verifier = importlib.util.spec_from_file_location("guard_verify", GUARD / "verify.py")
verify = importlib.util.module_from_spec(verifier)
verifier.loader.exec_module(verify)
cases = verify.cases


class StandingGuardTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run([DOTNET, "build", PROJECT, "--nologo"], check=True, capture_output=True)
        cls.assembly = PROJECT / "bin/Debug/net8.0/MatchTrace.dll"

    def test_holding_back_routes_a_standing_strike_to_the_guard_state(self):
        with tempfile.TemporaryDirectory() as folder:
            base = Path(folder)
            tape = cases.prepare(base / "game", "guard")
            source, trace = base / "input.json", base / "trace.json"
            source.write_bytes((json.dumps(tape) + "\n").encode())
            run = subprocess.run([DOTNET, self.assembly, "--root", base / "game",
                                  "--p1", cases.FIGHTER, "--p2", cases.FIGHTER, "--stage", "stages/reference-flat.def",
                                  "--fight", "reference/fight.def", "--config", "reference/config.ini",
                                  "--input", source, "--output", trace], text=True, capture_output=True)
            self.assertEqual(0, run.returncode, run.stderr)
            rows = json.loads(trace.read_bytes())["frames"]
            self.assertEqual(150, rows[5]["players"][1]["state"])
            self.assertEqual(993, rows[6]["players"][1]["life"])

    def test_both_followups_and_reaction_clocks_match_real_matches(self):
        with tempfile.TemporaryDirectory() as folder:
            manifest = os.environ.get("IKEMEN_SOURCE_MANIFEST")
            verify.verify(DOTNET, self.assembly, Path(folder), source_manifest=Path(manifest) if manifest else None)
            if manifest:
                receipt = json.loads((Path(folder) / "timing.json").read_text())
                self.assertIsNone(receipt["source_commit"])
                self.assertEqual(receipt["source_manifest_sha256"], verify.hits.digest(Path(manifest)))
