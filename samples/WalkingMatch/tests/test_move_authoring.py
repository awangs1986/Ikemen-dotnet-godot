"""Walk the editable Godot move resource through the normal match and compare the original Go frames."""
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import zipfile

ROOT = Path(__file__).resolve().parents[3]
SAMPLE = ROOT / "samples/WalkingMatch"
CANCELS = ROOT / "tools/ikemen-reference/cancels"
module = importlib.util.spec_from_file_location("authoring_cancel_oracle", CANCELS / "verify.py")
oracle = importlib.util.module_from_spec(module)
module.loader.exec_module(oracle)


class NativeAuthoringTest(unittest.TestCase):
    def test_windows_exports_of_both_saved_resources_match_the_original_frames(self):
        evidence = ROOT / ".scratch/ikemen-godot-port/evidence/24/windows-x64"
        receipt = json.loads((evidence / "comparison.json").read_bytes())
        raw = evidence / "native-traces.zip"
        self.assertEqual(receipt["raw_zip_sha256"], hashlib.sha256(raw.read_bytes()).hexdigest())
        self.assertEqual(receipt["inspector_saved_resource_sha256"], hashlib.sha256((evidence / "EditedMoves.tres").read_bytes()).hexdigest())
        references = oracle.read_reference()
        with zipfile.ZipFile(raw) as bundle:
            def read(name):
                return json.loads(bundle.read(name), parse_int=lambda number: -0.0 if number == "-0" else int(number))
            native = read("native.json")
            self.assertEqual({"hit-8", "mirror-first", "blocked-first", "delayed-first", "delayed-last"},
                             {r["name"] for r in native["records"]})
            for record in native["records"]:
                name = record["name"]
                with self.subTest(case=name):
                    self.assertEqual((34404, 0, 0), (record["native"], record["machine"], record["exit"]))
                    tape = (json.dumps(references[name]["tape"]) + "\n").encode()
                    self.assertEqual(hashlib.sha256(tape).hexdigest(), record["input_sha256"])
                    rows = [oracle.observed(r, d) for r, d in zip(read(name + "-trace.json")["frames"],
                            read(name + "-details.json"), strict=True)]
                    oracle.hits.compare(references[name]["frames"], rows, name)


@unittest.skipUnless(os.environ.get("GODOT"), "Set GODOT to the Godot 4.7.2 .NET executable")
class AuthoredMovesTest(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.godot = os.environ["GODOT"]
        subprocess.run([os.environ.get("DOTNET", "dotnet"), "build", str(SAMPLE / "WalkingMatch.csproj")],
                       check=True, capture_output=True)
        subprocess.run([cls.godot, "--headless", "--editor", "--path", str(SAMPLE), "--import"],
                       check=True, capture_output=True, timeout=80)
        cls.references = oracle.read_reference()

    def test_inspector_resource_drives_real_hits_and_cancels_on_both_sides(self):
        for name in ("normal-only", "hit-8", "hit-9", "hit-10", "hit-11", "mirror-first", "blocked-first", "miss-first", "second-player"):
            with self.subTest(name=name), tempfile.TemporaryDirectory() as directory:
                work = Path(directory)
                game = work / "game"
                tape = oracle.cases.prepare(game, oracle.cases.BY_NAME[name])
                inputs, trace, details = (work / f"{part}.json" for part in ("input", "trace", "details"))
                inputs.write_text(json.dumps(tape))
                def snapshot():
                    return {p.relative_to(game): hashlib.sha256(p.read_bytes()).hexdigest() for p in game.rglob("*") if p.is_file()}
                before = snapshot()
                result = subprocess.run([self.godot, "--headless", "--fixed-fps", "120", "--path", str(SAMPLE),
                    "res://authoring/MoveWorkshop.tscn", "--", "--root", str(game), "--input", str(inputs),
                    "--trace", str(trace), "--details", str(details)], check=False, capture_output=True, text=True, timeout=38)
                self.assertEqual(0, result.returncode, result.stderr)
                self.assertIn("AUTHORED_FIGHTERS 2", result.stdout)
                rows = [oracle.observed(row, d) for row, d in zip(oracle.hits.read(trace)["frames"], oracle.hits.read(details), strict=True)]
                oracle.hits.compare(self.references[name]["frames"], rows, name)
                self.assertEqual(before, snapshot())
