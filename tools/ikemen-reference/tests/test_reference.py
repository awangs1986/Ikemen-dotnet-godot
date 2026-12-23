"""Behavior tests for the documented reference-capture CLI."""

import json
import math
import os
import shutil
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest


CLI = Path(__file__).resolve().parents[1] / "reference.py"


class CompareTests(unittest.TestCase):
    def compare_numbers(self, before, after):
        template = '{"schema":1,"frames":[{"frame":0,"input":[0,0],"players":[{FIELD}]}]}'
        with tempfile.TemporaryDirectory() as directory:
            paths = []
            for name, field in (("go", before), ("port", after)):
                path = Path(directory) / (name + ".json")
                path.write_text(template.replace("FIELD", field))
                paths.append(path)
            return subprocess.run([sys.executable, CLI, "compare", *paths], text=True, capture_output=True)

    def test_boolean_and_floating_values_cannot_equal_a_discrete_integer(self):
        for candidate in ("true", "1.0"):
            with self.subTest(candidate=candidate):
                result = self.compare_numbers('"state":1', '"state":' + candidate)
                self.assertEqual(result.returncode, 1, result.stderr)
                change = json.loads(result.stdout)["first_state_difference"]
                self.assertEqual(change["field"], "players[0].state")
                self.assertEqual(type(change["reference"]), int)
                self.assertEqual(type(change["candidate"]), type(json.loads(candidate)))

    def test_player_floats_compare_as_binary32_in_both_serializations(self):
        short = '"position":[0.1,0,0],"facing":-1'
        expanded = '"position":[0.10000000149011612,0.0,0e5],"facing":-1.0'
        result = self.compare_numbers(short, expanded)
        self.assertEqual(result.returncode, 0, result.stdout + result.stderr)
        # The first number is just above the binary32 midpoint. Converting to
        # binary64 first would round it back to the midpoint before binary32.
        a = '"facing":1.000000059604644775390626'
        b = '"facing":1.00000011920928955078125'
        self.assertEqual(self.compare_numbers(a, b).returncode, 0)
        adjacent = self.compare_numbers('"facing":1', b)
        self.assertEqual(adjacent.returncode, 1)
        self.assertEqual(json.loads(adjacent.stdout)["first_state_difference"]["field"], "players[0].facing")

    def test_preserves_go_signed_zero_in_float_fields(self):
        for spelling in ("-0", "-0e0", "-0.0"):
            with self.subTest(spelling=spelling):
                before = '"position":[' + spelling + ',0,0]'
                result = self.compare_numbers(before, '"position":[0,0,0]')
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                change = json.loads(result.stdout)["first_state_difference"]
                self.assertEqual(change["field"], "players[0].position[0]")
                self.assertEqual(math.copysign(1, change["reference"]), -1)
                self.assertEqual(math.copysign(1, change["candidate"]), 1)
                self.assertEqual(self.compare_numbers(before, '"position":[-0.0,0,0]').returncode, 0)
        self.assertEqual(self.compare_numbers('"state":-0', '"state":0').returncode, 0)

    def test_rejects_nonfinite_or_overflowing_values_even_when_both_files_agree(self):
        for token in ("NaN", "Infinity", "-Infinity", "1e100", "-3.4028236e38"):
            with self.subTest(token=token):
                field = '"position":[0,' + token + ',0]'
                result = self.compare_numbers(field, field)
                self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                self.assertIn("frame 0", result.stderr)
                self.assertIn("players[0].position[1]", result.stderr)

    def test_subnormals_and_largest_finite_binary32(self):
        for first, second in (
            ("1e-45", "1.401298464324817070923729583289916131280e-45"),
            ("3.4028235e38", "340282346638528859811704183484516925440"),
            ("-1e-500", "-0"),
        ):
            with self.subTest(first=first):
                self.assertEqual(self.compare_numbers('"facing":' + first, '"facing":' + second).returncode, 0)
        self.assertEqual(self.compare_numbers('"facing":1e-45', '"facing":0').returncode, 1)

    def test_reports_input_and_simulation_divergences_separately(self):
        baseline = {
            "schema": 1,
            "frames": [
                {"frame": 0, "tick": 100, "input": [8, 0], "players": [{"state": 0}]},
                {"frame": 1, "tick": 101, "input": [8, 0], "players": [{"state": 20}]},
            ],
        }
        delayed = {
            "schema": 1,
            "frames": [
                {"frame": 0, "tick": 100, "input": [0, 0], "players": [{"state": 0}]},
                {"frame": 1, "tick": 101, "input": [8, 0], "players": [{"state": 0}]},
            ],
        }

        with tempfile.TemporaryDirectory() as directory:
            reference = Path(directory) / "reference.json"
            candidate = Path(directory) / "candidate.json"
            reference.write_text(json.dumps(baseline))
            candidate.write_text(json.dumps(delayed))
            result = subprocess.run(
                [sys.executable, CLI, "compare", reference, candidate],
                capture_output=True, text=True, check=False,
            )

        self.assertEqual(result.returncode, 1, result.stderr)
        self.assertEqual(json.loads(result.stdout), {
            "first_input_difference": {
                "frame": 0, "field": "input[0]", "reference": 8, "candidate": 0,
            },
            "first_state_difference": {
                "frame": 1, "field": "players[0].state", "reference": 20, "candidate": 0,
            },
        })

    def test_expected_tick_span_rejects_identically_incomplete_captures(self):
        with tempfile.TemporaryDirectory() as directory:
            candidate = Path(directory) / "capture.json"

            def compare_ticks(ticks):
                frames = [{"frame": i, "tick": tick, "input": [0, 0]} for i, tick in enumerate(ticks)]
                candidate.write_text(json.dumps({"schema": 1, "frames": frames}))
                return subprocess.run(
                    [sys.executable, CLI, "compare", candidate, candidate, "--require-tick-span", "7", "9"],
                    capture_output=True, text=True,
                )

            self.assertEqual(compare_ticks([7, 8, 9]).returncode, 0)
            for ticks, expected in (
                ([7, 9], "frame 1: expected tick 8, got 9"),
                ([7, 7, 8], "frame 1: expected tick 8, got 7"),
                ([8, 9], "frame 0: expected tick 7, got 8"),
                ([7, 8], "missing tick 9"),
                ([7, 8, 9, 10], "unexpected tick 10"),
                ([7, 8.0, 9], "frame 1: expected tick 8, got 8.0"),
                ([7, None, 9], "frame 1: expected tick 8, got None"),
            ):
                with self.subTest(ticks=ticks):
                    result = compare_ticks(ticks)
                    self.assertEqual(result.returncode, 2, result.stdout + result.stderr)
                    self.assertIn(expected, result.stderr)


class RecordingTests(unittest.TestCase):
    @unittest.skipUnless(os.getenv("IKEMEN_REFERENCE_BUILD"), "set IKEMEN_REFERENCE_BUILD to the built Go engine")
    def test_go_recording_preserves_negative_zero_from_a_real_character(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp)
            fixture = root / "fixture"
            shutil.copytree(CLI.parent / "fixture", fixture)
            with (fixture / "chars/reference-walker/walker.cns").open("a") as cns:
                # Put Z at a nonzero value before setting it again: the pinned
                # setPosZ uses numeric equality to skip unchanged coordinates.
                cns.write("""
[Statedef -2]
[State -2, prime Z]
type = PosSet
trigger1 = 1
z = 1
[State -2, underflow with the sign of facing]
type = PosSet
trigger1 = 1
z = 0.000000000000000000000000000001 * (facing * 0.000000000000000000000000000001)
[State -2, hold position]
type = PosFreeze
trigger1 = 1
value = 1
""")
            tape, trace = root / "input.json", root / "trace.json"
            tape.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": [[0, 0], [0, 0]]}))
            run = subprocess.run([sys.executable, CLI, "record", "--build", os.environ["IKEMEN_REFERENCE_BUILD"],
                                  "--fixture", fixture, "--input", tape, "--output", trace],
                                 capture_output=True, text=True, timeout=45)
            self.assertEqual(run.returncode, 0, run.stderr)
            for frame in json.loads(trace.read_text())["frames"]:
                zs = [player["position"][2] for player in frame["players"]]
                self.assertEqual(zs, [0, 0])
                self.assertEqual([math.copysign(1, z) for z in zs], [1, -1])

    @unittest.skipUnless(os.getenv("IKEMEN_REFERENCE_BUILD"), "set IKEMEN_REFERENCE_BUILD to the built Go engine")
    def test_same_tape_repeats_and_one_tick_delay_changes_walking(self):
        with tempfile.TemporaryDirectory() as directory:
            baseline, repeated, delayed = [Path(directory, name + ".json") for name in ("baseline", "repeated", "delayed")]
            for tape, output in (("walk", baseline), ("walk", repeated), ("walk-delayed", delayed)):
                result = subprocess.run([
                    sys.executable, CLI, "record", "--build", os.environ["IKEMEN_REFERENCE_BUILD"],
                    "--input", CLI.parent / "cases" / (tape + ".json"), "--output", output,
                ], check=False, capture_output=True, text=True, timeout=45)
                self.assertEqual(result.returncode, 0, result.stdout + result.stderr)

            self.assertEqual(baseline.read_bytes(), repeated.read_bytes())
            report = json.loads(baseline.read_text())
            frames = report["frames"]
            self.assertEqual(len(frames), 18)
            self.assertEqual([frame["input"] for frame in frames], [[0, 0]] * 6 + [[8, 0]] * 8 + [[0, 0]] * 4)
            first = frames[0]["players"]
            self.assertEqual([player["position"] for player in first], [[-60, 0, 0], [60, 0, 0]])
            self.assertEqual([player["facing"] for player in first], [1, -1])
            self.assertEqual(frames[5]["players"][0]["state"], 0)
            self.assertEqual(frames[6]["players"][0]["state"], 20)
            self.assertEqual(frames[-1]["players"][0]["state"], 0)
            self.assertGreater(frames[-1]["players"][0]["position"][0], first[0]["position"][0])
            self.assertTrue(all(frame["players"][1]["position"] == first[1]["position"] for frame in frames))

            result = subprocess.run(
                [sys.executable, CLI, "compare", baseline, delayed],
                capture_output=True, text=True, check=False,
            )
            self.assertEqual(result.returncode, 1, result.stderr)
            changes = json.loads(result.stdout)
            self.assertEqual(changes["first_input_difference"]["frame"], 6)
            self.assertEqual(changes["first_state_difference"]["frame"], 6)
            self.assertTrue(changes["first_state_difference"]["field"].startswith("players[0]."))


if __name__ == "__main__":
    unittest.main()
