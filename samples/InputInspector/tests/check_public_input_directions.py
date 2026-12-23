"""Replay a two-player direction tape until active-combat EOF and compare Go/Godot."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
from concurrent.futures import ThreadPoolExecutor

from check_public_replay_checkpoints import prepare, make_replay, scenario, PROFILE, SAMPLE, run_game

TAPE_SHA = "c6e6673eb158a426a0557c223e702a1f8b4804815c5c7e81bb4a1195d99bbed1"
MENU_PROFILE = PROFILE.replace("Motif = data/ikemen1/netplay-test.def", "Players = 4")
COMMANDS = """
[Command]
name = "direction_fwd_probe"
command = F, b
time = 6
buffer.time = 3

[Command]
name = "direction_back_probe"
command = B, b
time = 6
buffer.time = 3
"""
WITNESS = """ignoreHitPause if RoundNo = 1 && RoundState = 2 && PlayerNo <= 2 {
 PrintToConsole { text: "T39DIR t=%d p=%d facing=%d L=%d R=%d F=%d B=%d fcmd=%d bcmd=%d state=%d";
  params: GameTime, PlayerNo, Facing, InputTime(L), InputTime(R), InputTime(F), InputTime(B), (Command = "direction_fwd_probe"), (Command = "direction_back_probe"), StateNo }
}
"""


def sha(data):
    return hashlib.sha256(data).hexdigest()


def fixture(stock, output):
    game = prepare(stock, output / "prepared")
    chars = game / "chars/kfm_zss"
    definition = (chars / "kfm_zss.def").read_text(encoding="utf-8")
    commands = [v.split("=", 1)[1].strip() for v in definition.splitlines()
                if "=" in v and v.split("=", 1)[0].strip() == "cmd"]
    assert len(commands) == 1
    cmd = chars / commands[0]
    cmd.write_text(cmd.read_text(encoding="utf-8") + COMMANDS, encoding="utf-8")
    script = chars / "combined.zss"
    old = script.read_text(encoding="utf-8")
    marker = "[Statedef -4]\n"
    assert old.count(marker) == 1
    script.write_text(old.replace(marker, marker + WITNESS), encoding="utf-8")
    wire = bytearray(make_replay("a"))
    start = len(wire) - 250 * 64
    # Same world directions are not the same command for opposite-facing fighters.
    # Supply mirrored L/R for the same relative F/B command, then press b.
    for tick, left_player, right_player in ((27, 8, 4), (28, 32, 32), (33, 4, 8), (34, 32, 32)):
        for slot, mask in enumerate((left_player, right_player)):
            at = start + tick * 64 + 8 * slot
            assert wire[at:at + 8] == bytes(8)
            wire[at:at + 2] = mask.to_bytes(2, "little")
    assert sha(wire) == TAPE_SHA
    (output / "same.replay").write_bytes(wire)
    sc = scenario()
    sc["id"] = "t39-public-physical-axis"
    sc["stop"] = {"domain": "ui", "event": "replay-return"}
    (output / "scenario.json").write_text(json.dumps(sc), encoding="utf-8")
    return game, bytes(wire), sc


def native(go, output, fixture_game, wire, sc):
    game = output / "go"
    shutil.copytree(fixture_game, game)
    (game / "save/replays").mkdir(parents=True)
    tape = game / "save/replays/coop-reference.replay"
    tape.write_bytes(wire)
    (game / "save/config.ini").write_text(MENU_PROFILE, encoding="utf-8")
    env = dict(os.environ, SDL_VIDEODRIVER="offscreen", SDL_AUDIODRIVER="dummy",
               LIBGL_ALWAYS_SOFTWARE="1", LP_NUM_THREADS="2", MESA_SHADER_CACHE_DISABLE="true",
               IKEMEN_HEADLESS_SCENARIO=str(output / "scenario.json"),
               IKEMEN_HEADLESS_OUTPUT=str(output / "go.json"))
    with (output / "go.log").open("wb") as log:
        subprocess.run([str(go), *sc["arguments"]], cwd=game, env=env, stdout=log,
                       stderr=subprocess.STDOUT, check=True, timeout=115)
    assert tape.read_bytes() == wire


def godot_run(godot, output, game, wire, sc):
    result, log = run_game(SAMPLE, godot, game, output / "port", MENU_PROFILE, wire, sc)
    (output / "port.json").write_text(json.dumps(result), encoding="utf-8")
    (output / "port.log").write_text(log, encoding="utf-8")


def verify(output, reference):
    files = (reference / "go.json", output / "port.json")
    traces = [json.loads(p.read_bytes()) for p in files]
    assert all(t["completion"] == "complete" for t in traces)
    battle = [[r for r in t["observations"] if (r["domain"], r["phase"]) == ("battle", "end")] for t in traces]
    assert len(battle[0]) == len(battle[1]) == 250
    for i, (a, b) in enumerate(zip(*battle, strict=True)):
        assert a == b, (i, a, b)
    keys = {"match_interrupted", "match-resolved", "match_complete", "match-complete", "replay-return"}
    events = [[e for e in t["events"] if e["key"] in keys] for t in traces]
    assert events[0] == events[1], events
    assert [(e["key"], e["tick"]) for e in events[0]] == [("match_interrupted", 249), ("replay-return", 958)]
    assert events[0][0]["values"] == {"match_time": 236, "mode": "netplayversus", "winner": -1}
    logs = (reference / "go.log", output / "port.log")
    witnessed = [[line for line in log.read_text(encoding="utf-8").splitlines()
                  if line.startswith("T39DIR ")] for log in logs]
    assert len(witnessed[0]) == len(witnessed[1]) == 492
    for i, (a, b) in enumerate(zip(*witnessed, strict=True)):
        assert a == b, (i, a, b)
    for slot in (1, 2):
        player = [v for v in witnessed[1] if f" p={slot} " in v]
        for field, ticks in (("fcmd", [1048, 1049, 1050]), ("bcmd", [1054, 1055, 1056])):
            assert [int(v.split()[1].split("=")[1]) for v in player if f" {field}=1 " in v] == ticks
    print("PASS public input directions: 492 command rows, 250 battle rows, exact active-combat EOF", flush=True)
    return {"tapeSha256": TAPE_SHA, "battleRows": 250, "commandRows": 492, "events": events[0],
            "traceSha256": [sha(f.read_bytes()) for f in files], "logSha256": [sha(f.read_bytes()) for f in logs]}


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--godot", required=True)
    p.add_argument("--stock", type=Path, required=True)
    source = p.add_mutually_exclusive_group(required=True)
    source.add_argument("--go", type=Path, help="Run the pinned Linux Go observer")
    source.add_argument("--reference", type=Path, help="Compare a frozen same-fixture go.json and go.log")
    p.add_argument("--output", type=Path, help="Keep evidence in this new directory")
    a = p.parse_args()
    with tempfile.TemporaryDirectory(prefix="t39-public-directions-") as tmp:
        out = Path(tmp) if a.output is None else a.output.resolve()
        if a.output is not None:
            out.mkdir()
        game, wire, sc = fixture(a.stock, out)
        if a.go:
            with ThreadPoolExecutor(max_workers=2) as pool:
                jobs = (pool.submit(native, a.go.resolve(strict=True), out, game, wire, sc),
                        pool.submit(godot_run, a.godot, out, game, wire, sc))
                for job in jobs:
                    job.result()
        else:
            assert (a.reference / "same.replay").read_bytes() == wire
            assert json.loads((a.reference / "scenario.json").read_bytes()) == sc
            godot_run(a.godot, out, game, wire, sc)
        (out / "receipt.json").write_text(json.dumps(verify(out, a.reference or out), indent=2) + "\n",
                                          encoding="utf-8")


if __name__ == "__main__":
    main()
