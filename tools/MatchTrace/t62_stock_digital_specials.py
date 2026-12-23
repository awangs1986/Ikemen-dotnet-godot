"""Verify the official fighters' unmetered digital special moves in the current Linux candidate."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path, PurePosixPath
import shutil
import subprocess
from zipfile import ZipFile

FIGHTERS = ("kfm720", "kfm_zss", "kfm_zaxis")
# State, directions, attack bit, recovery tick. Separate cardinal and button
# edges; the receiver gets no inputs. Metered/analog paths are distinct tests.
MOVES = {
    1000: (("D", "DF", "F"), 128, 261),
    1010: (("D", "DF", "F"), 256, 266),
    1050: (("F", "N", "F"), 16, 274),
    1060: (("F", "N", "F"), 32, 281),
    1100: (("F", "D", "DF"), 128, 259),
    1110: (("F", "D", "DF"), 256, 266),
    1200: (("D", "DB", "B"), 128, 259),
    1210: (("D", "DB", "B"), 256, 264),
    1400: (("D", "DF", "F"), 16, 258),
    1410: (("D", "DF", "F"), 32, 262),
}
ROOTS = {"chars", "data", "external", "font", "sound", "stages", "video"}


def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def verify(ok, explanation):
    if not ok:
        raise ValueError(explanation)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    for key in ("archive", "lock", "config", "dotnet", "matchtrace", "output"):
        parser.add_argument("--" + key, required=True, type=lambda p: Path(p).resolve())
    args = parser.parse_args()
    digest = sha(args.archive)
    lock = json.loads(args.lock.read_bytes())
    verify(digest == lock["archives"]["windows-x64"]["sha256"], "Wrong official archive")
    core = args.matchtrace.with_name("Ikemen.Core.dll")
    core_digest, tool_digest = sha(core), sha(args.matchtrace)
    args.output.mkdir()
    game = args.output / "game"
    game.mkdir()
    files = {}
    with ZipFile(args.archive) as z:
        for item in z.infolist():
            path = PurePosixPath(item.filename)
            if not path.parts or path.parts[0] not in ROOTS or item.is_dir():
                continue
            verify(not path.is_absolute() and ".." not in path.parts and path not in files, f"Invalid member {path}")
            z.extract(item, game)
            with z.open(item) as stream:
                files[path] = hashlib.file_digest(stream, "sha256").hexdigest()
    shutil.copyfile(args.config, game / "stock-config.ini")

    def case(job):
        name, slot, state, positive = job
        output = args.output / f"{name}-p{slot}-{state}-{'motion' if positive else 'no-button'}"
        output.mkdir()
        forward, back = (8, 4) if slot == 1 else (4, 8)
        masks = {"D": 2, "F": forward, "B": back, "DF": 2|forward, "DB": 2|back, "N": 0}
        directions, attack, recovery = MOVES[state]
        if name == "kfm_zaxis":
            recovery = {1200: 263, 1210: 271}.get(state, recovery)
        rows = [[0, 0] for _ in range(110)]
        for offset, direction in enumerate(directions):
            rows[18+offset][slot-1] = masks[direction]
        rows[21][slot-1] = masks[directions[-1]] | (attack if positive else 0)
        tape, trace, detail = (output/x for x in ("input.json", "trace.json", "detail.json"))
        tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": rows}) + "\n")
        fighter = f"chars/{name}/{name}.def"
        command = [args.dotnet, args.matchtrace, "--root", game, "--p1", fighter, "--p2", fighter,
                   "--stage", "stages/kfm.def", "--fight", "data/fight.def", "--config", "stock-config.ini",
                   "--input", tape, "--output", trace, "--details", detail]
        with (output/"run.log").open("wb") as log:
            subprocess.run(command, stdout=log, stderr=subprocess.STDOUT, timeout=25, check=True)
        frames = json.loads(detail.read_bytes())
        verify([f["tick"] for f in frames] == list(range(207, 317)), f"Missing ticks: {output.name}")
        actor = f"player{slot}"
        path = [(f["tick"], f[actor]["state"]) for i, f in enumerate(frames)
                if i == 0 or frames[i-1][actor]["state"] != f[actor]["state"]]
        entered = [(tick, s) for tick, s in path if s in MOVES]
        verify(entered == ([(228, state)] if positive else []), f"Unexpected special entry: {output.name} {path}")
        if positive:
            verify((recovery, 0) in path, f"Special did not recover to idle: {output.name} {path}")
        print(f"PASS {output.name}", flush=True)
        return {"name": output.name, "states": path, "frames": len(frames), "input_sha256": sha(tape),
                "detail_sha256": sha(detail), "trace_sha256": sha(trace)}

    jobs = [(name, slot, state, True) for name in FIGHTERS for state in MOVES for slot in (1, 2)]
    # Representative button-removed control for each of the five motion families.
    jobs += [(name, 1, state, False) for name in FIGHTERS for state in (1000, 1050, 1100, 1200, 1400)]
    with ThreadPoolExecutor(max_workers=4) as pool:
        results = list(pool.map(case, jobs))
    verify(core_digest == sha(core) and tool_digest == sha(args.matchtrace), "Candidate changed during run")
    for file, expected in files.items():
        verify(sha(game / file) == expected, f"Stock asset changed: {file}")
    (args.output/"receipt.json").write_text(json.dumps({
        "scope":"fresh Linux candidate; original stock assets; no fixed Go or Windows execution",
        "archive_sha256":digest, "stock_members":len(files), "config_sha256":sha(args.config),
        "core_sha256":core_digest, "matchtrace_sha256":tool_digest, "cases":results,
    }, indent=2) + "\n")


if __name__ == "__main__":
    main()
