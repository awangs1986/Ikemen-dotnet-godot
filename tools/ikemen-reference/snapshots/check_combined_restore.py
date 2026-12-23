"""Compare a live projectile rewind and the later second-round outcome in one match."""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import shutil

BRANCHES = ("a", "b", "a-repeat")
HERE = Path(__file__).resolve().parent
FIXTURE = """[Statedef -4]
ignoreHitPause if PlayerNo = 1 {
 if RoundNo = 1 && RoundState = 2 && Var(50) = 0 {
  Var(50) := 1;
  Projectile { projid: 0; projanim: 930; projremanim: 931; offset: 0, -90; projremovetime: 5 }
  Projectile { projid: 56; projanim: 930; projremanim: 931; offset: 0, -90; projremovetime: 12 }
 }
 if RoundNo = 1 && RoundState = 2 && InputTime(x) = 1 && Var(51) = 0 {
  Var(51) := 1;
  Projectile { projid: 77; projanim: 930; projremanim: 931; offset: 0, -90; projremovetime: 12 }
 }
 PrintToConsole { text: "COMBINED tick=%d round=%d phase=%d id0=%d id56=%d id77=%d hp=%d p2hp=%d s=%d p2s=%d over=%d quickvs=%d";
  params: GameTime, RoundNo, RoundState, NumProjID(0), NumProjID(56), NumProjID(77), Life, P2Life, StateNo, P2StateNo, MatchOver, (GameMode = "quickvs") }
 if NumProjID(56) > 0 {
  PrintToConsole { text: "EXISTING id56 tick=%d anim=%d elem=%d time=%d";
   params: GameTime, ProjVar(56, 0, anim), ProjVar(56, 0, animelem), ProjVar(56, 0, time) }
 }
 if InputTime(w) = 1 {
  PrintToConsole { text: "COMBINED Save tick=%d"; params: GameTime }
  SaveState {}
 }
 if InputTime(m) = 1 {
  PrintToConsole { text: "COMBINED Load tick=%d"; params: GameTime }
  LoadState {}
 }
}
"""


def scenario(branch):
    inputs = [(4, 4096), (10, 8192), (32, 64), (103, 64)]
    if branch == "b":
        inputs.insert(2, (11, 128))
    return {
        "schema": 1, "id": f"t54-combined-{branch}", "entry": "engine", "seed": 783,
        "arguments": ["-windowed", "-nojoy", "-config", "reference/config.ini"],
        "input": [{"domain": "battle", "tick": tick, "players": [bit, 0]} for tick, bit in inputs],
        "limits": {"battle": 190, "ui": 0}, "prevent_frame_skip": True,
        "stop": {"domain": "battle", "event": "match-resolved"},
    }


def prepare(root, assets):
    if root.exists():
        raise FileExistsError(root)
    root.mkdir()
    source = HERE.parent / "rounds" / "cases.py"
    spec = importlib.util.spec_from_file_location("round_cases", source)
    rounds = importlib.util.module_from_spec(spec)
    spec.loader.exec_module(rounds)
    game = root / "game"
    rounds.prepare(game, "two-kos")
    for portion in ("data", "external", "font", "sound", "video"):
        if (assets / portion).is_dir():
            shutil.copytree(assets / portion, game / portion, dirs_exist_ok=True)
    lua = game / "reference/match.lua"
    lua.write_text("hook = { run = function(...) end }\n" + lua.read_text(), encoding="utf-8")
    character = game / "chars/hit-confirm"
    definition = character / "fighter.def"
    text = definition.read_text()
    assert text.count("st4 = round.cns") == 1
    definition.write_text(text.replace("st4 = round.cns", "st4 = round.cns\nst5 = combined.zss"), encoding="utf-8")
    air = character / "moves.air"
    text = air.read_text()
    assert "[Begin Action 930]" not in text
    air.write_text(text + "\n[Begin Action 930]\n0,0,0,0,2\n20,0,0,0,2\n"
                   "\n[Begin Action 931]\n0,0,0,0,4\n", encoding="utf-8")
    (character / "combined.zss").write_text(FIXTURE, encoding="utf-8")
    for branch in BRANCHES:
        (root / f"{branch}.scenario.json").write_text(json.dumps(scenario(branch), indent=2) + "\n", encoding="utf-8")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def compare(root, candidate_root, allow_legacy_mode_projection=False):
    go_prefix, candidate_prefix = "go2", "candidate2"
    pulled, observed, branches = {}, {}, {}
    for branch in BRANCHES:
        scen = root / f"{branch}.scenario.json"
        assert json.loads(scen.read_bytes()) == scenario(branch)
        files = [r / f"{p}-{branch}.trace.json" for r, p in ((root, go_prefix), (candidate_root, candidate_prefix))]
        logs = [r / f"{p}-{branch}.log" for r, p in ((root, go_prefix), (candidate_root, candidate_prefix))]
        t = [json.loads(f.read_bytes()) for f in files]
        assert all(x["completion"] == "complete" for x in t), (branch, [x["completion"] for x in t])
        results = [[(e["tick"], e["values"]["winner"], e["values"]["wins"]) for e in x["events"]
                    if e["key"] == "match-resolved"] for x in t]
        assert results == [[(153, 1, [2, 0])]] * 2, (branch, results)
        end = [[r for r in x["observations"] if r["domain"] == "battle" and r["phase"] == "end"] for x in t]
        # Older traces omitted the mode even though the script saw it. Do not
        # apply that projection to current evidence unless explicitly requested.
        assert {r["values"]["mode"] for r in end[0]} == {"quickvs"}
        candidate_modes = {r["values"].get("mode") for r in end[1]}
        if allow_legacy_mode_projection and candidate_modes == {None}:
            for role in end:
                for r in role:
                    r["values"].pop("mode", None)
        else:
            assert candidate_modes == {"quickvs"}, (branch, candidate_modes)
        assert len(end[0]) == len(end[1]) == 154
        for tick, (left, right) in enumerate(zip(*end, strict=True)):
            assert left == right, (branch, "battle end differs", tick, left, right)
        witness = [[v for v in f.read_text(encoding="utf-8").splitlines() if v.startswith(("COMBINED", "EXISTING id56"))]
                   for f in logs]
        one, two = witness
        assert len(one) == len(two) + 1 and len(two) == 179
        for idx, (a, b) in enumerate(zip(one[:-1], two, strict=True)):
            assert a == b, (branch, "controller witness differs", idx, a, b)
        assert one[-1].startswith("COMBINED tick=152 round=2 phase=0 ") and "over=1 quickvs=1" in one[-1]
        signed = [v for v in two if v.startswith("COMBINED tick=")]
        assert len(signed) == 158 and all(v.endswith("quickvs=1") for v in signed)
        assert two.count("COMBINED Save tick=8") == 1 and two.count("COMBINED Load tick=14") == 1
        at = two.index("COMBINED Load tick=14")
        restored = two[at + 1]
        assert restored.startswith("COMBINED tick=9 round=1 phase=2 id0=1 id56=1")
        assert f"id77={1 if branch == 'b' else 0}" in restored
        assert two[at + 2] == "EXISTING id56 tick=9 anim=930 elem=1 time=5"
        assert "EXISTING id56 tick=14 anim=930 elem=2 time=10" in two
        assert any(v.startswith("COMBINED tick=17 round=1 phase=2 id0=0 id56=0") for v in two)
        pulled[branch], observed[branch] = two, end[0]
        branches[branch] = {
            "pairedBattleRows": 154, "pairedControllerRows": 179, "result": [153, 1, [2, 0]],
            "goExtraLifecycleOnly": one[-1], "restoredAt": restored,
            "scenarioSha256": digest(scen), "goTraceSha256": digest(files[0]), "candidateTraceSha256": digest(files[1]),
            "goConsoleSha256": digest(logs[0]), "candidateConsoleSha256": digest(logs[1]),
        }
    assert pulled["a"] == pulled["a-repeat"] and observed["a"] == observed["a-repeat"]
    assert pulled["a"] != pulled["b"]
    return branches


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    commands = parser.add_subparsers(dest="action", required=True)
    p = commands.add_parser("prepare")
    p.add_argument("root", type=Path)
    p.add_argument("--assets", type=Path, required=True)
    p = commands.add_parser("compare")
    p.add_argument("root", type=Path)
    p.add_argument("--candidate-root", type=Path)
    p.add_argument("--allow-legacy-mode-projection", action="store_true")
    p.add_argument("--output", type=Path)
    args = parser.parse_args()
    if args.action == "prepare":
        prepare(args.root, args.assets)
    else:
        rows = compare(args.root, args.candidate_root or args.root, args.allow_legacy_mode_projection)
        if args.output:
            args.output.write_text(json.dumps(rows, indent=2) + "\n", encoding="utf-8")
        print("PASS combined rewind: A/B/A repeated outcome, 462 paired battle rows")


if __name__ == "__main__":
    main()
