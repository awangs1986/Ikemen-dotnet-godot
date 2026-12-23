"""Record original battle snapshots, round decisions, get-up probes and a complete two-round match."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from cases import CASES, REFERENCE, prepare


def record(build, name):
    with tempfile.TemporaryDirectory(prefix="round-capture-") as tmp:
        folder = Path(tmp)
        game, inputs, trace = folder / "game", folder / "input.json", folder / "go.json"
        tape, limit = prepare(game, name)
        inputs.write_text(json.dumps(tape) + "\n")
        proc = subprocess.run([sys.executable, str(REFERENCE / "reference.py"), "record", "--build", str(build), "--fixture",
                               str(game), "--input", str(inputs), "--output", str(trace)], capture_output=True, text=True)
        if proc.returncode:
            raise RuntimeError(f"{name}: {proc.stderr[-1800:]}\n{proc.stdout[-1500:]}")
        battle = json.loads(trace.read_bytes())
        rounds = [json.loads(line[8:]) for line in proc.stdout.splitlines() if line.startswith("ROUND20 ")]
        if len(rounds) != len(battle["frames"]) or len(rounds) != len(tape["inputs"]):
            raise ValueError(f"{name}: incomplete original round data")
        return {"case": name, "round_ticks": limit, "tape": tape, "provenance": battle["provenance"]}, list(zip(battle["frames"], rounds))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--jobs", type=int, default=2)
    parser.add_argument("--case", choices=CASES, action="append")
    args = parser.parse_args()
    names = args.case or list(CASES)
    with ThreadPoolExecutor(max_workers=args.jobs) as pool:
        matches = list(pool.map(lambda name: record(args.build.resolve(), name), names))
    with args.output.open("x", encoding="utf-8", newline="\n") as out:
        for header, frames in matches:
            out.write(json.dumps(header, separators=(",", ":")) + "\n")
            for battle, round_frame in frames:
                out.write(json.dumps({"battle": battle, "round": round_frame}, separators=(",", ":")) + "\n")
