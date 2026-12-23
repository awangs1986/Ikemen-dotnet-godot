"""Compile an observer into the pinned Ikemen GO source package and emit raw AIR ticks."""

import argparse
import hashlib
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "ikemen-reference"))
from reference import ARCHIVE_SHA256, REVISION


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--go", default="go")
    args = parser.parse_args()
    with args.archive.open("rb") as f:
        if hashlib.file_digest(f, "sha256").hexdigest() != ARCHIVE_SHA256:
            parser.error("unexpected Ikemen GO archive SHA-256")
    with tempfile.TemporaryDirectory(prefix="air-upstream-") as tmp:
        with tarfile.open(args.archive) as source:
            source.extractall(tmp, filter="data")
        tree = Path(tmp) / f"Ikemen-GO-{REVISION}"
        shutil.copy2(HERE / "air_observer_test.go", tree / "src")
        report = Path(tmp) / "frames.jsonl"
        env = dict(os.environ, GOEXPERIMENT="arenas", IKEMEN_AIR_INPUT=str(HERE / "boxes.air"),
                   IKEMEN_AIR_OUTPUT=str(report))
        go = shutil.which(args.go)
        if go is None:
            parser.error(f"Go executable not found: {args.go}")
        subprocess.run([str(Path(go).resolve()), "test", "-trimpath", "-vet=off", "-count=1",
                        "-run", "^TestAirTimelineObservation$", "./src"], cwd=tree, env=env, check=True)
        shutil.copyfile(report, args.output)


if __name__ == "__main__":
    main()
