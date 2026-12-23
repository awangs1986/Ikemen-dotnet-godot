"""Build the pinned Ikemen GO input recorder with continuous single-match round observations."""
import argparse
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
BASE = HERE.parent
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--archive", required=True, type=Path)
parser.add_argument("--output", required=True, type=Path)
parser.add_argument("--go", default="go")
args = parser.parse_args()
with tempfile.TemporaryDirectory() as tmp:
    work = Path(tmp)
    for file in ("reference.py", "observer.patch"):
        shutil.copyfile(BASE / file, work / file)
    src = (BASE / "observer.go").read_text()
    # Start at the first playable tick as before, then let both actual intros and outros run.
    for old, new in [
        ("|| s.roundState() != 2 {", "|| (len(observer.rows) == 0 && s.roundState() != 2) {"),
        ("if frame > 0 && s.tickCount", "if frame > 0 && observedRound == s.roundNo && s.tickCount"),
        ("\tobserver.active = true", "\tobservedRound = s.roundNo\n\tobserver.active = true"),
        ("\tobserver.active = false", "\tobserveRound(s)\n\tobserver.active = false"),
        # A normal final round can enter the post-match screen. Finish this dedicated
        # capture process only after the last real snapshot has been written and closed.
        ("\t\ts.endMatch = true", "\t\tos.Exit(0)"),
    ]:
        assert src.count(old) == 1, old
        src = src.replace(old, new)
    (work / "observer.go").write_text(src + (HERE / "observe.go.inc").read_text())
    subprocess.run([sys.executable, str(work / "reference.py"), "build", "--archive", str(args.archive.resolve()),
                    "--output", str(args.output.resolve()), "--go", args.go], check=True)
