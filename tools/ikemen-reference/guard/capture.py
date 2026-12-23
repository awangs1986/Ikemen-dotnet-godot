"""Record base matches and fresh one-button probes from the pinned Go observer."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import json
from pathlib import Path
import subprocess
import sys
import tempfile

from cases import CASES, FIRST_ACTIVE, PROBE_BUTTON, PROBE_CASES, PROBE_STATE, prepare

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parents[1] / "MatchTrace"))
from probe_action import scan, first_action


def load(text):
    return json.loads(text, parse_int=lambda t: -0.0 if t == "-0" else int(t))


def record(build, work, tape):
    game = work / "game"
    source = work / "input.json"
    trace = work / "original.json"
    source.write_bytes((json.dumps(tape) + "\n").encode())
    proc = subprocess.run([sys.executable, HERE.parent / "reference.py", "record", "--build", build,
                           "--fixture", game, "--input", source, "--output", trace], capture_output=True,
                          text=True, timeout=55)
    if proc.returncode:
        raise RuntimeError((proc.stdout + proc.stderr)[-3500:])
    data = load(trace.read_bytes())
    memory, contacts, guards = {}, {}, {}
    for line in proc.stdout.splitlines():
        tag, _, body = line.partition(" ")
        if tag not in ("HIT18_PLAYER", "HIT18_CONTACT", "GUARD19"):
            continue
        obj = load(body)
        tick = obj.pop("tick")
        if tag == "GUARD19":
            guards[tick] = obj["players"]
        else:
            (memory if tag == "HIT18_PLAYER" else contacts).setdefault(tick, []).append(obj)
    for frame in data["frames"]:
        tick = frame["tick"]
        frame["hit_memory"], frame["contacts"], frame["guard_state"] = memory[tick], contacts.get(tick, []), guards[tick]
    return data


def capture(build, name):
    with tempfile.TemporaryDirectory() as folder:
        work = Path(folder)
        tape = prepare(work / "game", name)
        baseline = record(build, work, tape)
        result = {"tape": tape, "provenance": baseline["provenance"], "frames": baseline["frames"]}
        if name in PROBE_CASES:
            def branch(changed):
                rows = record(build, work, changed)["frames"]
                return [[(p["state"], p["action"], extra["ctrl"]) for p, extra in zip(f["players"], f["guard_state"])] for f in rows]
            trials = scan(tape, branch, PROBE_STATE, PROBE_BUTTON, FIRST_ACTIVE if name == "whiff" else FIRST_ACTIVE + 1, 27)
            p1, p2 = first_action(trials, 1), first_action(trials, 2)
            if p1 is None or p2 is None:
                raise ValueError(f"Extend the probe window: {name} {p1=} {p2=}")
            result["probes"] = {"p1": p1, "p2": p2, "advantage": p2 - p1, "trials": trials}
        return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--jobs", type=int, default=2)
    parser.add_argument("--case", action="append", choices=CASES, help="Record only the named case; repeatable.")
    args = parser.parse_args()
    selected = args.case or CASES
    with ThreadPoolExecutor(max_workers=args.jobs) as pool:
        contents = dict(zip(selected, pool.map(lambda name: capture(args.build.resolve(), name), selected)))
    with args.output.open("x", encoding="utf-8", newline="\n") as file:
        for key, value in contents.items():
            file.write(json.dumps({"case": key, "provenance": value["provenance"], "tape": value["tape"]}, separators=(",", ":")) + "\n")
            for frame in value["frames"]:
                file.write(json.dumps({"frame": frame}, separators=(",", ":")) + "\n")
            if "probes" in value:
                file.write(json.dumps({"probes": value["probes"]}, separators=(",", ":")) + "\n")
