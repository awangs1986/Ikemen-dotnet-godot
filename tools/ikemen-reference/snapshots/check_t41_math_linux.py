"""Run pinned Linux Go and Godot through DYN34 typed math and a logarithm edge probe."""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import sys

import check_ai_input_policy_linux as driver

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from dynamic_script_plan import compare, script, stream

PINNED_GO = "be09e8da860842d27f335df2aa132ab91b39bf80b66876efb53a7b10cb2c0516"
PINNED_GODOT = "fc1bd592b5e771c65d52968f99835b4f2b7fe7b7cbc141e202cb63e01c95ec4d"
PINNED_CORE = "b65f18bc47fce3e83ab4f18ac16a486e6c49c085ebe1538027da68a522239b70"
PINNED_HOST = "03a2c6d2554ec815e834feb184810f97927b5167c65ed5437621d1a4b827e39c"

LOG_FIXTURE = '''[Statedef -4]
if PlayerNo = 1 && !IsHelper && RoundState = 2 && GameTime >= 9 && GameTime <= 11 {
    Var(31) := GameTime - 9;
    let constln = Ln(-1);
    let constlog = Log(10, 0);
    let poslog = Log(10, 1000);
    let dynln = Ln(Var(31) - 1);
    let dynlog = Log(Var(31), Var(31) + 1);
    PrintToConsole { text: "LOGFIX:%d|%T|%v|%T|%v|%T|%v|%T|%v|%T|%v";
        params: GameTime, $constln, $constln, $constlog, $constlog, $poslog, $poslog,
                $dynln, $dynln, $dynlog, $dynlog; }
}
'''


def main():
    p = argparse.ArgumentParser(description=__doc__)
    for opt in ("go", "go-libs", "godot", "sample", "stock", "output"):
        p.add_argument("--" + opt, type=Path, required=True)
    p.add_argument("--arm", choices=("math", "log"), required=True)
    a = p.parse_args()
    go, libs, godot, sample, stock = (v.resolve(strict=True) for v in
                                     (a.go, a.go_libs, a.godot, a.sample, a.stock))
    assembly = sample / ".godot/mono/temp/bin/Debug"
    for file, expected in [(go, PINNED_GO), (godot, PINNED_GODOT),
                           (assembly / "Ikemen.Core.dll", PINNED_CORE),
                           (assembly / "InputInspector.dll", PINNED_HOST)]:
        if driver.digest(file) != expected:
            p.exit(2, f"Frozen identity differs: {file}\n")
    out = a.output.resolve()
    out.mkdir()
    fixture = script("math").replace("RoundState = 2 && Var(58) < 3",
        "RoundState = 2 && GameTime >= 9 && GameTime <= 11 && Var(58) < 3") if a.arm == "math" else LOG_FIXTURE
    (out / "fixture.zss").write_text(fixture, encoding="utf-8")
    driver.GODOT_SAMPLE = sample
    driver.VARIANTS = {a.arm: (False, False, False)}
    driver.prepare(out / "fixture", stock)
    base = out / "fixture/game"
    initial = driver.variant

    def variant(source, root, name):
        initial(source, root, name)
        (root / "chars/hit-confirm/combined.zss").write_text(fixture, encoding="utf-8")

    driver.variant = variant
    previous = os.environ.get("LD_LIBRARY_PATH")
    try:
        os.environ["LD_LIBRARY_PATH"] = str(libs)
        driver.run("go", a.arm, out, base, go, godot)
    finally:
        if previous is None:
            os.environ.pop("LD_LIBRARY_PATH", None)
        else:
            os.environ["LD_LIBRARY_PATH"] = previous
    driver.run("godot", a.arm, out, base, go, godot)
    logs = [(out / f"{role}-{a.arm}.log").read_text(encoding="utf-8") for role in ("go", "godot")]
    if a.arm == "math":
        expected = stream(logs[0], "math")
        assert {x.split("|")[1] for x in expected} == {"9", "10", "11"}
        compare(*logs, "math")
    else:
        expected, actual = ([v for v in log.splitlines() if v.startswith("LOGFIX:")] for log in logs)
        assert [x.split("|")[0] for x in expected] == ["LOGFIX:9", "LOGFIX:10", "LOGFIX:11"]
        assert expected == actual
    evidence = {
        "arm": a.arm, "gameTime": [9, 10, 11], "pairedTypedRows": len(expected),
        "go": PINNED_GO, "godot": PINNED_GODOT, "core": PINNED_CORE, "host": PINNED_HOST,
        "scope": "typed script outputs only; natural round startup originally differed; no Windows, no full T41-A02",
        "artifacts": {f.name: driver.digest(f) for f in sorted(out.iterdir()) if f.is_file()},
    }
    (out / "receipt.json").write_text(json.dumps(evidence, indent=2) + "\n", encoding="utf-8")
    print(f"PASS {a.arm}: {len(expected)} typed observations, actual GameTime 9, 10, 11")


if __name__ == "__main__":
    main()
