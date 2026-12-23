"""File-level guardrails for assembling a Windows host; does not run a Windows game."""

import json
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

from test_parity_acceptance import BASE, SCRIPT

sys.path.insert(0, str(SCRIPT.resolve().parent))
import assemble_windows_release as release
import native_mode_evidence as native


class WindowsReleaseAssemblyTests(unittest.TestCase):
    def setUp(self):
        directory = tempfile.TemporaryDirectory(prefix="windows-assembly-", dir=BASE)
        self.addCleanup(directory.cleanup)
        self.root = Path(directory.name)
        self.host = self.root / "export"
        self.host.mkdir()
        for name in release.HOST_ENTRY_POINTS:
            (self.host / name).write_bytes(b"host")
        self.archive = self.root / "controlled.zip"
        with ZipFile(self.archive, "w") as archive:
            for name in sorted(release.REPLACED):
                archive.writestr(name, b"stock")
            archive.writestr("README.md", b"upstream readme")
            archive.writestr("LICENSES.txt", b"upstream licenses")
            for index in range(230 - len(release.REPLACED) - 2):
                archive.writestr(f"stock/{index}.def", b"payload")
        lock = self.root / "controlled.lock.json"
        release.write_json(lock, {"archives": {"windows-x64": {"sha256": release.digest(self.archive)}}})
        replacement = patch.object(release, "LOCK", lock)
        replacement.start()
        self.addCleanup(replacement.stop)
        self.output = self.root / "installation"

    def assemble(self):
        return release.assemble(self.host, self.archive, self.output, None)

    def test_forbidden_members_are_named_by_assembler_and_manifest_reader(self):
        directory = self.host / "runtime"
        directory.mkdir()
        for name in ("libLua5.4.DLL", "LuaJIT.exe", "libluajit-5.1.dll", "Lua53.dll", "NLua.dll",
                     "MoonSharp.Interpreter.dll", "KeraLua.dll", "debug.LUA", "main.LuaC"):
            with self.subTest(name=name):
                bad = directory / name
                bad.write_bytes(b"dummy")
                manifest = json.dumps(release.manifest(self.host))
                with self.assertRaises(ValueError) as rejected:
                    self.assemble()
                self.assertIn(name, str(rejected.exception))
                self.assertFalse(self.output.exists())
                with self.assertRaises(ValueError) as rejected:
                    native.inventory(manifest)
                self.assertIn(name, str(rejected.exception))
                bad.unlink()

    def test_standalone_bytecode_header_under_an_unrelated_extension(self):
        for header in (b"\x1bLua", b"\x1bLJ"):
            with self.subTest(header=header):
                (self.host / "bundle.bin").write_bytes(header + b"\x01")
                with self.assertRaisesRegex(ValueError, r"bytecode: bundle\.bin"):
                    self.assemble()
                self.assertFalse(self.output.exists())

    def test_documents_native_dependencies_and_virtual_system_are_not_executable_scripts(self):
        for name in ("Lua-LICENSE.txt", "MoonSharp.xml", "libluau-notes.md", "libvorbis.dll", "Ikemen.Core.dll"):
            (self.host / name).write_bytes(b"example")
        (self.host / "config.ini").write_text("[Config]\nSystem = external/script/main.lua\n")
        receipt = self.assemble()
        files = native.inventory((self.output / "installation.json").read_bytes())
        self.assertEqual(len(files), receipt["host_files"] + 223)
        self.assertEqual(len(files), receipt["installed_files"])
        self.assertFalse((self.output / "game/external/script/main.lua").exists())
        self.assertTrue((self.output / "game/libvorbis.dll").is_file())

    def test_texts_and_dependencies_are_exact_and_separate_from_the_game(self):
        receipt = self.assemble()
        index = self.output / "delivery-documents.json"
        self.assertEqual(receipt["documents_sha256"], release.digest(index))
        docs = json.loads(index.read_bytes())
        self.assertEqual([entry["path"] for entry in docs], sorted(release.DOCUMENTS))
        self.assertEqual(len(docs), 8)
        for entry in docs:
            path = self.output / entry["path"]
            source = release.DOCUMENTS[entry["path"]]
            self.assertGreater(entry["bytes"], 0)
            self.assertEqual(entry["bytes"], path.stat().st_size)
            self.assertEqual(entry["sha256"], release.digest(source))
            self.assertEqual(path.read_bytes(), source.read_bytes())
        game = self.output / "game"
        self.assertEqual(json.loads((self.output / "installation.json").read_bytes()), release.manifest(game))
        self.assertEqual(len(release.manifest(game)), len(release.HOST_ENTRY_POINTS) + 223)
        self.assertEqual((game / "README.md").read_bytes(), b"upstream readme")
        self.assertEqual((game / "LICENSES.txt").read_bytes(), b"upstream licenses")
        self.assertFalse((game / "START-HERE.md").exists())
        self.assertFalse((game / "notices").exists())

    def test_missing_or_empty_notice_does_not_publish_a_partial_output(self):
        source = self.root / "missing.txt"
        with patch.dict(release.DOCUMENTS, {"notices/go-ini-LICENSE.txt": source}):
            with self.assertRaises(FileNotFoundError):
                self.assemble()
            self.assertFalse(self.output.exists())
            source.write_bytes(b"")
            with self.assertRaisesRegex(ValueError, "go-ini-LICENSE"):
                self.assemble()
            self.assertFalse(self.output.exists())

    def test_document_changed_while_copying_is_rejected(self):
        copy = release.shutil.copyfileobj

        def damage(source, destination, *args, **kwargs):
            copy(source, destination, *args, **kwargs)
            if Path(destination.name).name == "nlayer-LICENSE.txt":
                destination.write(b"changed")

        with patch.object(release.shutil, "copyfileobj", damage):
            with self.assertRaisesRegex(ValueError, "nlayer-LICENSE"):
                self.assemble()
        self.assertFalse(self.output.exists())

    def test_original_hash_host_pin_collision_and_existing_installation_remain_strict(self):
        with self.assertRaisesRegex(ValueError, "archive SHA-256"):
            release.assemble(self.host, self.host / "Ikemen.exe", self.output, None)
        wrong = self.root / "host.json"
        release.write_json(wrong, [])
        with self.assertRaisesRegex(ValueError, "frozen host manifest"):
            release.assemble(self.host, self.archive, self.output, wrong)
        (self.host / "README.md").write_bytes(b"not the stock file")
        with self.assertRaisesRegex(ValueError, "conflicts with stock file README"):
            self.assemble()
        self.assertFalse(self.output.exists())
        self.output.mkdir()
        (self.output / "keep").write_bytes(b"user data")
        with self.assertRaises(FileExistsError):
            self.assemble()
        self.assertEqual((self.output / "keep").read_bytes(), b"user data")
