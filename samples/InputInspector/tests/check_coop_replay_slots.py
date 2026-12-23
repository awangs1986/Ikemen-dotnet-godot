"""Verify logical player routing and the all-slot action flag of a stock Co-op replay."""
import argparse
import gzip
import hashlib
import json
import os
from pathlib import Path
import shutil
import struct
import subprocess
import tempfile

SAMPLE = Path(__file__).resolve().parents[1]
TAPE = Path(__file__).with_name("cooperative-replays") / "survival-loss.replay.gz"
CASES = {
    "base": None,
    "controller-2": (2, 610, 617, 8),
    "controller-3": (3, 610, 617, 8),
    "intro-3": (3, 2, 2, 16),
}
NAVIGATION = [(230, 2), (255, 2), (280, 2), (305, 2), (330, 2), (390, 16),
              (470, 2), (495, 2), (535, 16), (615, 16)]
PROFILE = """[Config]
FirstRun = 0
Language = en
Motif = data/ikemen1/netplay-test.def
[Video]
GameWidth = 768
GameHeight = 432
WindowWidth = 320
WindowHeight = 180
Fullscreen = 0
VSync = 0
"""


def prepare(original, root, case):
    game = root / "game"
    shutil.copytree(original, game, ignore=shutil.ignore_patterns("save", "debug"))
    title = game / "data/ikemen1/system.def"
    data = title.read_text(encoding="utf-8")
    demo = "[Demo Mode]\nenabled = 1"
    assert data.count(demo) == 1
    title.with_name("netplay-test.def").write_text(data.replace(demo, "[Demo Mode]\nenabled = 0"),
                                                  encoding="utf-8")
    tape = game / "save/replays/coop-reference.replay"
    tape.parent.mkdir(parents=True)
    ini = game / "save/config.ini"
    ini.write_text(PROFILE, encoding="utf-8", newline="\n")
    wire = bytearray(gzip.decompress(TAPE.read_bytes()))
    first = 14 + struct.unpack_from("<I", wire, 10)[0]
    battle = first + 16 + 3997 * 64
    assert wire[first:first + 8] == wire[battle:battle + 8] == b"IKRPLSYN"
    if variant := CASES[case]:
        slot, start, stop, bit = variant
        for tick in range(start, stop + 1):
            offset = battle + 16 + tick * 64 + (slot - 1) * 8
            assert wire[offset:offset + 8] == bytes(8)
            wire[offset] = bit
    tape.write_bytes(wire)
    return game, {tape: bytes(wire), ini: PROFILE.encode()}


def run(godot, original, root, case):
    game, saved = prepare(original, root, case)
    scenario, trace = root / "scenario.json", root / "trace.json"
    scenario.write_text(json.dumps({
        "schema": 1, "id": "stock-coop-" + case, "entry": "game", "seed": 1729,
        "ui_from_startup": True, "limits": {"battle": 1200, "ui": 8500},
        "observe_analog_input": True, "observe_match_lineup": True, "prevent_frame_skip": True,
        "input": [{"domain": "ui", "tick": t, "players": [b, 0]} for t, b in NAVIGATION],
        "stop": {"domain": "battle", "tick": 660},
    }), encoding="utf-8")
    home = root / "home"
    config, cache, data = (home / d for d in ("config", "cache", "data"))
    for folder in (config, cache, data):
        folder.mkdir(parents=True)
    env = dict(os.environ, HOME=str(home), XDG_CONFIG_HOME=str(config), XDG_CACHE_HOME=str(cache),
               XDG_DATA_HOME=str(data), IKEMEN_ACCEPTANCE_SCENARIO=str(scenario),
               IKEMEN_ACCEPTANCE_TRACE=str(trace))
    proc = subprocess.run([godot, "--headless", "--single-threaded-scene", "--fixed-fps", "60",
                           "--path", str(SAMPLE), "--", "--ikemen-root", str(game), "-nojoy"],
                          capture_output=True, text=True, env=env, timeout=120)
    try:
        assert proc.returncode == 0 and "Replay stopped:" not in proc.stdout
        assert "Replay battle rules: mode=netplaysurvivalcoop" in proc.stdout
        assert {p: p.read_bytes() for p in saved} == saved
        v = trace.read_bytes()
        t = json.loads(v)
        assert t["completion"] == "complete"
        events = [e["tick"] for e in t["events"] if e["domain"] == "battle" and e["key"] == "battle-start"]
        assert events == [196 if case == "intro-3" else 392], events
        rows = [r for r in t["observations"] if r["domain"] == "battle" and r["phase"] == "end"]
        assert len(rows) == 661 and rows[610]["tick"] == 610 and rows[610]["values"]["round_state"] == 2
        return rows, hashlib.sha256(v).hexdigest()
    except AssertionError as error:
        raise AssertionError(f"{case}, exit {proc.returncode}\n{proc.stdout}\n{proc.stderr}") from error


def check(godot, original, directory):
    base, digest = run(godot, original, directory / "base", "base")
    print(f"PASS co-op base: {digest}")
    for case in ("controller-2", "controller-3", "intro-3"):
        rows, digest = run(godot, original, directory / case, case)
        if case == "controller-2":
            assert base[:610] == rows[:610]
            one, two = base[610]["values"], rows[610]["values"]
            assert [k for k in one if one[k] != two[k]] == ["partners"]
            [fighter] = two["partners"]
            assert fighter["slot"] == 3 and fighter["sample"]["state"] == 20
            assert fighter["sample"]["position"][0] > one["partners"][0]["sample"]["position"][0]
        elif case == "controller-3":
            assert base == rows
        print(f"PASS co-op {case}: {digest}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--original", type=Path, required=True, help="Frozen prepared original game asset tree")
    args = parser.parse_args()
    with tempfile.TemporaryDirectory(prefix="ikemen-coop-slots-") as scratch:
        check(args.godot, args.original, Path(scratch))


if __name__ == "__main__":
    main()
