"""Audit T62-A04 evidence from an official Linux Godot run without claiming Go/Windows parity."""
import argparse
import hashlib
from itertools import product
import json
from pathlib import Path, PurePosixPath
from zipfile import ZipFile

ROSTER = ("kfm_zss", "kfm720", "kfm_zaxis")
COMMON_STATES = (150, 152, 154, 155, 5081, 5100, 5110, 5120)


def require(condition, message):
    if not condition:
        raise ValueError(message)


def digest(file):
    with file.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def document(file):
    return json.loads(file.read_bytes())


def audit(archive, lock, batch, core):
    locked = document(lock)
    pinned = digest(archive)
    require(pinned == locked["archives"]["windows-x64"]["sha256"], "Official archive digest differs from the lock.")
    actual_core = digest(core)
    matrix = document(batch / "matrix/receipt.json")
    arcade = document(batch / "final.json")
    require(matrix["stock_archive_sha256"] == arcade["archive_sha256"] == pinned, "Archive changed between paths.")
    require(matrix["core_sha256"] == arcade["executables"]["Ikemen.Core.dll"] == actual_core,
            "Roster and Arcade evidence use different Core assemblies.")
    require(set(matrix["cases"]) == {f"{a}-vs-{b}" for a, b in product(ROSTER, repeat=2)},
            "Missing or extra ordered roster pairs.")

    members = {}
    code_extensions = {".cmd", ".cns", ".def", ".st", ".zss", ".const", ".dat"}
    with ZipFile(archive) as stock:
        for item in stock.infolist():
            name = PurePosixPath(item.filename)
            parts = name.parts
            fighter = len(parts) >= 3 and parts[0] == "chars" and parts[1] in ROSTER
            data = len(parts) >= 2 and parts[0] == "data" and name.suffix.lower() in code_extensions
            if (fighter or data) and not item.is_dir():
                require(not name.is_absolute() and ".." not in parts and item.filename not in members,
                        f"Unsafe or duplicate official asset entry: {item.filename}")
                with stock.open(item) as stream:
                    members[item.filename] = hashlib.file_digest(stream, "sha256").hexdigest()
    require(all(f"chars/{name}/{name}.def" in members for name in ROSTER) and "data/select.def" in members,
            "Expected stock roster or fighter definitions missing.")

    require(set(arcade["cases"]) == {"final-win-a", "final-win-b", "final-without-knee"},
            "Arcade positive/negative set differs.")
    for label, case in arcade["cases"].items():
        path = batch / label
        require(case["exit"] == 0 and case["completion"] == "complete", f"Arcade path did not complete: {label}")
        require(digest(path / "trace.json") == case["trace_sha256"], f"Arcade trace changed: {label}")
        require(digest(path / "scenario.json") == case["scenario_sha256"], f"Arcade input changed: {label}")
        require(case["roster_sha256"] == members["data/select.def"], f"Arcade used a different roster: {label}")
        for name, expected in members.items():
            require(digest(path / "game" / name) == expected, f"Official file changed: {label}/{name}")

    paths = {str(state): [] for state in COMMON_STATES}
    observed = {name: set() for name in ROSTER}
    for label, case in sorted(matrix["cases"].items()):
        require(case["status"] == "pass", f"Candidate roster path failed: {label}")
        path = batch / "matrix" / label
        trace = path / "candidate.trace.json"
        require(digest(trace) == case["trace_sha256"], f"Candidate trace changed: {label}")
        frames = document(trace)["frames"]
        require(len(frames) == case["frames"] and [f["frame"] for f in frames] == list(range(len(frames))),
                f"Non-contiguous candidate frame capture: {label}")
        seen = set()
        for frame in frames:
            for slot, (name, player) in enumerate(zip(case["fighters"], frame["players"], strict=True), 1):
                state = player["state"]
                observed[name].add(state)
                if state in COMMON_STATES and (slot, state) not in seen:
                    seen.add((slot, state))
                    paths[str(state)].append({"match": label, "character": name, "slot": slot,
                                              "frame": frame["frame"], "tick": frame["tick"],
                                              "life": player["life"], "input": frame["input"]})
    return {"schema": 1, "scope": "same Linux candidate, stock asset identity and observed states",
            "archive_sha256": pinned, "core_sha256": actual_core, "go_reference_run": False, "windows_devices_run": False,
            "source_identity": {"files": members, "arcade_paths": sorted(arcade["cases"])},
            "candidate_observed_states": {name: sorted(states) for name, states in observed.items()},
            "candidate_common_state_witnesses": paths,
            "candidate_common_states_not_observed": [int(state) for state, rows in paths.items() if not rows],
            "t62_a04_signed_off": False}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for argument in ("archive", "lock", "batch", "core", "output"):
        parser.add_argument(f"--{argument}", type=Path, required=True)
    args = parser.parse_args()
    try:
        result = audit(args.archive, args.lock, args.batch, args.core)
        args.output.write_text(json.dumps(result, indent=2) + "\n")
    except (ValueError, KeyError, OSError) as error:
        parser.exit(2, f"{error}\n")
    print("PASS T62 same-candidate stock identity and trace-scope audit")


if __name__ == "__main__":
    main()
