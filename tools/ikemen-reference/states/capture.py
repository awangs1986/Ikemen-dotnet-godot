"""Capture ordinary Go matches with observation-only post-state CNS logging."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from cases import CASES, REFERENCE, inputs, prepare


def capture(build, output):
    result = {}
    for name in CASES:
        with tempfile.TemporaryDirectory() as temporary:
            tmp = Path(temporary)
            game = tmp / "game"
            prepare(game, name, observe=True)
            tape, trace = tmp / "input.json", tmp / "trace.json"
            tape.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": inputs(name)}))
            run = subprocess.run([sys.executable, str(REFERENCE / "reference.py"), "record", "--build", str(build),
                                  "--fixture", str(game), "--input", str(tape), "--output", str(trace)],
                                 capture_output=True, text=True, timeout=45)
            if run.returncode:
                raise RuntimeError(run.stdout[-2000:] + run.stderr[-2000:])
            original = json.loads(trace.read_text())
            logged = {}
            for line in run.stdout.splitlines():
                if not line.startswith("CNS13 "):
                    continue
                _, tick, mode, state, time, anim, ctrl, vx, vy, vz = line.split()
                logged[int(tick)] = {"roundState": int(mode), "state": int(state), "time": int(time),
                                     "action": int(anim), "control": bool(int(ctrl)),
                                     "velocityX": float(vx), "velocityY": float(vy), "velocityZ": float(vz)}
            start = original["frames"][0]["tick"]
            preroll = [logged[t]["roundState"] for t in range(start)]
            rows = []
            for frame in original["frames"]:
                player = frame["players"][0]
                measured = logged[frame["tick"]]
                assert (measured["state"], measured["time"] + 1, measured["action"]) == (
                    player["state"], player["state_time"], player["action"])
                rows.append({**measured, "time": player["state_time"], "input": frame["input"][0],
                             "airElement": player["air_element"], "elementTime": player["air_element_time"],
                             "drawElement": player["draw_element"]})
            result[name] = {"preroll": preroll, "frames": rows, "provenance": original["provenance"]}
    output.write_text(json.dumps(result, indent=2) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    capture(args.build.resolve(), args.output)
