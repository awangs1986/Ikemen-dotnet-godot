"""Test controller limits and high-slot direction/confirm in the synchronized replay menu."""
import argparse
import gzip
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile

from check_coop_replay_slots import NAVIGATION, PROFILE


SAMPLE = Path(__file__).resolve().parents[1]
TAPE = Path(__file__).with_name("team-versus-replays") / "simul-ordered.replay.gz"
CASES = {
    "base": (4, 1, "confirm"),
    "confirm-3": (4, 3, "confirm"),
    "confirm-5": (4, 5, "confirm"),
    "local-2-confirm-3": (2, 3, "confirm"),
    "local-8-confirm-5": (8, 5, "confirm"),
    "down-1": (4, 1, "down"),
    "down-3": (4, 3, "down"),
    "axis-3": (4, 3, "axis"),
}


def edited_tape(slot, action):
    wire = bytearray(gzip.decompress(TAPE.read_bytes()))
    first = 14 + struct.unpack_from("<I", wire, 10)[0]
    assert wire[first:first + 8] == b"IKRPLSYN"
    for tick in range(32, 38):
        start = first + 16 + tick * 64
        assert wire[start:start + 8] == bytes([16, 0, 0, 0, 0, 0, 0, 0])
        wire[start] = 0
        target = start + (slot - 1) * 8
        assert wire[target:target + 8] == bytes(8)
        if action == "axis":
            wire[target + 3] = 80
        else:
            wire[target] = 16 if action == "confirm" else 2
    if action != "confirm":
        for tick in range(64, 68):
            target = first + 16 + tick * 64 + (slot - 1) * 8
            assert wire[target:target + 8] == bytes(8)
            wire[target] = 16
    return bytes(wire)


def run_game(sample, godot, original, root, config, wire, spec):
    game = root / "game"
    shutil.copytree(original, game, ignore=shutil.ignore_patterns("save", "debug"))
    tape = game / "save/replays/coop-reference.replay"
    tape.parent.mkdir(parents=True)
    tape.write_bytes(wire)
    ini = game / "save/config.ini"
    ini.write_text(config, encoding="utf-8", newline="\n")
    scenario, trace = root / "scenario.json", root / "trace.json"
    scenario.write_text(json.dumps(spec), encoding="utf-8")
    home = root / "home"
    config_dir, cache, data = (home / d for d in ("config", "cache", "data"))
    for folder in (config_dir, cache, data):
        folder.mkdir(parents=True)
    env = dict(os.environ, HOME=str(home), XDG_CONFIG_HOME=str(config_dir), XDG_CACHE_HOME=str(cache),
               XDG_DATA_HOME=str(data), IKEMEN_ACCEPTANCE_SCENARIO=str(scenario),
               IKEMEN_ACCEPTANCE_TRACE=str(trace))
    result = subprocess.run([godot, "--headless", "--single-threaded-scene", "--fixed-fps", "60",
                             "--path", str(sample), "--", "--ikemen-root", str(game), "-nojoy"],
                            capture_output=True, text=True, env=env, timeout=100)
    assert result.returncode == 0, result.stdout + result.stderr
    assert tape.read_bytes() == wire and ini.read_bytes() == config.encode()
    return json.loads(trace.read_bytes()), result.stdout


def read_case(godot, original, path, case):
    players, slot, action = CASES[case]
    config = PROFILE.replace("Motif = data/ikemen1/netplay-test.def", f"Players = {players}")
    trace, text = run_game(SAMPLE, godot, original, path, config, edited_tape(slot, action), {
        "schema": 1, "id": "stock-server-menu-" + case, "entry": "game", "seed": 1729,
        "ui_from_startup": True, "limits": {"battle": 1200, "ui": 8500},
        "input": [{"domain": "ui", "tick": t, "players": [b, 0]} for t, b in NAVIGATION],
        "stop": {"domain": "ui", "tick": 760},
    })
    assert trace["completion"] == "complete" and "Replay stopped:" not in text
    seen = [e["tick"] for e in trace["events"] if e["key"] == "selection-open"]
    if case in ("base", "confirm-3", "local-8-confirm-5"):
        assert seen == [659], seen
    elif case in ("confirm-5", "local-2-confirm-3"):
        assert seen == [], seen
    print(f"PASS synchronized menu {case}: selection {seen}", flush=True)
    return seen


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--original", type=Path, required=True, help="Frozen prepared original game asset tree")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-server-menu-slots-") as folder:
        root = Path(folder)
        results = {case: read_case(args.godot, args.original, root / case, case) for case in CASES}
        assert results["down-1"] and results["down-1"] == results["down-3"] == results["axis-3"]


if __name__ == "__main__":
    main()
