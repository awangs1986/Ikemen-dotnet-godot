"""Round-trip the public recorder and player in separate .NET processes."""

import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


ROOT = Path(__file__).resolve().parents[3]
PROJECT = ROOT / "tools/MatchTrace/MatchTrace.csproj"
CLI = PROJECT.parent / "bin/Release/net8.0/MatchTrace.dll"
FIGHTER = "chars/reference-walker/reference-walker.def"
SETUP = ("--p1", FIGHTER, "--p2", FIGHTER, "--stage", "stages/reference-flat.def",
         "--fight", "reference/fight.def", "--config", "reference/config.ini")


class MatchReplayTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", str(PROJECT), "-c", "Release", "--nologo"],
                       check=True, capture_output=True)

    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.directory = Path(self.temp.name)
        self.game = self.directory / "game"
        shutil.copytree(ROOT / "tools/ikemen-reference/fixture", self.game)
        self.tape = self.directory / "device-input.json"
        self.inputs = [[0, 0], [0, 0], [8, 20], [8, 4], [0, 0], [0, 0]]
        self.tape.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": self.inputs}))
        self.replay = self.directory / "saved.replay.json"

    def invoke(self, *args):
        return subprocess.run(["dotnet", str(CLI), "--root", str(self.game), *map(str, args)],
                              capture_output=True, text=True)

    def record(self, *options):
        result = self.invoke(*SETUP, "--input", self.tape, "--record", self.replay,
                             "--output", self.directory / "live.json", "--details", self.directory / "live-details.json",
                             *options)
        self.assertEqual(result.returncode, 0, result.stderr)

    def test_another_process_replays_the_recording_after_moving_the_entire_game(self):
        self.record()
        saved = json.loads(self.replay.read_bytes())
        self.assertEqual(saved["inputs"], self.inputs)
        self.assertNotIn("frames", saved)
        self.assertNotIn(str(self.game), self.replay.read_text())
        destination = self.directory / "relocated-game"
        self.game.rename(destination)
        self.game = destination
        result = self.invoke("--replay", self.replay, "--output", self.directory / "played.json",
                             "--details", self.directory / "played-details.json")
        self.assertEqual(result.returncode, 0, result.stderr)
        for suffix in (".json", "-details.json"):
            self.assertEqual((self.directory / ("live" + suffix)).read_bytes(),
                             (self.directory / ("played" + suffix)).read_bytes())

    def test_relative_game_root_is_anchored_to_the_invocation_directory(self):
        def run(root, *options):
            return subprocess.run(["dotnet", str(CLI), "--root", root, *map(str, options)],
                                  cwd=self.directory, capture_output=True, text=True)

        recorded = run(self.game.name, *SETUP, "--input", self.tape.name, "--record", self.replay.name,
                       "--output", "relative-live.json", "--details", "relative-live-details.json")
        self.assertEqual(recorded.returncode, 0, recorded.stderr)
        next_root = self.directory / "moved-game"
        self.game.rename(next_root)
        played = run(next_root.name, "--replay", self.replay.name,
                     "--output", "relative-played.json", "--details", "relative-played-details.json")
        self.assertEqual(played.returncode, 0, played.stderr)
        for suffix in (".json", "-details.json"):
            self.assertEqual((self.directory / f"relative-live{suffix}").read_bytes(),
                             (self.directory / f"relative-played{suffix}").read_bytes())

    def test_changed_content_is_identified_before_an_existing_trace_is_replaced(self):
        self.record()
        output = self.directory / "earlier-trace.json"
        output.write_bytes(b"previous successful run")
        for name in ("chars/reference-walker/walker.cns", "stages/reference-flat.def", "reference/config.ini"):
            with self.subTest(name=name):
                path = self.game / name
                original = path.read_bytes()
                path.write_bytes(original + b"\n; local modification\n")
                try:
                    failed = self.invoke("--replay", self.replay, "--output", output)
                    self.assertNotEqual(failed.returncode, 0)
                    self.assertIn(name, failed.stderr)
                    self.assertIn(hashlib.sha256(original).hexdigest(), failed.stderr)
                    self.assertEqual(output.read_bytes(), b"previous successful run")
                finally:
                    path.write_bytes(original)

    def test_active_mode_is_recorded_and_equivalent_names_replay(self):
        self.record("--game-mode", "arcade")
        self.assertEqual(json.loads(self.replay.read_bytes())["match"]["modeContext"]["name"], "arcade")
        output = self.directory / "played.json"
        for options in ((), ("--game-mode", "ARCADE")):
            replayed = self.invoke("--replay", self.replay, "--output", output, *options)
            self.assertEqual(replayed.returncode, 0, replayed.stderr)
            self.assertEqual(output.read_bytes(), (self.directory / "live.json").read_bytes())
        incompatible = self.invoke("--replay", self.replay, "--output", output, "--game-mode", "demo")
        self.assertNotEqual(incompatible.returncode, 0)
        self.assertIn("match mode", incompatible.stderr)

    def test_diagnostic_replay_applies_configured_resolution_and_preserves_legacy_neutral(self):
        config = self.game / "reference/config.ini"
        config.write_text(config.read_text() + "\n[Input]\nSOCDResolution = 2\n")
        inputs = [[12, 12], [12, 12], [0, 0]]
        self.tape.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": inputs}))
        self.record()
        replay = json.loads(self.replay.read_bytes())
        self.assertEqual(replay["simulationVersion"], 2)
        self.assertEqual(replay["inputs"], inputs)

        def first_tick_commands(path):
            live = json.loads(path.read_bytes())
            return [live[0][f"player{p}"]["script_start"]["commands"] for p in (1, 2)]

        details = self.directory / "played-details.json"
        output = self.directory / "played.json"
        result = self.invoke("--replay", self.replay, "--output", output, "--details", details)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(first_tick_commands(details), [["holdfwd"], ["holdfwd"]])
        self.assertEqual(details.read_bytes(), (self.directory / "live-details.json").read_bytes())

        replay["simulationVersion"] = 1
        self.replay.write_text(json.dumps(replay))
        result = self.invoke("--replay", self.replay, "--output", output, "--details", details)
        self.assertEqual(result.returncode, 0, result.stderr)
        self.assertEqual(first_tick_commands(details), [[], []])

    def test_assert_input_merges_for_the_following_tick_before_opposing_direction_resolution(self):
        cmd = self.game / "chars/reference-walker/walker.cmd"
        cmd.write_text(cmd.read_text() + """
[Command]
name = "injected-button"
command = a
time = 1
buffer.time = 1

[Statedef -2]
[State -2, one tick self input]
type = AssertInput
triggerall = RoundState = 2
trigger1 = StateNo = 0 && Time = 5
flag = F
flag2 = a
""")
        # On the affected frame, P1 physically holds back. P2 faces left and receives
        # only the asserted forward/button input. Both return to neutral the next tick.
        inputs = [[0, 0], [0, 0], [4, 0], *([[0, 0]] * 5)]
        self.tape.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": inputs}))
        self.record()
        live_details = self.directory / "live-details.json"
        rows = json.loads(live_details.read_bytes())
        active = [[row[f"player{p}"]["script_start"]["commands"] for p in (1, 2)] for row in rows]
        self.assertEqual(active[:4], [[[], []], [[], []],
                                     [["injected-button"], ["holdfwd", "injected-button"]], [[], []]])
        self.assertTrue(all(pair == [[], []] for pair in active[4:]))
        self.assertEqual(json.loads(self.replay.read_bytes())["inputs"], inputs)
        played_details = self.directory / "played-details.json"
        replay = self.invoke("--replay", self.replay, "--output", self.directory / "played.json",
                             "--details", played_details)
        self.assertEqual(replay.returncode, 0, replay.stderr)
        self.assertEqual(played_details.read_bytes(), live_details.read_bytes())

        if build := os.environ.get("IKEMEN_REFERENCE_BUILD"):
            reference = ROOT / "tools/ikemen-reference/reference.py"
            original = self.directory / "go.json"
            run = subprocess.run([sys.executable, str(reference), "record", "--build", build,
                                  "--fixture", str(self.game), "--input", str(self.tape), "--output", str(original)],
                                 capture_output=True, text=True, timeout=50)
            self.assertEqual(run.returncode, 0, run.stdout[-1500:] + run.stderr)
            run = subprocess.run([sys.executable, str(reference), "compare", str(original),
                                  str(self.directory / "live.json")], capture_output=True, text=True)
            self.assertEqual(run.returncode, 0, run.stdout + run.stderr)

    def test_rejects_incompatible_versions_and_overridden_match_settings(self):
        self.record()
        output = self.directory / "wrong-match.json"
        document = json.loads(self.replay.read_bytes())
        for field, value in (("version", 999), ("simulationVersion", 999), ("upstreamRevision", "f" * 40)):
            with self.subTest(field=field):
                self.replay.write_text(json.dumps({**document, field: value}))
                run = self.invoke("--replay", self.replay, "--output", output)
                self.assertNotEqual(run.returncode, 0)
                self.assertIn(field.lower(), run.stderr.lower())
                self.assertFalse(output.exists())
        self.replay.write_text(json.dumps(document))
        run = self.invoke("--replay", self.replay, "--round-ticks", "17", "--output", output)
        self.assertNotEqual(run.returncode, 0)
        self.assertIn("roundTimeTicks", run.stderr)
        self.assertFalse(output.exists())

    def test_editing_one_saved_input_identifies_the_first_affected_fighter_and_frame(self):
        self.record()
        document = json.loads(self.replay.read_bytes())
        document["inputs"][2][0] = 0
        altered = self.directory / "altered.replay"
        altered.write_text(json.dumps(document))
        changed_trace = self.directory / "altered.json"
        run = self.invoke("--replay", altered, "--output", changed_trace)
        self.assertEqual(run.returncode, 0, run.stderr)
        comparison = subprocess.run([
            sys.executable, str(PROJECT.parent / "first_difference.py"),
            str(self.directory / "live.json"), str(changed_trace),
        ], capture_output=True, text=True)
        self.assertEqual(comparison.returncode, 1, comparison.stderr)
        diff = json.loads(comparison.stdout)
        self.assertEqual(diff["first_input_difference"],
                         {"frame": 2, "field": "input[0]", "reference": 8, "candidate": 0})
        self.assertEqual(diff["first_state_difference"]["frame"], 2)
        self.assertTrue(diff["first_state_difference"]["field"].startswith("players[0]."))
        self.assertEqual([row["frame"] for row in diff["context"]], [1, 2, 3])

    @unittest.skipUnless(os.environ.get("GODOT"), "set GODOT to the 4.7.2 .NET editor")
    def test_scene_records_sampled_actions_and_replays_them_in_a_new_process(self):
        editor = os.environ["GODOT"]
        sample = ROOT / "samples/WalkingMatch"
        build = subprocess.run(
            ["dotnet", "build", str(sample / "WalkingMatch.csproj"), "--disable-build-servers",
             "-m:1", "-p:UseSharedCompilation=false", "--nologo"],
            capture_output=True, text=True, timeout=60,
        )
        self.assertEqual(build.returncode, 0, build.stdout + build.stderr)
        subprocess.run([editor, "--headless", "--path", str(sample), "--editor", "--import"],
                       check=True, capture_output=True, timeout=60)
        for label, fps, args in (("record", "30", ["--input", self.tape, "--record", self.replay]),
                                 ("replay", "120", ["--replay", self.replay])):
            trace = self.directory / (label + ".json")
            details = self.directory / (label + "-details.json")
            run = subprocess.run([editor, "--headless", "--path", str(sample), "--fixed-fps", fps, "--",
                                  "--root", str(self.game), *map(str, args), "--trace", str(trace),
                                  "--details", str(details)],
                                 text=True, capture_output=True, timeout=35)
            self.assertEqual(run.returncode, 0, run.stderr)
            self.assertNotIn("ERROR:", run.stderr)
        self.assertEqual(json.loads(self.replay.read_bytes())["inputs"], self.inputs)
        headless = self.directory / "headless.json"
        headless_details = self.directory / "headless-details.json"
        run = self.invoke("--replay", self.replay, "--output", headless, "--details", headless_details)
        self.assertEqual(run.returncode, 0, run.stderr)
        self.assertEqual(headless.read_bytes(), (self.directory / "record.json").read_bytes())
        self.assertEqual(headless.read_bytes(), (self.directory / "replay.json").read_bytes())
        self.assertEqual(headless_details.read_bytes(), (self.directory / "record-details.json").read_bytes())
        self.assertEqual(headless_details.read_bytes(), (self.directory / "replay-details.json").read_bytes())
