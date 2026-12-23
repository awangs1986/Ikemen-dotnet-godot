"""Measure the first executable follow-up by injecting a one-tick input into fresh matches."""
import argparse
import hashlib
import json
from pathlib import Path
import subprocess
import tempfile


def state_path(frames, slot, start):
    path = []
    for frame, (state, action, control) in enumerate((f[slot - 1] for f in frames)):
        if frame < start:
            continue
        values = [state, action, control]
        if not path or path[-1][1:] != values:
            path.append([frame, *values])
    return path


def scan(tape, run, state, button, begin, end):
    if not 0 <= begin <= end < len(tape["inputs"]):
        raise ValueError("The probe window must be inside the input tape.")
    if button <= 0 or button > 0x2000 or button & (button - 1):
        raise ValueError("The probe button must be one physical input bit.")
    trials = []
    for slot in (1, 2):
        for tick in range(begin, end + 1):
            inputs = [list(v) for v in tape["inputs"]]
            if inputs[tick][slot - 1] & button or (tick and inputs[tick - 1][slot - 1] & button):
                raise ValueError(f"Probe button is already held for player {slot} at {tick}.")
            inputs[tick][slot - 1] |= button
            branch = {**tape, "inputs": inputs}
            raw = (json.dumps(branch) + "\n").encode()
            frames = run(branch)
            if len(frames) != len(inputs):
                raise ValueError(f"Expected {len(inputs)} states, received {len(frames)}")
            if tick and frames[tick - 1][slot - 1][0] == state:
                raise ValueError("Choose a follow-up state that is not already active.")
            entered = next((i for i in range(tick, len(inputs)) if frames[i][slot - 1][0] == state), None)
            trials.append({"slot": slot, "input_tick": tick, "input_bits": inputs[tick][slot - 1],
                           "tape_sha256": hashlib.sha256(raw).hexdigest(), "entered": entered,
                           "path": state_path(frames, slot, max(0, tick - 1))})
            if entered == tick:
                break
    return trials


def first_action(trials, slot):
    return min((t["entered"] for t in trials if t["slot"] == slot and t["entered"] is not None), default=None)


def match_runner(dotnet, assembly, options, directory):
    def run(tape):
        source, trace, details = [directory / f"{name}.json" for name in ("tape", "trace", "details")]
        source.write_bytes((json.dumps(tape) + "\n").encode())
        subprocess.run([dotnet, assembly, *options, "--input", source, "--output", trace, "--details", details],
                       check=True, capture_output=True, text=True, timeout=45)
        output = json.loads(details.read_bytes())
        return [[(p["state"], p["action"], p["control"]) for p in (f["player1"], f["player2"])] for f in output]
    return run


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--assembly", required=True)
    for key in ("root", "p1", "p2", "stage", "fight", "config", "input", "output"):
        parser.add_argument("--" + key, required=key != "config")
    for key in ("button", "state", "begin", "end"):
        parser.add_argument("--" + key, type=int, required=True)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as directory:
        options = [item for key in ("root", "p1", "p2", "stage", "fight", "config") if getattr(args, key)
                   for item in ("--"+key, getattr(args, key))]
        data = json.loads(Path(args.input).read_bytes())
        trials = scan(data, match_runner(args.dotnet, args.assembly, options, Path(directory)),
                      args.state, args.button, args.begin, args.end)
        p1, p2 = first_action(trials, 1), first_action(trials, 2)
        Path(args.output).write_text(json.dumps({"p1": p1, "p2": p2,
            "advantage": p2 - p1 if p1 is not None and p2 is not None else None, "trials": trials}, indent=2) + "\n")
