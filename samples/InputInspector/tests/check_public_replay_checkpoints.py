"""Round-trip scripted checkpoints through the public v2 Replay Select route."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import struct
import sys
import tempfile

from check_coop_replay_slots import NAVIGATION, PROFILE
from check_global_replay_menu_slots import SAMPLE, edited_tape, run_game

sys.path.insert(0, str(SAMPLE.parents[1] / "tools/ikemen-reference/snapshots"))
from check_bound_combined_restore import prepare as prepare_bound_fixture

CASES = ("a", "b", "round")
WIRE_SHA256 = {
    "a": "89d9f6671977ead3f5d6f7887f795112d014abb41209fb32d8d36e4a941f0e70",
    "b": "6f8bd3b3ef0b2af6243c6e96c80a561a91f10aac351c5049c2fdd3294bbf28a2",
    "round": "93078c1d51fdbc10ee4adbbe69394fcb55ecaf8cc3fd5d5f0ea4c7829be048a6",
}


def sha_bytes(data):
    return hashlib.sha256(data).hexdigest()


def make_replay(case):
    wire = bytearray(edited_tape(1, "confirm"))
    first = 14 + struct.unpack_from("<I", wire, 10)[0]
    second = 36586
    assert wire[first:first + 8] == wire[second:second + 8] == b"IKRPLSYN"
    for sample in range(100, 104):
        pos = first + 16 + 64 * sample + 16
        assert wire[pos:pos + 8] == bytes(8)
        wire[pos:pos + 2] = (8192).to_bytes(2, "little")
    header = json.loads(wire[14:first])
    for entry in header["host"]:
        key = entry["path"].casefold()
        if key.startswith("common."):
            entry["value"] = ""
        if key == "options.match.wins":
            entry["value"] = "2"
    encoded = json.dumps(header, ensure_ascii=False, separators=(",", ":")).encode("utf-8")
    # Inject recorded D, not M, for the fixture load controller. M is also a live menu input.
    inputs = [(5, 16), (9, 4096), (23, 2048), (42, 64), (130, 64)]
    if case == "b":
        inputs.insert(3, (24, 128))
    elif case == "round":
        inputs[4:4] = [(94, 4096), (105, 2048)]
    frames = bytearray(64 * 250)
    for tick, bit in inputs:
        frames[tick * 64:tick * 64 + 2] = bit.to_bytes(2, "little")
    result = bytes(wire[:10]) + struct.pack("<I", len(encoded)) + encoded + bytes(wire[first:second + 16]) + frames
    assert sha_bytes(result) == WIRE_SHA256[case]
    return result


def prepare(stock, root):
    root.mkdir()
    bound = root / "bound"
    prepare_bound_fixture(bound, stock)
    synthetic = bound / "fixture/game"
    game = root / "game"
    shutil.copytree(stock, game, ignore=shutil.ignore_patterns("save", "debug", "lib", "Ikemen_GO_Linux"))
    fighter = game / "chars/kfm_zss"
    for file in (synthetic / "chars/hit-confirm").iterdir():
        if file.is_file():
            shutil.copy2(file, fighter / ("kfm_zss.def" if file.name == "fighter.def" else file.name))
    script = fighter / "combined.zss"
    text = script.read_text(encoding="utf-8")
    old = "if GameTime = 10 && NumTarget > 0 {"
    assert text.count(old) == 1
    script.write_text(text.replace(old, "if NumTarget > 0 && Map(_dot_bind) = 0 {\n  Map(_dot_bind) := 1;")
                      .replace("InputTime(m)", "InputTime(d)"), encoding="utf-8")
    shutil.copy2(synthetic / "stages/hit-confirm.def", game / "stages/stage1.def")
    shutil.copy2(synthetic / "reference/fight.def", game / "data/fight.def")
    return game


def scenario():
    return {"schema": 1, "id": "public-replay-snapshot-bind-a", "entry": "game", "seed": 1729,
            "arguments": ["-nojoy", "-nosound"],
            "input": [{"domain": "ui", "tick": t, "players": [b, 0]} for t, b in NAVIGATION],
            "ui_from_startup": True, "observe_match_lineup": True, "observe_analog_input": True,
            "prevent_frame_skip": True, "limits": {"ui": 8500, "battle": 1200},
            "stop": {"domain": "battle", "event": "match-resolved"}}


def verify(case, native, port, go_log, candidate_log):
    assert native["completion"] == port["completion"] == "complete"
    def select(doc, group, key, value):
        return [e for e in doc[group] if e.get(key) == value]
    a, b = [[r for r in t["observations"] if r["domain"] == "battle" and r["phase"] == "end"]
            for t in (native, port)]
    assert len(a) == len(b) == 181
    for x, y in zip(a, b, strict=True):
        assert x == y and x["values"]["mode"] == "netplayversus", (case, x, y)
    assert select(native, "observations", "phase", "match-lineup") == select(port, "observations", "phase", "match-lineup")
    resolved = select(native, "events", "key", "match-resolved")
    assert len(resolved) == 1 and resolved == select(port, "events", "key", "match-resolved")
    assert resolved[0]["tick"] == 180 and resolved[0]["values"] == {"winner": 1, "wins": [2, 0]}
    prefix = ("A02 ", "COMBINED ", "EXISTING ")
    x, y = ([line for line in log.splitlines() if line.startswith(prefix)] for log in (go_log, candidate_log))
    assert len(y) == (386 if case == "round" else 384) and len(x) == len(y) + 2
    for first, second in zip(x[:-2], y, strict=True):
        assert first == second, (case, first, second)
    assert x[-2].endswith("phase=0") and "over=1" in x[-1]
    i = y.index("COMBINED Load tick=1057")
    assert y[i - 2] == "A02 game=1057 target=1 p2y=-8.00 bound=0 p1pause=0 p2pause=0 phase=2"
    assert "id56=0 id77=0" in y[i - 1] and "p2hp=15" in y[i - 1]
    assert y[i + 1] == "A02 game=1044 target=1 p2y=-8.00 bound=1 p1pause=1 p2pause=0 phase=2"
    assert f"id56=1 id77={int(case == 'b')}" in y[i + 2] and "p2hp=15" in y[i + 2]
    assert y[i + 3] == "EXISTING id56 tick=1044 anim=930 elem=2 time=6"
    assert f"p2y={'-16.00' if case == 'b' else '-8.00'} bound=1" in y[i + 4]
    if case == "round":
        second = y.index("COMBINED Load tick=1125")
        assert "round=2 phase=2" in y[second - 1]
        assert y[second + 1].startswith("A02 game=1115 ") and y[second + 1].endswith("phase=1")
        assert "round=2 phase=1" in y[second + 2]
    return {"battleEndRows": len(a), "controllerRows": len(y), "outcome": resolved[0],
            "fixtureSha256": WIRE_SHA256[case], "referenceOnlyLifecycleRows": x[-2:]}


def candidate(godot, stock, reference, output):
    output.mkdir(exist_ok=False)
    assets = prepare(stock, output / "fixture")
    results = {}
    for case in CASES:
        g = reference / case
        wire = make_replay(case)
        assert wire == (g / "public-snapshot-fixture.replay").read_bytes()
        dst = output / case
        trace, log = run_game(SAMPLE, godot, assets, dst,
                     PROFILE.replace("Motif = data/ikemen1/netplay-test.def", "Players = 4"), wire, scenario())
        (dst / "candidate.log").write_text(log, encoding="utf-8")
        results[case] = verify(case, json.loads((g / "go.json").read_text(encoding="utf-8")), trace,
                               (g / "go.log").read_text(encoding="utf-8"), log)
        print(f"PASS public v2 checkpoint {case}: 181 battle-end rows", flush=True)
    return results


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--godot", required=True)
    p.add_argument("--stock", type=Path, required=True)
    p.add_argument("--reference", type=Path, required=True)
    p.add_argument("--output", type=Path, required=True)
    a = p.parse_args()
    print(json.dumps(candidate(a.godot, a.stock, a.reference, a.output), indent=2))


if __name__ == "__main__":
    main()
