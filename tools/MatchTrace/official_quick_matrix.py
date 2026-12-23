"""Run the official roster on the built Godot candidate without a display (not Go parity)."""
import argparse
import hashlib
from itertools import product
import json
from pathlib import Path, PurePosixPath
import re
import subprocess
import tempfile
from zipfile import ZipFile

ROOT = Path(__file__).resolve().parents[2]
STOCK_LOCK = ROOT / ".scratch/ikemen-godot-port/upstream/baseline.lock.json"
ROSTER = ("kfm_zss", "kfm720", "kfm_zaxis")
ASSET_ROOTS = {"chars", "data", "external", "font", "sound", "stages", "video"}


def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def unpack_stock(archive, destination):
    with ZipFile(archive) as stock:
        for member in stock.infolist():
            name = PurePosixPath(member.filename)
            if name.parts and name.parts[0] in ASSET_ROOTS and not member.is_dir():
                stock.extract(member, destination)


def run_case(args, left, right, game, folder):
    folder.mkdir()
    trace, stats = folder / "candidate.trace.json", folder / "quick-match.log"
    rounds = folder / "rounds.json"
    command = [args.godot, "--headless", "--audio-driver", "Dummy", "--path", args.project,
               "--fixed-fps", "60", "--", "--ikemen-root", game,
               "-p1", left, "-p2", right, "-s", "stages/kfm.def", "-p1.ai", "8", "-p2.ai", "8",
               "-rounds", "1", "-time", "9", "-log", stats, "-ikemen-seed", str(args.seed), "-ikemen-trace", trace, "-ikemen-rounds", rounds]
    with (folder / "candidate.process.log").open("x", encoding="utf-8") as log:
        process = subprocess.run([str(arg) for arg in command], stdin=subprocess.DEVNULL,
                                 stdout=log, stderr=subprocess.STDOUT, timeout=45)
    if process.returncode:
        raise ValueError(f"Candidate process exited {process.returncode}")
    payload = json.loads(trace.read_bytes())
    frames = payload["frames"]
    if payload["seed"] != args.seed or len(frames) < 2 or [f["frame"] for f in frames] != list(range(len(frames))):
        raise ValueError("Recorded seed, frame numbering or length differs")
    phases = json.loads(rounds.read_bytes())
    if len(phases) != len(frames) or [f["frame"] for f in phases] != list(range(len(frames))):
        raise ValueError("Round evidence is not aligned to candidate frames")
    if frames[0]["round_state"] != 2 or not phases[-1]["match_over"]:
        raise ValueError("Candidate did not enter combat and finish the match")
    keys = [(phase["round"], frame["tick"]) for phase, frame in zip(phases, frames, strict=True)]
    if keys != sorted(set(keys)):
        raise ValueError("Candidate reused a tick within the same round or ran its clock backward")
    damage = [next((f["tick"] for f in frames[1:] if f["players"][slot]["life"] < frames[0]["players"][slot]["life"]), None)
              for slot in (0, 1)]
    log_text = stats.read_text(encoding="utf-8")
    winner = re.search(r'\["WinSide"\] => (-?\d+)', log_text)
    if all(tick is None for tick in damage) or winner is None or '["Rounds"]' not in log_text:
        raise ValueError("No observable damage or completed public result in candidate")
    if re.search(r"(?m)^(ERROR:|Unhandled exception)", (folder / "candidate.process.log").read_text(errors="replace")):
        raise ValueError("Candidate logged an engine error")
    return {"status": "pass", "fighters": [left, right], "clock_span": [frames[0]["tick"], frames[-1]["tick"]],
            "frames": len(frames), "first_damage_ticks": damage, "win_side": int(winner[1]),
            "trace_sha256": sha(trace), "rounds_sha256": sha(rounds), "public_stats_sha256": sha(stats),
            "actual_rounds": phases[-1]["round"]}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", type=lambda path: Path(path).resolve(strict=True), required=True)
    parser.add_argument("--project", type=lambda path: Path(path).resolve(strict=True), required=True)
    parser.add_argument("--archive", type=lambda path: Path(path).resolve(strict=True), required=True)
    parser.add_argument("--core-sha256", required=True)
    parser.add_argument("--output", type=lambda path: Path(path).resolve(), required=True)
    parser.add_argument("--seed", type=int, default=783)
    args = parser.parse_args()
    dll = args.project / ".godot/mono/temp/bin/Debug/Ikemen.Core.dll"
    if sha(dll) != args.core_sha256:
        parser.error("Godot candidate Core differs from the supplied digest")
    recorded = json.loads(STOCK_LOCK.read_bytes())
    archive_hash = sha(args.archive)
    if archive_hash != recorded["archives"]["windows-x64"]["sha256"]:
        parser.error("Stock assets archive does not match the pinned digest")
    args.output.mkdir()
    results = {}
    for left, right in product(ROSTER, repeat=2):
        name = f"{left}-vs-{right}"
        result = args.output / name
        try:
            with tempfile.TemporaryDirectory(prefix="ikemen-stock-") as temp:
                game = Path(temp) / "game"
                unpack_stock(args.archive, game)
                results[name] = run_case(args, left, right, game, result)
        except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError) as error:
            results[name] = {"status": "failed", "fighters": [left, right], "reason": str(error)}
        print(name, results[name]["status"], flush=True)
    if sha(dll) != args.core_sha256:
        raise ValueError("Core changed during the batch")
    report = {"mode": "fresh-candidate-quick-versus", "reference_run": False, "windows_devices_run": False,
              "stock_archive_sha256": archive_hash, "core_sha256": args.core_sha256, "godot_sha256": sha(args.godot),
              "seed": args.seed, "cases": results}
    (args.output / "receipt.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    return int(any(row["status"] != "pass" for row in results.values()))


if __name__ == "__main__":
    raise SystemExit(main())
