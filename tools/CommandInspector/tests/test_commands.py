"""Exercise the public inspector using actual Ikemen GO state-trigger observations."""
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest

TOOL = Path(__file__).resolve().parents[1]
REFERENCE = TOOL.parent / "ikemen-reference" / "commands"
sys.path.insert(0, str(REFERENCE))
from capture import CASES, COUNTERS, DEF, OPPOSING_CASES, prepare

EVIDENCE = json.loads((REFERENCE / "reference.json").read_bytes())
OPPOSING_EVIDENCE = json.loads((REFERENCE / "opposing-directions.json").read_bytes())


class CommandInspectorTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", str(TOOL / "CommandInspector.csproj"), "--nologo"], check=True)
        cls.cli = TOOL / "bin/Debug/net8.0/CommandInspector.dll"

    def inspect(self, game, frames, resolution=None):
        tape = {"frames": frames}
        if resolution is not None:
            tape["opposingDirections"] = resolution
        data = json.dumps(tape)
        run = subprocess.run(["dotnet", self.cli, game, str(DEF), "reference/config.ini"],
                             input=data, capture_output=True, text=True)
        self.assertEqual(run.returncode, 0, run.stderr)
        return json.loads(run.stdout)

    def test_walking_uses_relative_direction_and_independent_signed_counters(self):
        with tempfile.TemporaryDirectory() as temp:
            game = Path(temp) / "game"
            shutil.copytree(REFERENCE.parent / "fixture", game)
            bits = [[0, 0], [8, 8], [8, 4], [0, 4]]
            frames = [{"input": pair, "facing": [1, -1]} for pair in bits]
            result = self.inspect(game, frames)
            active = [[p["active"] for p in f["players"]] for f in result["frames"]]
            self.assertEqual(active, [[[], []], [["holdfwd"], []], [["holdfwd"], ["holdfwd"]], [[], ["holdfwd"]]])
            forward = result["counters"].index("F")
            self.assertEqual([[p["memory"][forward] for p in f["players"]] for f in result["frames"]],
                             [[-1, -1], [1, -2], [2, 1], [-1, 2]])

    def check_original(self, game, name):
        resolution = None
        if name in OPPOSING_CASES:
            resolution = int(name.rsplit("-", 1)[1])
            evidence, inputs = OPPOSING_EVIDENCE, OPPOSING_CASES[name]
        else:
            evidence, inputs = EVIDENCE, CASES["cases"][name]
        expected = evidence["cases"][name]["frames"]
        self.assertEqual([f["input"] for f in expected], inputs)
        # The original character processed the intro at neutral before capture.
        first_tick = expected[0]["tick"]
        stream = [{"input": [0, 0], "facing": [1, -1]} for _ in range(first_tick)]
        stream += [{"input": pair, "facing": frame["facing"]} for pair, frame in zip(inputs, expected)]
        result = self.inspect(game, stream, resolution)
        self.assertEqual(result["counters"], COUNTERS)
        actual = result["frames"][first_tick:]
        self.assertEqual(len(actual), len(expected))
        for i, (measured, upstream) in enumerate(zip(actual, expected)):
            for p in (0, 1):
                with self.subTest(case=name, frame=i, player=p + 1):
                    player = measured["players"][p]
                    self.assertEqual(player["active"], upstream["players"][p]["active"])
                    self.assertEqual(player["memory"], upstream["players"][p]["memory"])
                    if i:
                        self.assertEqual(player["previousMemory"], expected[i - 1]["players"][p]["memory"])

    def test_commands_visible_to_states_on_mirrored_motion(self):
        with tempfile.TemporaryDirectory() as tmp:
            game = Path(tmp) / "game"
            prepare(game, "mirror")
            self.check_original(game, "mirror")

    def test_boundary_chord_charge_missing_diagonal_and_reimport(self):
        for case in ("wrong-way-and-missing", "time-limit", "changed-limits", "held-chord-charge-repeat"):
            with self.subTest(case=case), tempfile.TemporaryDirectory() as tmp:
                game = Path(tmp) / "game"
                prepare(game, case)
                self.check_original(game, case)

    def test_reports_first_and_last_valid_frame_for_each_window(self):
        with tempfile.TemporaryDirectory() as tmp:
            game = Path(tmp) / "game"
            prepare(game, "mirror")
            result = self.inspect(game, [{"input": inp, "facing": [1, -1]} for inp in CASES["cases"]["mirror"]])
            for windows in result["intervals"]:
                self.assertEqual(windows["motion"], [{"first": 3, "last": 5}])
                # The fresh command buffer changes zero to -1 on its first neutral input.
                self.assertEqual(windows["release"], [{"first": 0, "last": 0}, {"first": 6, "last": 6}])
                self.assertEqual(windows["dash"], [])

    def test_invalid_required_symbol_identifies_original_file_and_line(self):
        with tempfile.TemporaryDirectory() as temp:
            game = Path(temp) / "game"
            prepare(game, "mirror")
            definition = game / DEF
            definition.write_text(definition.read_text().replace('[Info]', '[Info]\nikemenversion = 1.0'))
            path = game / DEF.parent / "walker.cmd"
            original = path.read_text()
            line = next(i for i, s in enumerate(original.splitlines(), 1) if s == "command = D, DF, F, a")
            path.write_text(original.replace("command = D, DF, F, a", "command = D, DF, @, a"))
            run = subprocess.run(["dotnet", self.cli, game, str(DEF), "reference/config.ini"],
                                 input='{"frames":[]}', capture_output=True, text=True)
            self.assertNotEqual(run.returncode, 0)
            self.assertIn(f"walker.cmd:{line}", run.stderr)
            self.assertIn('motion', run.stderr)


    def test_legacy_invalid_key_keeps_the_actual_compiled_steps_with_source_diagnostic(self):
        with tempfile.TemporaryDirectory() as tmp:
            game = Path(tmp) / "game"
            prepare(game, "legacy-invalid-symbol")
            self.check_original(game, "legacy-invalid-symbol")
            result = self.inspect(game, [])
            self.assertIn("walker.cmd", result["diagnostics"][0]["source"])
            self.assertEqual(result["diagnostics"][0]["name"], "motion")

    def test_bad_step_diagnostics_match_the_original_parser(self):
        edges = {
            "D,,F": "Empty command step found",
            ",D": "Unexpected '+' with no key",
            "D,>": "Invalid symbol '�' found",
            "D,>>F": "Duplicate '>' symbol found",
            "D,a+b|c": "Cannot use both '+' and '|' in the same command step",
            "D,@,a": "Invalid symbol '@' found",
        }
        with tempfile.TemporaryDirectory() as tmp:
            game = Path(tmp) / "game"
            prepare(game, "legacy-invalid-symbol")
            cmd = game / DEF.with_name("walker.cmd")
            original = cmd.read_text()
            marker = "command = D, DF, @, a"
            self.assertIn(marker, original)
            for expression, reason in edges.items():
                with self.subTest(expression=expression):
                    cmd.write_text(original.replace(marker, f"command = {expression}"))
                    hit = next(x for x in self.inspect(game, [])["diagnostics"] if x["name"] == "motion")
                    self.assertEqual(hit["message"], reason)
                    self.assertIn("walker.cmd", hit["source"])

    def test_absolute_inputs_follow_actual_fighters_after_swapping_sides(self):
        name = "switch-sides"
        self.assertEqual({tuple(f["facing"]) for f in EVIDENCE["cases"][name]["frames"]},
                         {(1, -1), (-1, 1)})
        with tempfile.TemporaryDirectory() as tmp:
            game = Path(tmp) / "game"
            prepare(game, name)
            self.check_original(game, name)

    def test_all_opposing_direction_modes_preserve_commands_and_counters_when_switching_sides(self):
        for name in OPPOSING_CASES:
            with self.subTest(mode=name), tempfile.TemporaryDirectory() as tmp:
                game = Path(tmp) / "game"
                evidence = OPPOSING_EVIDENCE["cases"][name]
                self.assertEqual(prepare(game, name), evidence["cmdSha256"])
                self.assertEqual(hashlib.sha256((game / "reference/config.ini").read_bytes()).hexdigest(),
                                 evidence["configSha256"])
                self.assertEqual({tuple(frame["facing"]) for frame in evidence["frames"]}, {(1, -1), (-1, 1)})
                self.check_original(game, name)


    def test_editing_the_installed_cmd_then_reimporting_changes_the_same_tape(self):
        with tempfile.TemporaryDirectory() as tmp:
            game = Path(tmp) / "game"
            prepare(game, "time-limit")
            original = game / DEF.parent / "walker.cmd"
            self.check_original(game, "time-limit")
            original.write_text(original.read_text().replace("time = 4\nbuffer.time = 3", "time = 5\nbuffer.time = 1"))
            self.check_original(game, "changed-limits")
