"""Record contact order, raw engine frames and hit memory from real matches."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from cases import CASES, REFERENCE, prepare

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("--build", type=Path, required=True)
parser.add_argument("--output", type=Path, required=True)
args = parser.parse_args()
report = {}
def signed_integer(token):
    return -0.0 if token == "-0" else int(token)


for name in CASES:
    with tempfile.TemporaryDirectory() as directory:
        work = Path(directory)
        tape = work / "input.json"
        tape.write_text(json.dumps(prepare(work / "game", name)) + "\n")
        trace = work / "trace.json"
        run = subprocess.run([sys.executable, str(REFERENCE / "reference.py"), "record", "--build",
            str(args.build.resolve()), "--fixture", str(work / "game"), "--input", str(tape),
            "--output", str(trace)], capture_output=True, text=True, timeout=55)
        if run.returncode:
            raise RuntimeError(name + ": " + (run.stdout + run.stderr)[-3000:])
        result = json.loads(trace.read_bytes(), parse_int=signed_integer)
        players, events = {}, {}
        for line in run.stdout.splitlines():
            if line.startswith("HIT18_"):
                tag, body = line.split(" ", 1)
                data = json.loads(body, parse_int=signed_integer)
                tick = data.pop("tick")
                (players if tag == "HIT18_PLAYER" else events).setdefault(tick, []).append(data)
        for f in result["frames"]:
            f["hit_memory"] = players[f["tick"]]
            f["contacts"] = events.get(f["tick"], [])
            assert [p["slot"] for p in f["hit_memory"]] == [1, 2]
        report[name] = result
with args.output.open("w") as file:
    # One independently readable engine tick per line, including its ordered contacts.
    file.write("{\n")
    for i, (name, value) in enumerate(report.items()):
        file.write(f'  "{name}": {{"provenance": ' + json.dumps(value["provenance"], sort_keys=True) + ', "frames": [\n')
        file.write(",\n".join("    " + json.dumps(f, separators=(",", ":")) for f in value["frames"]))
        file.write("\n  ]}" + ("," if i+1 < len(report) else "") + "\n")
    file.write("}\n")
