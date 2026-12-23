import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import unittest


TOOL = Path(__file__).resolve().parents[1]
ROOT = TOOL.parents[1]
REFERENCE = ROOT / "tools" / "ikemen-reference"
FIXTURE = REFERENCE / "fixture"
sys.path.insert(0, str(REFERENCE))
from package_cases import CASES, CHAR, DEF, prepare
DOTNET = os.environ.get("DOTNET", "dotnet")


class CharacterImportTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        subprocess.run([DOTNET, "build", str(TOOL / "CharacterImport.csproj"), "--nologo"], check=True)

    def setUp(self):
        directory = tempfile.TemporaryDirectory()
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name) / "game"
        shutil.copytree(FIXTURE, self.root)
        self.manifest = Path(directory.name) / "published.json"

    def load(self, success=True):
        result = subprocess.run([
            DOTNET, str(TOOL / "bin/Debug/net8.0/CharacterImport.dll"),
            "--root", str(self.root), "--def", str(DEF),
            "--config", "reference/config.ini", "--output", str(self.manifest),
        ], capture_output=True, text=True)
        if success:
            self.assertEqual(result.returncode, 0, result.stderr)
            return json.loads(self.manifest.read_bytes())
        self.assertNotEqual(result.returncode, 0)
        return json.loads(result.stderr)

    def test_reference_walker_reports_each_character_load_and_compile_use(self):
        result = self.load()
        self.assertEqual(result["name"], "Reference Walker")
        self.assertEqual(result["localCoordinate"], [320, 240])
        self.assertEqual(result["definition"], DEF.as_posix())
        self.assertEqual(result["definitionSha256"], hashlib.sha256((self.root / DEF).read_bytes()).hexdigest())
        # First fighter's actual opens under strace, selection/DEF reads omitted.
        uses = [(row["key"], row["path"], row["sourceLine"]) for row in result["dependencies"]]
        self.assertEqual(uses, [(key, (CHAR / path).as_posix(), line) for key, path, line in [
            ("cns", "walker.cns", 10), ("sprite", "walker.sff", 13), ("anim", "walker.air", 14),
            ("cmd", "walker.cmd", 9), ("st", "walker.cns", 11), ("cmd", "walker.cmd", 9),
            ("stcommon", "common.cns", 12),
        ]])
        for row in result["dependencies"]:
            self.assertEqual(row["source"], DEF.as_posix())
            self.assertEqual(row["sha256"], hashlib.sha256((self.root / row["path"]).read_bytes()).hexdigest())

    def test_external_palette_capture_follows_character_script_dependencies(self):
        path = self.root / DEF
        original = path.read_bytes()
        self.assertIn(b"[Files]", original)
        path.write_bytes(original.replace(b"[Files]", b"[Files]\npal1 = witness.act", 1))
        (self.root / CHAR / "witness.act").write_bytes(bytes([7, 101, 203, 149]))
        rows = self.load()["dependencies"]
        self.assertEqual(rows[-1]["key"], "pal1")
        self.assertEqual(rows[-1]["path"], (CHAR / "witness.act").as_posix())
        self.assertEqual(rows[-1]["sha256"], hashlib.sha256(bytes([7, 101, 203, 149])).hexdigest())
        self.assertTrue(any(row["key"] == "stcommon" for row in rows[:-1]))

    def test_same_resources_move_together_and_failed_reimport_preserves_publication(self):
        first = self.load()
        new_root = self.root.with_name("moved game")
        self.root.rename(new_root)
        self.root = new_root
        self.assertEqual(self.load(), first)
        state_file = self.root / CHAR / "walker.cns"
        state_file.write_bytes(state_file.read_bytes() + b"\n; imported state revision\n")
        changed = self.load()
        self.assertNotEqual(first, changed)
        expected = hashlib.sha256(state_file.read_bytes()).hexdigest()
        self.assertEqual([d["sha256"] for d in changed["dependencies"] if d["key"] in ("cns", "st")],
                         [expected, expected])
        saved = self.manifest.read_bytes()
        definition = self.root / DEF
        definition.write_text(definition.read_text().replace("anim = walker.air", "anim = absent.air"))
        error = self.load(success=False)
        self.assertEqual([error[k] for k in ("character", "source", "sourceLine", "key", "reference")],
                         ["Reference Walker", DEF.as_posix(), 14, "anim", "absent.air"])
        self.assertEqual(self.manifest.read_bytes(), saved)

    def test_select_preload_looks_in_character_and_game_directory_before_fighter_load(self):
        # Original Select.preloadCharAssets searches only relative to DEF, then from game root.
        (self.root / "data").mkdir()
        (self.root / CHAR / "walker.air").rename(self.root / "data" / "walker.air")
        error = self.load(success=False)
        self.assertEqual((error["key"], error["sourceLine"], error["reference"]), ("anim", 14, "walker.air"))
        (self.root / "data/walker.air").rename(self.root / "walker.air")
        result = self.load()
        self.assertEqual([r["path"] for r in result["selectionReads"]],
                         [(CHAR / "walker.cns").as_posix(), "walker.air", (CHAR / "walker.sff").as_posix()])

    @unittest.skipUnless(sys.platform.startswith("linux"), "Checks the captured Linux openat path spellings")
    def test_import_matches_the_pinned_engine_file_observations(self):
        evidence = json.loads((REFERENCE / "evidence/package-loads.json").read_bytes())["cases"]
        for case in CASES:
            with self.subTest(case=case):
                self.root = Path(self.manifest.parent) / case
                shutil.copytree(FIXTURE, self.root)
                prepare(self.root, case)
                observed = evidence[case]
                self.assertEqual(observed["definitionSha256"], hashlib.sha256((self.root / DEF).read_bytes()).hexdigest())
                if "error" in observed:
                    diagnostic = self.load(success=False)
                    self.assertIn(diagnostic["reference"], observed["error"])
                    self.assertEqual(diagnostic["key"], "anim")
                    continue
                result = self.load()
                self.assertEqual([r["path"] for r in result["dependencies"]], observed["firstFighter"])
                self.assertEqual([r["path"] for r in result["selectionReads"]], observed["selection"])
                if case == "lookup":
                    self.assertEqual(result["localCoordinate"], [320, 240])
                if case in ("base-state-first", "alternate-state-first"):
                    first = "walker.cns" if case == "base-state-first" else "alternate.cns"
                    self.assertEqual(next(d["path"] for d in result["dependencies"] if d["kind"] == "states"),
                                     (CHAR / first).as_posix())
                    self.assertEqual(observed["player1AtFrame7"],
                                     {"state": 20, "x": -54.5 if case == "base-state-first" else -42})
                if case == "missing-sound":
                    self.assertEqual([w["reference"] for w in result["warnings"]], ["absent.snd"])

    def test_shift_jis_trail_backslash_is_not_a_path_separator(self):
        char = self.root / CHAR
        (char / "air-files").mkdir()
        asset = char / "air-files/表.AIR"
        (char / "walker.air").rename(asset)
        definition = self.root / DEF
        text = definition.read_text().replace("anim = walker.air", 'anim = "air-files\\表.AIR"')
        expected_path = asset.relative_to(self.root).as_posix()
        expected_sha = hashlib.sha256(asset.read_bytes()).hexdigest()
        self.assertEqual("表".encode("cp932")[-1], 0x5C)
        for encoding in ("utf-8", "cp932"):
            with self.subTest(encoding=encoding):
                definition.write_bytes(text.encode(encoding))
                manifest = self.load()
                for phase in ("selectionReads", "dependencies"):
                    animation, = [d for d in manifest[phase] if d["key"] == "anim"]
                    self.assertEqual((animation["path"], animation["sha256"]), (expected_path, expected_sha))

    def test_localized_media_does_not_choose_localized_command_or_state(self):
        char = self.root / CHAR
        (char / "local.air").write_bytes((char / "walker.air").read_bytes() + b"\n; localized\n")
        definition = self.root / DEF
        definition.write_text(definition.read_text() +
                              "\n[ja.Files]\ncns=walker.cns\nsprite=walker.sff\nanim=local.air\n"
                              "cmd=absent-local.cmd\nst=absent-local.cns\n")
        config = self.root / "reference/config.ini"
        baseline = config.read_text()
        self.assertIn("Language = en", baseline)
        for language, expected in (("ja", "local.air"), ("en", "walker.air")):
            with self.subTest(language=language):
                config.write_text(baseline.replace("Language = en", "Language = " + language))
                manifest = self.load()
                for phase in ("selectionReads", "dependencies"):
                    animation, = [d["path"] for d in manifest[phase] if d["key"] == "anim"]
                    self.assertEqual(animation, (CHAR / expected).as_posix())
                commands = [d["path"] for d in manifest["dependencies"] if d["key"] == "cmd"]
                self.assertEqual(commands, [(CHAR / "walker.cmd").as_posix()] * 2)
                states, = [d["path"] for d in manifest["dependencies"] if d["key"] == "st"]
                self.assertEqual(states, (CHAR / "walker.cns").as_posix())

    def test_shift_jis_path_with_utf8_metadata_and_localized_resources(self):
        file = self.root / DEF
        char = self.root / CHAR
        (char / "walker.air").rename(char / "技.air")
        definition = file.read_text().replace("Reference Walker", "格斗").replace("walker.air", "ignored.air")
        definition += '\n[en.Files]\ncns=walker.cns\nanim=技.air\nsprite=walker.sff\n'
        file.write_bytes(definition.encode().replace("技.air".encode(), "技.air".encode("cp932")))
        result = self.load()
        self.assertEqual(result["name"], "格斗")
        self.assertEqual([d["path"] for d in result["dependencies"] if d["kind"] == "animation"],
                         [(CHAR / "技.air").as_posix()])
        self.assertEqual([d["key"] for d in result["dependencies"][-4:]], ["cmd", "st", "cmd", "stcommon"])

if __name__ == "__main__":
    unittest.main()
