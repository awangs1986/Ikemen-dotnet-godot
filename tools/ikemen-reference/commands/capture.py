"""Read state-time input counters and command triggers from the pinned, running Go match."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent
ROSTER = Path("chars/reference-walker")
DEF = ROSTER / "reference-walker.def"
CASES = json.loads((HERE / "cases.json").read_text())
NAMES = CASES["names"]
COUNTERS = CASES["counters"]
OPPOSING_INPUTS = [
    [12, 12], [4, 4], [12, 12], [12, 12], [12, 12], [12, 12],
    [8, 4], [12, 12], [0, 0], [15, 15], [5, 10], [15, 15], [10, 5],
    [15, 15], [0, 0], [15, 15], [16, 16],
]
OPPOSING_CASES = {f"opposing-directions-{mode}": OPPOSING_INPUTS for mode in range(5)}


def prepare(directory, name):
    shutil.copytree(ROOT / "fixture", directory)
    text = (HERE / "commands.cmd").read_text()
    if name == "changed-limits":
        text = text.replace("time = 4\nbuffer.time = 3", "time = 5\nbuffer.time = 1")
    if name == "legacy-invalid-symbol":
        text = text.replace("command = D, DF, F, a", "command = D, DF, @, a")
    if name in OPPOSING_CASES:
        mode = int(name.rsplit("-", 1)[1])
        with (directory / "reference/config.ini").open("a") as config:
            config.write(f"\n[Input]\nSOCDResolution = {mode}\n")
    # Use CNS evaluated by the real engine. The display controllers only observe.
    def logger(prefix, expressions):
        fmt = " ".join(["%d"] * (2 + len(expressions)))
        args = ", ".join(["TeamSide", "GameTime", *expressions])
        return f'[State -2, {prefix}]\ntype = PrintToConsole\ntrigger1 = RoundState = 2\ntext = "CMD12_{prefix} {fmt}"\nparams = {args}\n'

    commands = [f'ifelse(command = "{key}", 1, 0)' for key in NAMES]
    text += "\n[Statedef -2]\n" + logger("names", commands)
    text += logger("memory", [f"InputTime({key})" for key in COUNTERS])
    if name == "switch-sides" or name in OPPOSING_CASES:
        text += ("\n[State -2, exchange positions]\ntype = PosSet\n"
                 "trigger1 = GameTime = 7\nx = ifelse(TeamSide = 1, 60, -60)\n")
    (directory / ROSTER / "walker.cmd").write_text(text)
    return hashlib.sha256((directory / ROSTER / "walker.cmd").read_bytes()).hexdigest()


def capture(build, output, cases):
    result = {}
    for name, inputs in cases.items():
        with tempfile.TemporaryDirectory() as fresh:
            temp = Path(fresh)
            fixture = temp / "game"
            cmd_hash = prepare(fixture, name)
            tape, trace = temp / "tape.json", temp / "trace.json"
            tape.write_text(json.dumps({"schema": 1, "seed": 1729, "inputs": inputs}))
            run = subprocess.run([sys.executable, str(ROOT / "reference.py"), "record", "--build", str(build),
                                  "--fixture", str(fixture), "--input", str(tape), "--output", str(trace)],
                                 text=True, capture_output=True, timeout=50)
            if run.returncode:
                raise RuntimeError(run.stdout[-1600:] + run.stderr[-1600:])
            report = json.loads(trace.read_bytes())
            players = [{}, {}]
            for line in run.stdout.splitlines():
                if not line.startswith("CMD12_"):
                    continue
                label, side, time, *raw = line.split()
                fields = list(map(int, raw))
                player = players[int(side) - 1].setdefault(int(time), {})
                if label == "CMD12_names":
                    if len(fields) != len(NAMES):
                        raise ValueError(line)
                    player["active"] = [key for key, active in zip(NAMES, fields) if active]
                elif label == "CMD12_memory":
                    if len(fields) != len(COUNTERS):
                        raise ValueError(line)
                    player["memory"] = fields
            ticks = sorted(players[0])
            if ticks != sorted(players[1]) or len(ticks) != len(inputs):
                raise ValueError(f"{name}: sampled {ticks}, wanted {len(inputs)} frames. {run.stdout[-1200:]}")
            frames = []
            for i, time in enumerate(ticks):
                original = report["frames"][i]
                frames.append({"tick": original["tick"], "gameTime": time, "input": original["input"],
                               "facing": [p["facing"] for p in original["players"]],
                               "players": [player[time] for player in players]})
            result[name] = {"cmdSha256": cmd_hash, "frames": frames}
            if name in OPPOSING_CASES:
                result[name]["configSha256"] = report["provenance"]["fixture_files"]["reference/config.ini"]
    evidence = {"upstream": report["provenance"]["upstream_commit"], "binarySha256": report["provenance"]["binary_sha256"],
                "counters": COUNTERS, "cases": result}
    output.write_text(json.dumps(evidence, separators=(",", ":")) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--opposing-directions", action="store_true")
    args = parser.parse_args()
    capture(args.build.resolve(), args.output, OPPOSING_CASES if args.opposing_directions else CASES["cases"])
