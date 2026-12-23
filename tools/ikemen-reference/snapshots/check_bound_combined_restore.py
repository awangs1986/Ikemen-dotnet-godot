"""Exercise binding, hit pause and projectile rewind through two real rounds in two modes."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess

from check_combined_restore import prepare as prepare_projectiles

CASES = ("quickvs-a", "quickvs-b", "quickvs-a-repeat", "arcade-a", "arcade-b")
ANCHOR = ' PrintToConsole { text: "COMBINED tick='
CONTROLLERS = ''' if GameTime = 10 && NumTarget > 0 {
  TargetBind { time: 8; pos: 22, -8 }
 }
 if InputTime(x) = 1 && NumTarget > 0 {
  TargetBind { time: 5; pos: 22, -16 }
 }
 PrintToConsole { text: "A02 game=%d target=%d p2y=%.2f bound=%d p1pause=%d p2pause=%d phase=%d";
  params: GameTime, NumTarget, (P2, Pos Y), (P2, GetHitVar(isbound)), HitPauseTime, (P2, HitPauseTime), RoundState }
'''


def scenario(branch):
    inputs = [(3, 16), (7, 4096), (17, 8192), (32, 64), (103, 64)]
    if branch.endswith("-b"):
        inputs.insert(3, (18, 128))
    return {"schema": 1, "id": "bind-projectile-round-" + branch, "entry": "engine", "seed": 783,
            "arguments": ["-windowed", "-nojoy", "-config", "reference/config.ini",
                          "-r", "reference/system.def", "-lua", "reference/match.lua"],
            "input": [{"domain": "battle", "tick": tick, "players": [bits, 0]} for tick, bits in inputs],
            "limits": {"battle": 190, "ui": 0}, "prevent_frame_skip": True,
            "stop": {"domain": "battle", "event": "match-resolved"}}


def prepare(root, assets):
    fixture = root / "fixture"
    root.mkdir(exist_ok=False)
    prepare_projectiles(fixture, assets)
    file = fixture / "game/chars/hit-confirm/combined.zss"
    program = file.read_text(encoding="utf-8")
    assert program.count(ANCHOR) == 1
    file.write_text(program.replace(ANCHOR, CONTROLLERS + ANCHOR), encoding="utf-8")
    for branch in CASES:
        (root / f"{branch}.json").write_text(json.dumps(scenario(branch), indent=2), encoding="utf-8")


def candidate(fixtures, reference, output, dotnet, matchtrace):
    output.mkdir(exist_ok=False)
    for branch in CASES:
        source = fixtures / f"{branch}.json"
        assert json.loads(source.read_text(encoding="utf-8")) == scenario(branch)
        content = output / f"game-{branch}"
        shutil.copytree(fixtures / "fixture/game", content)
        mode = branch.split("-", 1)[0]
        fighter = "chars/hit-confirm/fighter.def"
        trace = output / f"candidate-{branch}.trace.json"
        with (output / f"candidate-{branch}.log").open("wb") as log:
            subprocess.run([str(dotnet), str(matchtrace), "--root", str(content.resolve()),
                "--p1", fighter, "--p2", fighter, "--stage", "stages/hit-confirm.def",
                "--fight", "reference/fight.def", "--config", "reference/config.ini",
                "--motif", "reference/system.def", "--wins", "2", "--game-mode", mode,
                "--scenario", str(source.resolve()), "--output", str(trace.resolve())],
                cwd=content, stdout=log, stderr=subprocess.STDOUT, check=True, timeout=90)
    print(json.dumps(verify(reference, output), indent=2))


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def verify(reference, candidate_path):
    observed = {}
    report = {}
    prefix = ("A02 ", "COMBINED ", "EXISTING ")
    for branch in CASES:
        expected_mode = branch.split("-", 1)[0]
        go_trace = reference / f"go-{branch}.trace.json"
        port_trace = candidate_path / f"candidate-{branch}.trace.json"
        native, port = (json.loads(p.read_text(encoding="utf-8")) for p in (go_trace, port_trace))
        assert native["completion"] == port["completion"] == "complete"
        left, right = ([r for r in d["observations"] if r["domain"] == "battle" and r["phase"] == "end"]
                       for d in (native, port))
        assert len(left) == len(right) == 154
        for a, b in zip(left, right, strict=True):
            assert a == b and a["values"]["mode"] == expected_mode, (branch, a, b)
        for trace in (native, port):
            events = [r for r in trace["events"] if r["key"] == "match-resolved"]
            assert len(events) == 1 and events[0]["tick"] == 153
            assert events[0]["values"] == {"winner": 1, "wins": [2, 0]}
        go_log = reference / f"go-{branch}.log"
        port_log = candidate_path / f"candidate-{branch}.log"
        go_witness, port_witness = ([s for s in p.read_text(encoding="utf-8").splitlines() if s.startswith(prefix)]
                                    for p in (go_log, port_log))
        assert len(go_witness) == 338 and len(port_witness) == 336
        for a, b in zip(go_witness[:-2], port_witness, strict=True):
            assert a == b, (branch, a, b)
        assert go_witness[-2].startswith("A02 game=148 ") and go_witness[-2].endswith("phase=0")
        assert go_witness[-1].startswith("COMBINED tick=148 round=2 phase=0") and "over=1" in go_witness[-1]
        assert port_witness.count("COMBINED Save tick=11") == port_witness.count("COMBINED Load tick=21") == 1
        i = port_witness.index("COMBINED Load tick=21")
        assert port_witness[i - 2] == "A02 game=21 target=1 p2y=-8.00 bound=0 p1pause=0 p2pause=0 phase=2"
        assert "id56=0 id77=0" in port_witness[i - 1] and "p2hp=15" in port_witness[i - 1]
        assert port_witness[i + 1] == "A02 game=12 target=1 p2y=-8.00 bound=1 p1pause=1 p2pause=0 phase=2"
        variant = branch.endswith("-b")
        assert f"id56=1 id77={int(variant)}" in port_witness[i + 2] and "p2hp=15" in port_witness[i + 2]
        assert port_witness[i + 3] == "EXISTING id56 tick=12 anim=930 elem=1 time=8"
        assert f"p2y={'-16.00' if variant else '-8.00'} bound=1" in port_witness[i + 4]
        observed[branch] = (left, port_witness)
        report[branch] = {"mode": expected_mode, "battleEndRows": len(left),
                          "controllerRows": len(port_witness), "resolved": [153, 1, [2, 0]],
                          "beforeLoad": port_witness[i-2:i], "afterLoad": port_witness[i+1:i+5],
                          "referenceLifecycleRows": go_witness[-2:], "traceSha256": [digest(go_trace), digest(port_trace)],
                          "consoleSha256": [digest(go_log), digest(port_log)]}
        print(f"PASS bound combined restore {branch}: {len(left)} battle rows, {len(port_witness)} controller rows", flush=True)
    assert observed["quickvs-a"] == observed["quickvs-a-repeat"]
    assert observed["quickvs-a"] != observed["quickvs-b"] and observed["arcade-a"] != observed["arcade-b"]
    return report


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    sub = parser.add_subparsers(dest="action", required=True)
    prep = sub.add_parser("prepare")
    prep.add_argument("root", type=Path)
    prep.add_argument("--assets", required=True, type=Path)
    check = sub.add_parser("verify")
    check.add_argument("--reference", required=True, type=Path)
    check.add_argument("--candidate", required=True, type=Path)
    run = sub.add_parser("candidate")
    for key in ("fixtures", "reference", "output", "dotnet", "matchtrace"):
        run.add_argument("--" + key, required=True, type=Path)
    args = parser.parse_args()
    if args.action == "prepare":
        prepare(args.root, args.assets)
    elif args.action == "verify":
        print(json.dumps(verify(args.reference, args.candidate), indent=2))
    else:
        candidate(args.fixtures, args.reference, args.output, args.dotnet, args.matchtrace)


if __name__ == "__main__":
    main()
