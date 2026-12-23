"""Build the pinned engine with read-only hit observations in addition to the original input hook."""
import argparse
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--archive", type=Path, required=True)
parser.add_argument("--output", type=Path, required=True)
parser.add_argument("--go", default="go")
parser.add_argument("--frame-observer", type=Path, help="Optional read-only observeExtra(*System) function")
parser.add_argument("--extra-patch", type=Path, help="Additional pinned read-only observation call sites")
args = parser.parse_args()
with tempfile.TemporaryDirectory() as name:
    root = Path(name)
    shutil.copyfile(HERE.parent / "reference.py", root / "reference.py")
    shim = (HERE.parent / "observer.go").read_text()
    point = "\tobserver.active = false\n"
    assert shim.count(point) == 1
    frame_hook = "\tobserveHitMemory(s)\n"
    extra = ""
    if args.frame_observer:
        frame_hook += "\tobserveExtra(s)\n"
        extra = args.frame_observer.read_text()
    (root / "observer.go").write_text(shim.replace(point, frame_hook + point)
                                       + (HERE / "hit_observer.go.inc").read_text() + extra)
    indent = "\t" * 4
    addition = ("--- a/src/char.go\n+++ b/src/char.go\n@@ -13535,2 +13535,3 @@\n"
                + " " + indent + "if zok && c.clsnCheck(getter, 1, c.hitdef.p2clsncheck, true) {\n"
                + " " + indent + "\tif hitResult := c.hitResultCheck(getter, nil); hitResult != 0 {\n"
                + "+" + indent + "\t\tobserveContact(c, getter)\n")
    extra_patch = args.extra_patch.read_text() if args.extra_patch else ""
    (root / "observer.patch").write_text((HERE.parent / "observer.patch").read_text() + addition + extra_patch)
    subprocess.run([sys.executable, str(root / "reference.py"), "build", "--go", args.go,
                    "--archive", str(args.archive.resolve()), "--output", str(args.output.resolve())], check=True)
