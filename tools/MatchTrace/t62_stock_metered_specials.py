"""Verify the official fighters' digitally triggered EX and super meter gates in the current Linux candidate."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path, PurePosixPath
import shutil
import subprocess
from zipfile import ZipFile

FIGHTERS = ("kfm720", "kfm_zss", "kfm_zaxis")
# Exact quarter-circles/double taps are sent by the same public input route
# in all cases; the number of preceding ordinary blows selects meter level.
MOVES = {
    1020: (("D", "DF", "F"), 384, 330),
    1070: (("F", "N", "F"), 48, 330),
    1120: (("F", "D", "DF"), 384, 330),
    1220: (("D", "DB", "B"), 384, 330),
    1420: (("D", "DF", "F"), 48, 330),
    3000: (("D", "DF", "F") * 2, 128, 1000),
    3050: (("D", "DB", "B") * 2, 128, 1000),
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
        output = args.output / f"{name}-p{slot}-{state}-{'enough' if positive else 'short'}"
        output.mkdir()
        forward, back = (8, 4) if slot == 1 else (4, 8)
        masks = {"D": 2, "F": forward, "B": back, "DF": 2|forward, "DB": 2|back, "N": 0}
        directions, attack, cost = MOVES[state]
        charges = (5 if cost == 330 else 16) + int(positive)
        offset = 18 + charges * 56
        rows = [[0, 0] for _ in range(offset+155)]
        for i in range(charges):
            for j, value in enumerate((2, 2|back, back, back|256)):
                rows[18+i*56+j][slot-1] = value
        for i, direction in enumerate(directions):
            rows[offset+i][slot-1] = masks[direction]
        cast = offset+len(directions)
        rows[cast][slot-1] = masks[directions[-1]] | attack
        tape, trace, detail = (output/x for x in ("input.json", "trace.json", "detail.json"))
        tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": rows}) + "\n")
        fighter = f"chars/{name}/{name}.def"
        command = [args.dotnet, args.matchtrace, "--root", game, "--p1", fighter, "--p2", fighter,
                   "--stage", "stages/kfm.def", "--fight", "data/fight.def", "--config", "stock-config.ini",
                   "--input", tape, "--output", trace, "--details", detail]
        with (output/"run.log").open("wb") as log:
            subprocess.run(command, stdout=log, stderr=subprocess.STDOUT, timeout=25, check=True)
        frames = json.loads(detail.read_bytes())
        verify([f["tick"] for f in frames] == list(range(207, 207+len(rows))), f"Missing ticks: {output.name}")
        actor = f"player{slot}"
        samples = [f[actor] for f in frames]
        power = [a["hit"]["power"] for a in samples]
        verify(power[0] == 0 and power[offset-1] == charges*60, f"Charge came from the wrong setup: {output.name}")
        verify(all(power[21+i*56] == 60*(i+1) and samples[21+i*56]["state"] == 1210
                   for i in range(charges)), f"Expected one actual 60-point blow per charge: {output.name}")
        metered_entries = [(207+i, a["state"]) for i, a in enumerate(samples)
                           if a["state"] in MOVES and (i == 0 or samples[i-1]["state"] != a["state"])]
        verify(metered_entries == ([(207+cast, state)] if positive else []),
               f"Wrong metered entry: {output.name} {metered_entries}")
        debits = [(207+i, power[i-1]-power[i]) for i in range(offset, len(power)) if power[i] < power[i-1]]
        if positive:
            debit_delay = {3000:4, 3050:1}.get(state, 0)
            verify(debits == [(207+cast+debit_delay, cost)] and power[-1] == charges*60-cost,
                   f"Wrong meter debit: {output.name} {debits}")
            verify(samples[-1]["state"] == 0 and samples[-1]["control"], f"Did not recover: {output.name}")
        else:
            verify(not debits and samples[cast]["state"] not in MOVES, f"Underfunded move consumed meter: {output.name}")
        print(f"PASS {output.name}", flush=True)
        return {"name": output.name, "frames": len(frames), "cast_tick": 207+cast,
                "meter_before": power[offset-1], "meter_after": power[-1], "debits": debits,
                "metered_entries": metered_entries, "observed_cast_state": samples[cast]["state"],
                "input_sha256": sha(tape), "detail_sha256": sha(detail), "trace_sha256": sha(trace)}

    jobs = [(name, slot, state, allowed) for name in FIGHTERS for state in MOVES
            for slot in (1, 2) for allowed in (False, True)]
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
