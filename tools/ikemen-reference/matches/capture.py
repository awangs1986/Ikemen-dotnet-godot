"""Record original end-of-System.action fields and each fighter's actual RunOrder."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from cases import CASES, REFERENCE, prepare


def capture(build, output):
    results = {}
    for name, (seed, inputs) in CASES.items():
        with tempfile.TemporaryDirectory() as directory:
            work = Path(directory)
            prepare(work / "game", name, observe=True)
            tape, trace = work / "tape.json", work / "trace.json"
            tape.write_text(json.dumps({"schema": 1, "seed": seed, "inputs": inputs}))
            result = subprocess.run([sys.executable, str(REFERENCE / "reference.py"), "record", "--build", str(build),
                                     "--fixture", str(work / "game"), "--input", str(tape), "--output", str(trace)],
                                    text=True, capture_output=True, timeout=45)
            if result.returncode:
                raise RuntimeError(name + ": " + result.stdout[-1800:] + result.stderr[-1800:])
            original = json.loads(trace.read_text())
            order = {}
            for line in result.stdout.splitlines():
                if line.startswith("MATCH14 "):
                    tick, phase, side, player_order = map(int, line.split()[1:])
                    if phase == 2:
                        order.setdefault(tick, {})[side] = player_order
            results[name] = {"trace": original, "order": [[order[row["tick"]][slot] for slot in (1, 2)]
                                                          for row in original["frames"]]}
    output.write_text(json.dumps(results, indent=2) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    capture(args.build.resolve(), args.output)
