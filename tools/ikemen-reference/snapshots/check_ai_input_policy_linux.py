"""Fresh Go and Godot Linux input/AI policy cross-check at the actual match boundary."""
import argparse
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess

from check_combined_restore import prepare

VARIANTS = {
    "jam": (True, False, True),
    "cheat": (False, True, True),
    "both": (True, True, True),
    "human": (True, True, False),
}
GODOT_SAMPLE = Path(__file__).resolve().parents[3] / "samples/InputInspector"
COMMAND = """
[Command]
name = "probe"
command = m+x
time = 10
buffer.time = 1
"""
PROBE = """[Statedef -4]
if PlayerNo = 1 {
 @JAM@
 @CHEAT@
 if RoundState = 2 {
  VarAdd { v: 58; value: 1; }
  if Var(58) = 5 {
   AssertCommand { name: "probe"; buffer.time: 1; }
  }
  PrintToConsole { text: "AIPOL n=%d jam=%d cheat=%d cmd=%d x=%d m=%d F=%d B=%d up=%d down=%d";
    params: Var(58), IsAsserted(noaibuttonjam), IsAsserted(noaicheat), (Command = "probe"), InputTime(x), InputTime(m), InputTime(F), InputTime(B), InputTime(U), InputTime(D) }
 }
}
"""


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def variant(base, root, name):
    shutil.copytree(base, root, ignore=shutil.ignore_patterns("save", "debug"))
    jam, cheat, _ = VARIANTS[name]
    char = root / "chars/hit-confirm"
    definition = (char / "fighter.def").read_text(encoding="utf-8")
    cmd = [line.split("=", 1)[1].strip() for line in definition.splitlines()
           if "=" in line and line.split("=", 1)[0].strip() == "cmd"]
    assert len(cmd) == 1
    path = char / cmd[0]
    path.write_text(path.read_text(encoding="utf-8") + COMMAND, encoding="utf-8")
    witness = PROBE.replace("@JAM@", "AssertSpecial { flag: noaibuttonjam; }" if jam else "")
    witness = witness.replace("@CHEAT@", "AssertSpecial { flag: noaicheat; }" if cheat else "")
    (char / "combined.zss").write_text(witness, encoding="utf-8")


def run(role, name, output, base, go, godot):
    work = output / f"{role}-{name}"
    variant(base, work, name)
    native = role == "go"
    _, _, cpu = VARIANTS[name]
    # Desktop harness traces four intro frames. Engine harness starts observed
    # ticks at the first fight frame. Both issue M+X at engine tick 28.
    intro = 0 if native else 4
    arguments = ["-nojoy", "-nosound", "-windowed", "-config", "reference/config.ini",
                 "-r", "reference/system.def", "-lua", "reference/match.lua"] if native else []
    spec = {"schema": 1, "id": "t39-ai-policy-" + name, "entry": "engine" if native else "game",
            "seed": 314159, "arguments": arguments,
            "input": [] if cpu else [{"domain": "battle", "tick": 24 + intro, "players": [8320, 0]}],
            "limits": {"ui": 0, "battle": 310 + intro}, "stop": {"domain": "battle", "tick": 300 + intro},
            "prevent_frame_skip": True}
    script = output / f"{role}-{name}.scenario.json"
    trace = output / f"{role}-{name}.json"
    log = output / f"{role}-{name}.log"
    script.write_text(json.dumps(spec), encoding="utf-8")
    if native:
        lua = work / "reference/match.lua"
        if cpu:
            text = lua.read_text(encoding="utf-8")
            assert text.count("setCom(player, 0)") == 1
            lua.write_text(text.replace("setCom(player, 0)", "setCom(player, (player == 1 and 8 or 0))"),
                           encoding="utf-8")
        env = dict(os.environ, SDL_VIDEODRIVER="offscreen", SDL_AUDIODRIVER="dummy", LIBGL_ALWAYS_SOFTWARE="1",
                   LP_NUM_THREADS="2", MESA_SHADER_CACHE_DISABLE="true", IKEMEN_HEADLESS_SCENARIO=str(script),
                   IKEMEN_HEADLESS_OUTPUT=str(trace))
        launch = [str(go), *arguments]
    else:
        save = work / "save"
        save.mkdir()
        config = (work / "reference/config.ini").read_text(encoding="utf-8")
        (save / "config.ini").write_text(config.replace("System = reference/match.lua", "System = external/script/main.lua"),
                                         encoding="utf-8")
        env = dict(os.environ, IKEMEN_ACCEPTANCE_SCENARIO=str(script), IKEMEN_ACCEPTANCE_TRACE=str(trace))
        fighter = "hit-confirm/fighter.def"
        launch = [str(godot), "--headless", "--single-threaded-scene", "--fixed-fps", "60", "--path",
                  str(GODOT_SAMPLE), "--", "--ikemen-root", str(work), "-p1", fighter, "-p2", fighter, "-p1.pal",
                  "1", "-p2.pal", "1", "-p1.ai", "8" if cpu else "0", "-s", "stages/hit-confirm.def", "-r",
                  "reference/system.def", "-fight", "reference/fight.def", "-rounds", "2", "-config",
                  "save/config.ini", "-nojoy", "-nosound"]
    with log.open("wb") as f:
        ret = subprocess.run(launch, cwd=work, env=env, stdout=f, stderr=subprocess.STDOUT, timeout=100)
    if ret.returncode != 0 or not trace.is_file():
        raise RuntimeError(f"{role}-{name} failed with {ret.returncode}. See {log}")


def verify(output):
    expected = {"jam": (0, [5, 22, 64, 86, 197]), "cheat": (195, [5]), "both": (0, [5]),
                "human": (0, [5, 25])}
    results = {}
    for name in VARIANTS:
        traces = [output / f"{role}-{name}.json" for role in ("go", "godot")]
        docs = [json.loads(t.read_bytes()) for t in traces]
        assert all(t["completion"] == "complete" for t in docs), name
        combat = [[row for row in d["observations"] if (row["domain"], row["phase"]) == ("battle", "end")]
                  for d in docs]
        assert len(combat[0]) == 301 and len(combat[1]) == 305, name
        assert all(row["values"]["round_state"] == 1 for row in combat[1][:4]), name
        for n, (a, b) in enumerate(zip(combat[0], combat[1][4:], strict=True)):
            assert a["tick"] + 4 == b["tick"] and a["values"] == b["values"], (name, n, a, b)
        logs = [output / f"{role}-{name}.log" for role in ("go", "godot")]
        rows = [[line.split()[1:] for line in log.read_text(encoding="utf-8").splitlines()
                 if line.startswith("AIPOL ")] for log in logs]
        assert len(rows[0]) == len(rows[1]) == 301
        for n, (a, b) in enumerate(zip(*rows, strict=True)):
            assert a == b, (name, n, a, b)
        fields = [dict((k, int(v)) for k, v in (part.split("=") for part in line)) for line in rows[1]]
        active = [r["n"] for r in fields if r["cmd"]]
        direction_count = sum(any(r[key] > 0 for key in ("F", "B", "up", "down")) for r in fields)
        assert (direction_count, active) == expected[name], (name, direction_count, active)
        print(f"PASS T39 AI input policy {name}: 301 battle/command rows, {direction_count} direction rows", flush=True)
        results[name] = {"battleRows": 301, "commandRows": 301, "directionRows": direction_count,
                         "activeCommandTicks": active, "traceSha256": list(map(digest, traces)),
                         "consoleSha256": list(map(digest, logs))}
    return results


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("go", "godot", "stock", "output"):
        p.add_argument("--" + name, type=Path, required=True)
    args = p.parse_args()
    out = args.output.resolve()
    out.mkdir()
    prepare(out / "fixture", args.stock)
    go, godot = args.go.resolve(strict=True), args.godot.resolve(strict=True)
    base = out / "fixture/game"
    with ThreadPoolExecutor(max_workers=2) as pool:
        jobs = [pool.submit(run, role, name, out, base, go, godot)
                for name in VARIANTS for role in ("go", "godot")]
        for job in jobs:
            job.result()
    receipt = {"goSha256": digest(go), "godotSha256": digest(godot), "results": verify(out)}
    (out / "receipt.json").write_text(json.dumps(receipt, indent=2) + "\n", encoding="utf-8")


if __name__ == "__main__":
    main()
