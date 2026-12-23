"""Read the original Go loader's texture uploads and palette data for indexed SFFs."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tarfile
import tempfile
from zipfile import ZipFile

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[3]
sys.path.insert(0, str(REPO / "tools/ikemen-reference"))
from reference import ARCHIVE_SHA256, REVISION, sha256

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--archive", type=Path, required=True)
parser.add_argument("--output", type=Path, required=True)
parser.add_argument("--go", default="go")
parser.add_argument("--desktop-archive", type=Path, help="optional noncommercial KFM compatibility run")
args = parser.parse_args()
if sha256(args.archive) != ARCHIVE_SHA256:
    parser.error("incorrect original Ikemen GO source digest")
with tempfile.TemporaryDirectory(prefix="sprite-original-") as temporary:
    work = Path(temporary)
    with tarfile.open(args.archive) as source:
        source.extractall(work, filter="data")
    tree = work / f"Ikemen-GO-{REVISION}"
    shutil.copyfile(HERE / "sprite_observer_test.go", tree / "src/sprite_observer_test.go")
    inputs = {
        "walker": REPO / "tools/ikemen-reference/fixture/chars/reference-walker/walker.sff",
        "prism": HERE.parents[1] / "fixture/chars/prism/prism.sff",
        "dummy": REPO / "tools/ikemen-reference/independent/third-party/FightersParadise/assets/trainingdummy/trainingdummy.sff",
    }
    if args.desktop_archive:
        lock = json.loads((REPO / ".scratch/ikemen-godot-port/upstream/baseline.lock.json").read_text())
        if sha256(args.desktop_archive) != lock["archives"]["windows-x64"]["sha256"]:
            parser.error("incorrect KFM archive digest")
        with ZipFile(args.desktop_archive) as release:
            inputs["kfm"] = work / "kfm.sff"
            inputs["kfm"].write_bytes(release.read("chars/kfm/kfm.sff"))
    args.output.parent.mkdir(parents=True, exist_ok=True)
    env = dict(os.environ, GOEXPERIMENT="arenas", SPRITE_INPUTS=json.dumps({k:str(v) for k,v in inputs.items()}),
               SPRITE_OUTPUT=str(args.output.resolve()))
    go = Path(shutil.which(args.go) or args.go).resolve()
    subprocess.run([str(go), "test", "-trimpath", "-vet=off", "-count=1", "-run", "^TestSpritePixels$", "./src"],
                   cwd=tree, env=env, check=True)
