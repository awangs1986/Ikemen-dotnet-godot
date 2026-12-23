#!/usr/bin/env python3
"""Exercise the real desktop Quick Versus INI entrance on four isolated demo installs."""

import argparse
import hashlib
import json
from pathlib import Path
import re
import subprocess
import sys

PROJECT = Path(__file__).resolve().parents[1]
SETTINGS = {
    "disabled": (0, 1, 1),
    "detailed": (2, 1, 1),
    "without_digest": (2, 0, 1),
    "controller_fallback": (2, 1, 0),
}
AUDIT = re.compile(r"Offline rollback audit: (\d+) live passes, (\d+) replayed windows, detailed=(True|False)\.")


def run(godot, output, case, frames, detailed, ai):
    game = output / case
    subprocess.run([sys.executable, str(PROJECT / "prepare_duel.py"), str(game)], check=True, capture_output=True)
    config = game / "reference/config.ini"
    text = config.read_text()
    text = re.sub(r"(?m)^Rollback\.(DesyncTestFrames|DesyncTestAI|DesyncTest)[ \t]*=.*(?:\n|$)", "", text)
    assert text.count("[Netplay]") == 1, "fixture is missing its Netplay section"
    config.write_text(text.replace("[Netplay]", f"[Netplay]\nRollback.DesyncTestFrames = {frames}\n"
        f"Rollback.DesyncTest = {detailed}\nRollback.DesyncTestAI = {ai}"))
    command = [godot, "--headless", "--path", str(PROJECT), "--fixed-fps", "60", "res://DesktopGame.tscn",
               "--", "--ikemen-root", str(game), "-config", "reference/config.ini",
               "-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
               "-p1.ai", "8", "-p2.ai", "8", "-time", "3", "-rounds", "1", "-log", "quick-match.log",
               "-ikemen-seed", "783", "-ikemen-trace", "battle.json", "-nosound"]
    (game / "command.json").write_text(json.dumps(command, indent=2) + "\n")
    with (game / "desktop.log").open("w") as log:
        run_status = subprocess.run(command, stdout=log, stderr=subprocess.STDOUT, timeout=35).returncode
    log = (game / "desktop.log").read_text()
    assert run_status == 0 and "ERROR:" not in log, f"{case}: desktop failed; see {game / 'desktop.log'}"
    windows = AUDIT.findall(log)
    if frames and ai:
        assert len(windows) == 1, f"{case}: missing or repeated offline audit receipt"
        passes, repeated, mode = windows[0]
        passes, repeated = int(passes), int(repeated)
        assert repeated > 0 and repeated == passes // frames and mode == str(bool(detailed)), windows
    else:
        assert not windows, f"{case}: offline audit unexpectedly ran"
        assert ("WARNING: Offline rollback audit requires" in log) == bool(frames)
        passes = repeated = 0
    trace_file = game / "battle.json"
    trace = json.loads(trace_file.read_bytes())
    assert trace["seed"] == 783 and len(trace["frames"]) > 100, f"{case}: missing real battle output"
    result = game / "quick-match.log"
    assert result.stat().st_size > 0, f"{case}: missing final settlement"
    return {"exit": run_status, "battle_frames": len(trace["frames"]), "live_passes": passes, "replayed_windows": repeated,
            "detailed": bool(detailed) if repeated else None, "trace_sha256": hashlib.sha256(trace_file.read_bytes()).hexdigest(),
            "result_sha256": hashlib.sha256(result.read_bytes()).hexdigest()}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("godot", help="Godot .NET binary (desktop project must already be built and imported)")
    parser.add_argument("output", type=Path, help="New receipt directory")
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir(parents=True)
    results = {case: run(args.godot, output, case, *settings) for case, settings in SETTINGS.items()}
    enabled = [results[case] for case in ("detailed", "without_digest")]
    assert len({x["trace_sha256"] for x in results.values()}) == 1, "diagnostics changed the fixture battle"
    assert len({x["result_sha256"] for x in results.values()}) == 1, "diagnostics changed the fixture result"
    assert enabled[0]["live_passes"] == enabled[1]["live_passes"]
    assert enabled[0]["replayed_windows"] == enabled[1]["replayed_windows"]
    (output / "summary.json").write_text(json.dumps(results, indent=2) + "\n")
    print(json.dumps(results, indent=2))


if __name__ == "__main__":
    main()
