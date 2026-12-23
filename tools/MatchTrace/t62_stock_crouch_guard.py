"""Verify the official fighters' crouching guard-hit and recovery path in the current Linux candidate."""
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
        name, slot, stance = job
        output = args.output / f"{name}-p{slot}-{stance}"
        output.mkdir()
        crouch = FIGHTERS[name]
        attack_slot, guard_slot = slot-1, 2-slot
        forward = 8 if slot == 1 else 4
        rows = [[0, 0] for _ in range(155)]
        for i in range(2, 71):
            rows[i][attack_slot] = forward
        for i in range(71, 76):
            rows[i][attack_slot] = crouch | (32 if i == 74 else 0)
        if stance != "neutral":
            # The attacker's forward direction is the defender's back direction.
            for i in range(74, 132):
                rows[i][guard_slot] = forward | (crouch if stance == "crouching" else 0)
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
        guarded = stance == "crouching"
        verify([f["tick"] for f in frames] == list(range(207, 362)), f"Invalid ticks: {output.name}")
        verify(by_tick[281][actor]["state"] == 440, f"Wrong low attack: {output.name}")
        hits = [(f["tick"], h["attacker"], h["target"], h["guarded"]) for f in frames for h in f["contacts"]]
        verify(hits == [(290, slot, 3-slot, guarded)], f"Unexpected contacts: {output.name} {hits}")
        if guarded:
            expected = [(283, 131), (290, 152), (303, 153), (343, 0)]
            verify(all(by_tick[t][defender]["life"] == by_tick[207][defender]["life"] for t in by_tick),
                   f"Blocked low normal caused damage: {output.name}")
        else:
            expected = [(290, 5070), (303, 5071), (321, 5110)]
            verify(by_tick[321][defender]["life"] < by_tick[207][defender]["life"] and
                   all(f[defender]["state"] not in (152, 153) for f in frames),
                   f"Low attack must hit standing or neutral defender: {output.name}")
            if stance == "standing":
                expected.insert(0, (283, 130))
        for tick, state in expected:
            verify(by_tick[tick][defender]["state"] == state, f"Missing state {state} at {tick}: {output.name}")
        print(f"PASS {output.name}", flush=True)
        return {"name": output.name, "hits": hits, "frames": len(frames), "defender_checkpoints": expected,
                "life_initial": by_tick[207][defender]["life"], "life_final": frames[-1][defender]["life"],
                "input_sha256": sha(tape), "detail_sha256": sha(detail), "trace_sha256": sha(trace)}

    jobs = [(name, slot, stance) for name in FIGHTERS for slot in (1, 2)
            for stance in ("crouching", "standing", "neutral")]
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
