import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


TOOL = Path(__file__).resolve().parents[1]
FIXTURE = TOOL.parent / "ikemen-reference" / "fixture"


class AirTimelineTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run(["dotnet", "build", str(TOOL / "AirTimeline.csproj"), "--nologo"],
                       check=True, capture_output=True)
        cls.assembly = TOOL / "bin/Debug/net8.0/AirTimeline.dll"

    def test_walking_cursor_matches_the_live_match_after_the_state_change(self):
        recording = json.loads((FIXTURE.parent / "evidence/walk.json").read_text())
        expected = [row["players"][0] for row in recording["frames"] if row["players"][0]["action"] == 20]
        self.assertEqual(len(expected), 8)
        args = ["dotnet", str(self.assembly), "--root", str(FIXTURE),
                "--def", "chars/reference-walker/reference-walker.def", "--config", "reference/config.ini",
                "--action", "20", "--count", str(len(expected))]
        actual = [json.loads(line) for line in subprocess.check_output(args, text=True).splitlines()]
        self.assertEqual([(p["draw_element"], p["air_element"], p["air_element_time"]) for p in expected],
                         [(r["display"]["element"], r["next"]["element"], r["next"]["elementTime"]) for r in actual])

    def test_first_box_divergence_identifies_the_action_tick_phase_and_coordinates(self):
        reference = TOOL / "reference/frames.jsonl"
        rows = [json.loads(line) for line in reference.read_text().splitlines()]
        rows[2]["display"]["attack"][0][2] = 77
        with tempfile.TemporaryDirectory() as tmp:
            candidate = Path(tmp) / "candidate.jsonl"
            candidate.write_text("\n".join(json.dumps(row) for row in rows))
            result = subprocess.run([sys.executable, str(TOOL / "compare.py"), str(reference), str(candidate)],
                                    capture_output=True, text=True)
            self.assertEqual(result.returncode, 1, result.stderr)
            self.assertEqual(json.loads(result.stdout), {"action": 701, "tick": 2,
                             "field": "display.attack[0][2]", "reference": 21, "candidate": 77})

    def test_cli_samples_each_phase_of_the_upstream_actions(self):
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "game"
            shutil.copytree(FIXTURE, root)
            folder = root / "chars/reference-walker"
            original = folder / "reference-walker.def"
            definition = folder / "probe.def"
            definition.write_text(original.read_text().replace("walker.air", "probe.air"))
            shutil.copyfile(TOOL / "reference/boxes.air", folder / "probe.air")
            expected = [json.loads(line) for line in (TOOL / "reference/frames.jsonl").read_text().splitlines()]
            for action in sorted({row["action"] for row in expected}):
                rows = [r for r in expected if r["action"] == action]
                cmd = ["dotnet", str(self.assembly), "--root", str(root), "--def", str(definition.relative_to(root)),
                       "--config", "reference/config.ini", "--action", str(action)]
                proc = subprocess.run([*cmd, "--count", str(len(rows))], capture_output=True, check=True, text=True)
                actual = [json.loads(line) for line in proc.stdout.splitlines()]
                for item in actual:
                    for phase in ("state", "display", "next"):
                        self.assertEqual(item[phase].pop("source"), "chars/reference-walker/probe.air")
                        self.assertGreater(item[phase].pop("sourceLine"), 0)
                self.assertEqual(rows, actual)
                selected = subprocess.check_output([*cmd, "--tick", "1", "--phase", "display"], text=True)
                display = json.loads(selected)
                self.assertEqual(set(display), {"action", "tick", "display"})
                self.assertEqual(display["display"]["element"], rows[1]["display"]["element"])
