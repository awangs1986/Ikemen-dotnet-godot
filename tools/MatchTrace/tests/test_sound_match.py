"""Compare the normal match's sound channels with the pinned Go interpreter's SoundVar readings."""
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[3]
SOUND = ROOT / "tools/ikemen-reference/sound"
spec = importlib.util.spec_from_file_location("sound_reference", SOUND / "capture.py")
reference = importlib.util.module_from_spec(spec)
spec.loader.exec_module(reference)
FIGHTER = "chars/reference-walker/reference-walker.def"


class MatchSoundTest(unittest.TestCase):
    def match(self, root, game):
        tape = root / "inputs.json"
        tape.write_text(json.dumps({"schema": 1, "seed": 174, "inputs": [[0, 0]] * 12}))
        details = root / "details.json"
        run = subprocess.run([os.environ.get("DOTNET", "dotnet"), "run", "--project", str(ROOT / "tools/MatchTrace"),
            "--", "--root", str(game), "--p1", FIGHTER, "--p2", FIGHTER, "--stage", "stages/reference-flat.def",
            "--fight", "reference/fight.def", "--config", "reference/config.ini", "--input", str(tape),
            "--output", str(root / "trace.json"), "--details", str(details)], capture_output=True, text=True)
        self.assertEqual(run.returncode, 0, run.stderr + run.stdout)
        return json.loads(details.read_bytes())

    def test_the_controller_replaces_and_stops_each_players_own_channel_on_the_original_ticks(self):
        oracle = json.loads((SOUND / "original.json").read_bytes())["cases"]
        for name, expected in oracle.items():
            with self.subTest(name=name), tempfile.TemporaryDirectory() as directory:
                root = Path(directory)
                game = root / "game"
                reference.prepare(game, name)
                frames = self.match(root, game)
                channels, events = [], []
                for frame in frames:
                    for fighter in (frame["player1"], frame["player2"]):
                        voice = next((c for c in fighter["sound_channels"] if c["channel"] == 1), {})
                        channels.append({"tick": frame["tick"], "slot": fighter["slot"], "playing": bool(voice),
                            "group": voice.get("group", -1), "number": voice.get("number", -1),
                            "samples": voice.get("samples", 0), "volume_scale": voice.get("volume_scale", 0)})
                    events.extend(frame["sound_events"])
                actual = [[r[k] for k in ("tick", "slot", "playing", "group", "number", "samples", "volume_scale")] for r in channels]
                original = [[r[k] for k in ("tick", "slot", "playing", "group", "number", "samples", "volume_scale")]
                            for r in expected["channels"]]
                self.assertEqual(original, actual)
                ticks = (6 if name == "original" else 7, 8, 10)
                self.assertEqual([(t, p, p - 1, 1, t == 10) for t in ticks for p in (1, 2)],
                    [(e["tick"], e["slot"], e["ordinal"], e["channel"], e["stopped"]) for e in events])

    def test_legacy_volume_conversion_explicit_scale_and_loop(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            game = root / "game"
            reference.prepare(game, "original")
            controls = (("volume = -40", 92.96875), ("volume = -80", 84.765625),
                        ("volumescale = 45\nvolume = -80", 44.921875), ("volume = -80\nloop = 1", 100))
            with (game / "chars/reference-walker/walker.cmd").open("a") as target:
                for tick, (fields, _) in enumerate(controls, 4):
                    target.write(f"\n[State -2, legacy volume]\ntype = PlaySnd\ntriggerall = RoundState = 2\n"
                                 f"trigger1 = Time = {tick}\nvalue = 3,0\nchannel = 2\n{fields}\n")
            frames = self.match(root, game)
            events = [(frame["tick"], event["slot"], event["volume_scale"], event["loop"])
                      for frame in frames for event in frame["sound_events"] if event["channel"] == 2]
            self.assertEqual([(tick, slot, scale, tick == 7)
                              for tick, (_, scale) in enumerate(controls, 4) for slot in (1, 2)], events)
