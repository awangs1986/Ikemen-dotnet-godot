"""Public state stepping and compilation through the same CLI used by character authors."""

import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[3]
TOOL = ROOT / "tools/StateInspector"
REFERENCE = ROOT / "tools/ikemen-reference"
DEFINITION = "chars/reference-walker/reference-walker.def"
sys.path.insert(0, str(REFERENCE / "states"))
from cases import prepare
sys.path.insert(0, str(REFERENCE))
from package_cases import prepare as prepare_package_order


class StateInspectorTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.dotnet = os.getenv("DOTNET", "dotnet")
        build = subprocess.run([cls.dotnet, "build", str(TOOL / "StateInspector.csproj")],
                               capture_output=True, text=True)
        if build.returncode:
            raise RuntimeError(build.stdout + build.stderr)

    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        shutil.copytree(REFERENCE / "fixture", self.root / "game")

    def inspect(self, inputs, game=None):
        tape = self.root / "ticks.json"
        tape.write_text(json.dumps(inputs))
        return subprocess.run([self.dotnet, str(TOOL / "bin/Debug/net8.0/StateInspector.dll"),
                               "--root", str(game or self.root / "game"), "--def", DEFINITION,
                               "--config", "reference/config.ini", "--input", str(tape)],
                              capture_output=True, text=True)

    def test_normal_state_trace_matches_original_match(self):
        original = json.loads((REFERENCE / "evidence/walk.json").read_text())["frames"]
        start = original[0]["tick"]
        ticks = [{"input": 0, "facing": 1, "roundState": 1} for _ in range(start)]
        ticks += [{"input": f["input"][0], "facing": 1, "roundState": f["round_state"]} for f in original]
        result = self.inspect(ticks)
        self.assertEqual(0, result.returncode, result.stderr)
        rows = json.loads(result.stdout)["frames"][start:]
        self.assertEqual(len(original), len(rows))
        for expected, got in zip(original, rows):
            actor = expected["players"][0]
            self.assertEqual([actor[k] for k in ("state", "state_time", "action", "air_element",
                                                 "air_element_time", "draw_element")],
                             [got[k] for k in ("state", "time", "action", "airElement",
                                                "elementTime", "drawElement")], expected["frame"])
        applied = rows[6]["executions"]
        self.assertTrue(any(c["controller"] == "velset" and c["sourceLine"] > 0
                            and c["source"].endswith("walker.cns") for c in applied))

    def test_controlled_cns_changes_match_live_go_and_trace_the_firing_group(self):
        expected = json.loads((REFERENCE / "states/expected.json").read_text())
        results = {}
        for name, case in expected.items():
            with self.subTest(case=name):
                game = self.root / name
                prepare(game, name)
                if name == "ordered":
                    state = game / "chars/reference-walker/walker.cns"
                    state.write_text(state.read_text().replace("Time >= 2", "StateTime >= 2"))
                ticks = [{"input": 0, "roundState": value, "facing": 1} for value in case["preroll"]]
                ticks += [{"input": f["input"], "roundState": f["roundState"], "facing": 1} for f in case["frames"]]
                result = self.inspect(ticks, game)
                self.assertEqual(result.returncode, 0, result.stderr)
                frames = json.loads(result.stdout)["frames"][len(case["preroll"]):]
                for index, (got, original) in enumerate(zip(frames, case["frames"], strict=True)):
                    fields = {k: v for k, v in original.items() if k not in ("input", "roundState")}
                    self.assertEqual({k: got[k] for k in fields}, fields, (name, index))
                results[name] = frames
        if len(results) != len(expected):
            return
        self.assertEqual(results["speed"][6]["velocityX"], 4.25)
        self.assertEqual(results["script-walk"][6]["state"], 20)
        self.assertEqual(results["script-gate"][6]["state"], 0)
        self.assertTrue(any(c["controller"] == "changestate" and c["scriptState"] == -1
                            for c in results["script-walk"][6]["executions"]))
        applied = [c for c in results["ordered"][1]["executions"] if c["scriptState"] == 207]
        self.assertEqual([c["controller"] for c in applied], ["ctrlset", "velset", "changeanim"])
        lines = (self.root / "ordered" / "chars/reference-walker/walker.cns").read_text().splitlines()
        self.assertEqual([lines[i-1].split("=")[0].strip() for i in applied[1]["triggerLines"]],
                         ["triggerall", "triggerall", "trigger2", "trigger2"])

    def test_legacy_cns_state_header_consumes_only_the_number_token(self):
        path = self.root / "game/chars/reference-walker/walker.cns"
        original = path.read_text()
        self.assertIn("[Statedef 20]", original)
        for header in ("[Statedef 20 legacy-label]", "[Statedef + 20]"):
            with self.subTest(header=header):
                path.write_text(original.replace("[Statedef 20]", header))
                ticks = ([{"input": 0, "roundState": 1, "facing": 1}] * 8
                         + [{"input": 8, "roundState": 2, "facing": 1}] * 10)
                result = self.inspect(ticks)
                self.assertEqual(result.returncode, 0, result.stderr)
                frames = json.loads(result.stdout)["frames"]
                self.assertTrue(any(f["state"] == 20 and f["action"] == 20 for f in frames))

    def test_unknown_controller_or_expression_names_its_origin(self):
        path = self.root / "game/chars/reference-walker/walker.cns"
        source = path.read_text()
        for old, new, controller, field, expression in (
            ("type = VelSet", "type = UnknownProbeController", "unknownprobecontroller", "type", "unknownprobecontroller"),
            ("trigger1 = 1", "trigger1 = UnknownProbeValue < 40", "velset", "trigger1", "UnknownProbeValue < 40"),
        ):
            with self.subTest(controller=controller):
                self.assertEqual(source.count(old), 1)
                changed = source.replace(old, new, 1)
                path.write_text(changed)
                result = self.inspect([])
                self.assertEqual(result.returncode, 1, result.stdout + result.stderr)
                error = json.loads(result.stderr)
                self.assertEqual(error["source"], "chars/reference-walker/walker.cns")
                self.assertEqual(error["sourceLine"], changed.splitlines().index(new) + 1)
                self.assertEqual([error[k] for k in ("state","controller","field","expression")],
                                 [20, controller, field, expression])
                self.assertEqual(result.stdout, "")

    def test_manifest_state_order_selects_the_actual_go_walking_definition(self):
        comparisons = json.loads((REFERENCE / "evidence/package-loads.json").read_text())["cases"]
        original = json.loads((REFERENCE / "evidence/walk.json").read_text())["frames"]
        ticks = [{"input": 0, "roundState": 1, "facing": 1} for _ in range(original[0]["tick"])]
        ticks += [{"input": f["input"][0], "roundState": f["round_state"], "facing": 1} for f in original[:8]]
        for name, source in (("base-state-first", "walker.cns"), ("alternate-state-first", "alternate.cns")):
            with self.subTest(order=name):
                game = self.root / name
                shutil.copytree(REFERENCE / "fixture", game)
                prepare_package_order(game, name)
                result = self.inspect(ticks, game)
                self.assertEqual(result.returncode, 0, result.stderr)
                frames = json.loads(result.stdout)["frames"]
                # The reference uses physics N, with no push contact in these eight frames.
                x = original[0]["players"][0]["position"][0] + sum(f["velocityX"] for f in frames)
                self.assertEqual(x, comparisons[name]["player1AtFrame7"]["x"])
                self.assertEqual(frames[-1]["executions"][-1]["source"], "chars/reference-walker/" + source)


if __name__ == "__main__":
    unittest.main()
