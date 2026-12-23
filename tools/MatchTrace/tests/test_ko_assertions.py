"""Compare KO hit reactions with the original flags asserted by a character."""
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
REFERENCE = ROOT / "tools/ikemen-reference"
MODULE = importlib.util.spec_from_file_location("ko_hit_cases", REFERENCE / "hits/cases.py")
CASES = importlib.util.module_from_spec(MODULE)
MODULE.loader.exec_module(CASES)

DOTNET = os.environ.get("DOTNET", "dotnet")
PROJECT = ROOT / "tools/MatchTrace/MatchTrace.csproj"
ASSEMBLY = os.environ.get("HIT_MATCH_TRACE_DLL")
REFERENCE_BUILD = os.environ.get("IKEMEN_REFERENCE_BUILD")


def prepare_ko(game, assertion, side=2, authored_fall=False):
    tape = CASES.prepare(game, "near")
    definition = game / CASES.FIGHTER
    states = definition.with_name("walker.cns")
    states.write_text(states.read_text().replace("life = 1000", "life = 20")
                      .replace("animtype = Light", "animtype = Back\nfall.animtype = Up")
                      .replace("ground.velocity = 0,0", "ground.velocity = -2,0"
                               + ("\nfall = 1" if authored_fall else "")))
    definition.write_text(definition.read_text().replace("st = walker.cns", "st = walker.cns\nst1 = ko.zss"))
    definition.with_name("ko.zss").write_text(f"""
[Statedef -4]
AssertSpecial {{ flag: GlobalNoKo }}
if TeamSide = {side} {{
    {assertion}
}}
ignoreHitPause if TeamSide = 2 && RoundState = 2 && MoveType = H && !var(59) {{
    PrintToConsole {{
        text: "[ko-hit] %d %d %.4f %.4f";
        params: HitFall, GetHitVar(animtype), GetHitVar(xvel), GetHitVar(yvel)
    }}
    var(59) := 1;
}}
""")
    return tape


def observations(result):
    return [line for line in result.stdout.splitlines() if line.startswith("[ko-hit] ")]


class KoAssertionTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        if ASSEMBLY is None:
            subprocess.run([DOTNET, "build", str(PROJECT), "--nologo"], check=True, capture_output=True)
        cls.cli = [DOTNET, ASSEMBLY or str(PROJECT.parent / "bin/Debug/net8.0/MatchTrace.dll")]

    def test_knockout_fall_and_velocity_assertions_are_independent(self):
        cases = [
            ("", 2, False, "1 4 3.8200 -6.0000"),
            ("AssertSpecial { flag: NoKoFall }", 2, False, "0 2 3.8200 -6.0000"),
            ("AssertSpecial { flag: NoKoVelocity }", 2, False, "1 4 2.0000 0.0000"),
            ("AssertSpecial { flag: NoKoFall; flag2: NoKoVelocity }", 2, False, "0 2 2.0000 0.0000"),
            ("AssertSpecial { flag: NoKoFall; flag2: NoKoVelocity }", 1, False, "1 4 3.8200 -6.0000"),
            ("AssertSpecial { flag: NoKoFall; flag2: NoKoVelocity }", 2, True, "1 4 2.0000 -0.0010"),
        ]
        for assertion, side, authored_fall, hit in cases:
            with self.subTest(assertion=assertion, side=side, authored_fall=authored_fall):
                with tempfile.TemporaryDirectory() as directory:
                    root = Path(directory)
                    game, tape = root / "game", root / "input.json"
                    tape.write_text(json.dumps(prepare_ko(game, assertion, side, authored_fall)) + "\n")
                    expected = ["[ko-hit] " + hit]
                    if REFERENCE_BUILD:
                        original = subprocess.run([sys.executable, REFERENCE / "reference.py", "record",
                            "--build", REFERENCE_BUILD, "--fixture", game, "--input", tape,
                            "--output", root / "original.json"], capture_output=True, text=True, timeout=40)
                        self.assertEqual(original.returncode, 0, original.stdout + original.stderr)
                        self.assertEqual(observations(original), expected)
                    candidate = subprocess.run([*self.cli, "--root", game, "--p1", CASES.FIGHTER, "--p2", CASES.FIGHTER,
                        "--stage", "stages/reference-flat.def", "--fight", "reference/fight.def",
                        "--config", "reference/config.ini", "--input", tape, "--output", root / "candidate.json"],
                        capture_output=True, text=True, timeout=40)
                    self.assertEqual(candidate.returncode, 0, candidate.stderr)
                    self.assertEqual(observations(candidate), expected)
