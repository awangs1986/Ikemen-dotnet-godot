"""Capture the eight poses on the same 320×240 RGB canvas with the pinned engine."""
import argparse
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[3]
sys.path.insert(0, str(REPO / "tools/ikemen-reference"))
from reference import REVISION, sha256

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--build", required=True, type=Path)
parser.add_argument("--output", required=True, type=Path)
args = parser.parse_args()
build = args.build.resolve()
info = json.loads((build / "build.json").read_text())
binary = build / info["binary"]
if info["upstream_commit"] != REVISION or sha256(binary) != info["binary_sha256"]:
    parser.error("requires pinned and verified reference executable")
args.output.mkdir(parents=True, exist_ok=True)
with tempfile.TemporaryDirectory(prefix="sprite-render-go-") as temporary:
    work = Path(temporary)
    for name in ("data", "external", "font"):
        shutil.copytree(build / name, work / name)
    shutil.copytree(HERE.parents[1] / "fixture/chars", work / "chars")
    legacy = REPO / "tools/ikemen-reference/independent/third-party/FightersParadise/assets/trainingdummy"
    shutil.copytree(legacy, work / "chars/trainingdummy")
    shutil.copy2(HERE / "draw.lua", work)
    config = (REPO / "tools/ikemen-reference/fixture/reference/config.ini").read_text()
    config = config.replace("reference/match.lua", "draw.lua").replace("[Config]", "[Config]\nWindowTitle = SpriteReference")
    cases = [("prism", slot, tick, f"p{slot}-t{tick}") for slot in (1, 2) for tick in (0, 2, 4, 6)]
    cases.append(("trainingdummy", 1, 0, "trainingdummy"))
    for character, slot, tick, label in cases:
        (work / "preview.ini").write_text(config)
        env = dict(os.environ, SPRITE_CHARACTER=character, PALETTE_SLOT=str(slot), ACTION_TICK=str(tick), SDL_AUDIODRIVER="dummy")
        subprocess.run([str(binary), "-config", "preview.ini"], cwd=work, env=env, timeout=30, check=True,
                       stdout=subprocess.PIPE, stderr=subprocess.STDOUT)
        shutil.move(work / "SpriteReference000.png", args.output / f"{label}.png")
