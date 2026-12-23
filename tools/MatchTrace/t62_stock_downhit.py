"""Verify the official fighters' downed-hit path in the current Linux candidate."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
from pathlib import Path, PurePosixPath
import shutil
import subprocess
from zipfile import ZipFile

FIGHTERS = {"kfm720": 2, "kfm_zss": 2, "kfm_zaxis": 64}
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
        name, slot, second = job
        output = args.output / f"{name}-p{slot}-{second}"
        output.mkdir()
        crouch = FIGHTERS[name]
        rows = [[0, 0] for _ in range(215)]
        for i in range(2, 71):
            rows[i][slot-1] = 8 if slot == 1 else 4
        for i in range(71, 76):
            rows[i][slot-1] = crouch | (32 if i == 74 else 0)
        if second != "omitted":
            tick = 130 if second == "ground" else 109
            for i in range(tick-2, tick+2):
                rows[i][slot-1] = crouch | (16 if i == tick else 0)
        tape, trace, detail = (output/x for x in ("input.json", "trace.json", "detail.json"))
        tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": rows}) + "\n")
        fighter = f"chars/{name}/{name}.def"
        command = [args.dotnet, args.matchtrace, "--root", game, "--p1", fighter, "--p2", fighter,
                   "--stage", "stages/kfm.def", "--fight", "data/fight.def", "--config", "stock-config.ini",
                   "--input", tape, "--output", trace, "--details", detail]
        with (output/"run.log").open("wb") as log:
            subprocess.run(command, stdout=log, stderr=subprocess.STDOUT, timeout=25, check=True)
        frames = json.loads(detail.read_bytes())
        by_tick = {f["tick"]: f for f in frames}
        actor, defender = f"player{slot}", f"player{3-slot}"
        positive = second == "ground"
        verify(sorted(by_tick) == list(range(207, 422)), f"Missing or duplicate ticks: {output.name}")
        verify(by_tick[281][actor]["state"] == 440 and by_tick[321][defender]["state"] == 5110,
               f"Official sweep did not knock down: {output.name}")
        hits = [(f["tick"], h["attacker"], h["target"], h["guarded"]) for f in frames for h in f["contacts"]]
        expected = [(290, slot, 3-slot, False)] + ([(341, slot, 3-slot, False)] if positive else [])
        verify(hits == expected, f"Unexpected contacts: {output.name} {hits}")
        if positive:
            for tick, state in [(341, 5080), (354, 5081), (377, 5110)]:
                verify(by_tick[tick][defender]["state"] == state, f"Missing state {state}: {output.name}")
            verify(by_tick[337][actor]["state"] == 430 and by_tick[354][defender]["life"] < by_tick[321][defender]["life"],
                   f"Official grounded follow-up did not execute/damage: {output.name}")
        else:
            verify(all(f[defender]["state"] not in (5080, 5081) for f in frames), f"False down-hit: {output.name}")
        result = {"name": output.name, "hits": hits, "frames": len(frames),
                  "first_downed_knockback": 354 if positive else None,
                  "life_after_sweep": by_tick[321][defender]["life"], "life_after_followup": by_tick[354][defender]["life"],
                  "input_sha256": sha(tape), "detail_sha256": sha(detail), "trace_sha256": sha(trace)}
        print(f"PASS {output.name}", flush=True)
        return result

    jobs = [(name, slot, second) for name in FIGHTERS
            for slot, second in ((1, "ground"), (2, "ground"), (1, "omitted"), (1, "early"))]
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
