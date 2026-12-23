"""An authored introduction exercises the public headless match host before replay frame zero."""
import json
from pathlib import Path
import subprocess
import tempfile
import unittest

from test_rounds import CASES, ROOT


def prepare(folder, end_time):
    game = folder / "game"
    tape, _ = CASES.prepare(game, "fall")
    (folder / "input.json").write_text(json.dumps(tape))
    state = game / CASES.FIGHTER
    with state.with_name("round.cns").open("a") as target:
        target.write('''
[Statedef -3]
[State -3, queue the introduction]
type = Dialogue
triggerall = RoundState < 2
trigger1 = Time = 0
text20 = "<p2>Ready, <displayname=enemy>!"
text3 = "<p1name=Announcer>Aé<wait=2>🌿<p1face=playerno(1),9000,0>"
''')
    with (game / "reference/system.def").open("a") as motif:
        motif.write(f"\n[Dialogue Info]\nenabled = 1\nstarttime = 2\nendtime = {end_time}\n"
                    "switchtime = 3\np1.text.textdelay = 2\np2.text.textdelay = 1\n")
    lua = game / "reference/match.lua"
    lua.write_text(lua.read_text().replace('loadFightScreen("reference/fight.def")',
                   'loadFightScreen("reference/fight.def")\nsetMotifElements({ dialogue = true })'))
    return game


def command(folder, game):
    return ["dotnet", str(ROOT / "tools/MatchTrace/bin/Release/net8.0/MatchTrace.dll"), "--root", str(game),
            "--p1", CASES.FIGHTER, "--p2", CASES.FIGHTER, "--stage", CASES.STAGE, "--fight", "reference/fight.def",
            "--config", "reference/config.ini", "--motif", "reference/system.def", "--wins", "2",
            "--input", str(folder / "input.json"), "--output", str(folder / "trace.json"),
            "--rounds", str(folder / "rounds.json")]


class DialogueTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", str(ROOT / "tools/MatchTrace"), "-c", "Release"],
                       check=True, capture_output=True)

    def test_ordered_unicode_text_waits_then_releases_the_same_playable_frame_zero(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            game = prepare(folder, 3)
            args = command(folder, game)
            intro = folder / "intro.json"
            subprocess.run(args, check=True, timeout=15, capture_output=True)
            neutral = (folder / "trace.json").read_bytes()
            subprocess.run([*args, "--intro", str(intro)], check=True, timeout=15, capture_output=True)
            self.assertEqual((folder / "trace.json").read_bytes(), neutral)
            rows = json.loads(intro.read_bytes())
            visible = [row for row in rows if "dialogue" in row]
            lines = [row["dialogue"] for row in visible]
            self.assertFalse(lines[0]["text_visible"])
            self.assertEqual({row["round"]["intro"] for row in visible}, {2})
            self.assertTrue(all(row["frame"] == -1 and row["hide_hud"] for row in visible))
            self.assertEqual([line["first_text"] for line in lines[2:10]], ["A", "A", "Aé", "Aé", "Aé", "Aé", "Aé🌿", "Aé🌿"])
            self.assertIn("Ready, Hit Confirm!", [line["second_text"] for line in lines])
            self.assertIn("Announcer", [line["first_name"] for line in lines])
            self.assertIn({"kind": "face", "side": 1, "player_slot": 1, "arguments": ["9000", "0"]},
                          [cue for line in lines for cue in line["cues"]])
            frames = json.loads(neutral)["frames"]
            self.assertEqual((frames[0]["frame"], frames[0]["tick"]), (0, rows[-1]["tick"] + 1))

    def test_live_skip_uses_a_press_edge_and_cancel_releases_an_input_gated_dialogue(self):
        with tempfile.TemporaryDirectory() as tmp:
            folder = Path(tmp)
            game = prepare(folder, 0)
            args = command(folder, game)
            early = subprocess.run(args, timeout=15, capture_output=True, text=True)
            self.assertEqual(early.returncode, 1)
            self.assertIn("requires input", early.stderr)
            intro = folder / "intro.json"
            opening = folder / "opening.json"
            inputs = [[0, 0] for _ in range(38)]
            inputs[4:6] = [[16, 0], [16, 0]]
            inputs[-1] = [0, 32]
            opening.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": inputs}))
            subprocess.run([*args, "--intro", str(intro), "--intro-input", str(opening)],
                           check=True, timeout=15, capture_output=True)
            rows = json.loads(intro.read_bytes())
            self.assertEqual(rows[4]["dialogue"]["first_text"], "Aé🌿")
            self.assertEqual(rows[5]["dialogue"]["line"], 0)
            self.assertEqual(rows[36]["dialogue"]["line"], 2)
            self.assertNotIn("dialogue", rows[37])
            self.assertEqual(json.loads((folder / "trace.json").read_bytes())["frames"][0]["frame"], 0)
