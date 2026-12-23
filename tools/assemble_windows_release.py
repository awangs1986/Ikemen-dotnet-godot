#!/usr/bin/env python3
"""Assemble a clean Godot installation from a Windows export and the locked release ZIP."""

import argparse
import hashlib
import json
from pathlib import Path, PurePosixPath
import shutil
import sys
import tempfile
from zipfile import BadZipFile, ZipFile

from native_mode_evidence import is_lua_artifact


LOCK = Path(__file__).resolve().parents[1] / ".scratch/ikemen-godot-port/upstream/baseline.lock.json"
REPLACED = {
    "Ikemen_GO.exe",
    "external/script/debug.lua",
    "external/script/default.lua",
    "external/script/main.lua",
    "external/script/menu.lua",
    "external/script/options.lua",
    "external/script/start.lua",
}
HOST_ENTRY_POINTS = ("Ikemen.exe", "IkemenGame.exe")
# A sibling manifest keeps delivery notes out of the frozen game inventory. Only
# these texts belong here: never glob the source tree or copy the original ZIP.
ROOT = Path(__file__).resolve().parents[1]
DOCUMENTS = {
    "START-HERE.md": ROOT / "docs/START-HERE.md",
    "notices/THIRD-PARTY-NOTICES.txt": ROOT / "src/Ikemen.Core/THIRD-PARTY-NOTICES.txt",
    "notices/go-ini-LICENSE.txt": ROOT / "src/Ikemen.Core/Desktop/Resources/go-ini-LICENSE.txt",
    **{f"notices/{name}-LICENSE.txt": ROOT / f"src/Ikemen.Godot/licenses/{name}-LICENSE.txt"
       for name in ("ffmpeg-autogen", "go-meltysynth", "meltysynth", "nlayer", "nvorbis")},
}


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def manifest(directory):
    files = sorted((path for path in directory.rglob("*") if path.is_file()),
                   key=lambda path: path.relative_to(directory).as_posix().casefold())
    return [{"path": path.relative_to(directory).as_posix(), "sha256": digest(path),
             "bytes": path.stat().st_size} for path in files]


def write_json(path, data):
    path.write_text(json.dumps(data, ensure_ascii=True, indent=2) + "\n", encoding="utf-8", newline="\n")


def install_documents(staging):
    records = []
    for relative, source in sorted(DOCUMENTS.items()):
        expected = digest(source)
        destination = staging / relative
        destination.parent.mkdir(parents=True, exist_ok=True)
        with source.open("rb") as content, destination.open("xb") as output:
            shutil.copyfileobj(content, output)
        size = destination.stat().st_size
        if not size or digest(destination) != expected:
            raise ValueError(f"missing or changed delivery document: {relative}")
        records.append({"path": relative, "bytes": size, "sha256": expected})
    index = staging / "delivery-documents.json"
    write_json(index, records)
    return digest(index)


def merge_stock(archive, game):
    with ZipFile(archive) as source:
        members = [member for member in source.infolist() if not member.is_dir()]
        paths = {member.filename for member in members}
        if len(members) != 230 or len({path.casefold() for path in paths}) != 230 or not REPLACED <= paths:
            raise ValueError("stock ZIP does not have the expected Windows release members")
        for member in members:
            if member.filename in REPLACED:
                continue
            relative = PurePosixPath(member.filename)
            if relative.is_absolute() or ".." in relative.parts or "\\" in member.filename or ":" in member.filename:
                raise ValueError(f"invalid ZIP member path: {member.filename}")
            destination = game.joinpath(*relative.parts)
            with source.open(member) as content:
                if destination.exists():
                    if hashlib.file_digest(content, "sha256").hexdigest() != digest(destination):
                        raise ValueError(f"Godot export conflicts with stock file {member.filename}")
                else:
                    destination.parent.mkdir(parents=True, exist_ok=True)
                    with destination.open("xb") as target:
                        shutil.copyfileobj(content, target)


def assemble(host, archive, output, expected_host):
    release = json.loads(LOCK.read_bytes())["archives"]["windows-x64"]
    if digest(archive) != release["sha256"]:
        raise ValueError("archive SHA-256 does not match the locked Windows release")
    if output.exists():
        raise FileExistsError(f"output already exists: {output}")
    if not all((host / name).is_file() for name in HOST_ENTRY_POINTS):
        raise ValueError("host export must contain Ikemen.exe and IkemenGame.exe")
    if output.is_relative_to(host):
        raise ValueError("output must be outside the host export")
    host_files = manifest(host)
    if expected_host is not None:
        frozen = json.loads(expected_host.read_bytes())
        if sorted(frozen, key=lambda file: file["path"]) != sorted(host_files, key=lambda file: file["path"]):
            raise ValueError("frozen host manifest differs from export files")
    for entry in host_files:
        path = PurePosixPath(entry["path"].casefold())
        if is_lua_artifact(entry["path"]) or path.parts[0] == "save" or path.as_posix() == "ikemen_go.exe":
            raise ValueError(f"host export contains a stock executable, loose Lua or saved data: {entry['path']}")
        # Lua and LuaJIT binary chunks can be shipped under arbitrary extensions.
        # This is a standalone-file check, not a claim about embedded PCK contents.
        with (host / entry["path"]).open("rb") as stream:
            if stream.read(4).startswith((b"\x1bLua", b"\x1bLJ")):
                raise ValueError(f"host export contains standalone Lua bytecode: {entry['path']}")
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix=".ikemen-assemble-", dir=output.parent) as temporary:
        staging = Path(temporary) / "release"
        game = staging / "game"
        shutil.copytree(host, game)
        if manifest(game) != host_files:
            raise ValueError("host export changed during assembly")
        merge_stock(archive, game)
        installed = manifest(game)
        installation = staging / "installation.json"
        write_json(installation, installed)
        receipt = {
            "stock_archive_sha256": release["sha256"],
            "host_manifest_sha256": digest(expected_host) if expected_host else None,
            "installation_sha256": digest(installation),
            "documents_sha256": install_documents(staging),
            "host_files": len(host_files),
            "installed_files": len(installed),
            "replaced_stock_members": sorted(REPLACED),
        }
        write_json(staging / "assembly.json", receipt)
        if output.exists():
            raise FileExistsError(f"output already exists: {output}")
        staging.rename(output)
    return receipt


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--host", type=Path, required=True, help="Godot Windows host export directory")
    parser.add_argument("--archive", type=Path, required=True, help="locked Ikemen GO Windows ZIP")
    parser.add_argument("--output", type=Path, required=True, help="new output directory")
    parser.add_argument("--host-manifest", type=Path, help="optional frozen host file list and hashes")
    options = parser.parse_args()
    try:
        print(json.dumps(assemble(options.host.resolve(), options.archive.resolve(),
                                  options.output.resolve(), options.host_manifest), indent=2))
    except (OSError, ValueError, KeyError, TypeError, BadZipFile) as error:
        print(f"Assembly failed: {error}", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main())
