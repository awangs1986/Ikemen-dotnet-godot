#!/usr/bin/env python3
"""Prepare a pinned upstream source tree for a native headless-reference build."""

import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import tarfile

HERE = Path(__file__).resolve().parent
LOCK = HERE.parents[2] / ".scratch/ikemen-godot-port/upstream/baseline.lock.json"


def sha256(path):
    with path.open("rb") as source:
        return hashlib.file_digest(source, "sha256").hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("archive", type=Path)
    parser.add_argument("destination", type=Path)
    parser.add_argument("--linux-scripted-sdl", action="store_true",
                        help="opt in to a separate Linux observer build that skips device SDL on observed -nojoy runs")
    options = parser.parse_args()
    baseline = json.loads(LOCK.read_text(encoding="utf-8"))
    archive_hash = sha256(options.archive)
    if archive_hash != baseline["archives"]["source"]["sha256"]:
        parser.error("source archive does not match baseline.lock.json")
    destination = options.destination.resolve()
    destination.mkdir()
    with tarfile.open(options.archive, "r:gz") as source:
        source.extractall(destination, filter="data")
    tree = destination / ("Ikemen-GO-" + baseline["commit"])
    patch = HERE / "observer.patch"
    shim = HERE / "observer.go"
    with patch.open("rb") as source:
        subprocess.run(["patch", "--batch", "--forward", "-p1"], cwd=tree, stdin=source, check=True)
    shutil.copyfile(shim, tree / "src" / "reference_headless.go")
    provenance = {
        "upstream_commit": baseline["commit"],
        "source_sha256": archive_hash,
        "observer_patch_sha256": sha256(patch),
        "observer_shim_sha256": sha256(shim),
    }
    if options.linux_scripted_sdl:
        device_patch = HERE / "observer-linux-scripted-sdl.patch"
        with device_patch.open("rb") as source:
            subprocess.run(["patch", "--batch", "--forward", "-p1"], cwd=tree, stdin=source, check=True)
        provenance["observer_sdl_profile"] = "linux-scripted-nojoy"
        provenance["observer_sdl_profile_patch_sha256"] = sha256(device_patch)
    (destination / "provenance.json").write_text(json.dumps(provenance, indent=2) + "\n", encoding="utf-8")
    print(tree)


if __name__ == "__main__":
    main()
