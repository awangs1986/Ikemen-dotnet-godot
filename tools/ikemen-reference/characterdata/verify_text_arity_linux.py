"""Compare a real Text controller's argument buffer use with fixed Linux Ikemen GO."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
from zipfile import ZipFile

from verify_arity_linux import (HERE, ROOT, OBSERVER, P1, STAGE, INPUTS, STOCK_RUNTIME,
                               change_once, digest, run)

CASES = ("wide", "narrow", "no-args", "skipped", "invalid-redirect",
         "capacity-after-redirect", "capacity-after-prescan")
FONT = "font/f-4x6.fnt"
FILTERS = ', '.join(['"known_"', *(f'"ignore{i:02d}_"' for i in range(1, 25))])


def fixture(case):
    width = 24 if case == "narrow" else 0 if case == "no-args" else 25
    condition = "GameTime = 99" if case == "skipped" else "GameTime = 8"
    redirect = {"invalid-redirect": "redirectid: 9009;",
                "capacity-after-redirect": "redirectid: ID;"}.get(case, "")
    args = ["(Var(30) := Var(30) + 1)", "Var(31)",
            *map(str, range(3, width)), "(Var(30) := Var(30) + 2)"] if width else []
    params = "params: " + ', '.join(args) + ";" if args else ""
    label = "arity text " + ' '.join(["%d"] * width) if width else "arity literal"
    accepted = case in ("wide", "narrow", "no-args")
    hot = case in ("wide", "capacity-after-prescan")
    marks = (10, 7, 10) if accepted and width else (7, 7, 7) if accepted else (0, 0, 0)
    expected = {"known_": 0, "known_bonus": 21} if hot else {"exact_only": 7, "known_bonus": 21}
    witnesses = [
        "text-arity defender ready",
        f"text-arity count={int(accepted)} evaluated={marks[0]}/{marks[1]}/{marks[2]}",
        f"text-arity read exact={0 if hot else 7} known=21"]
    script = f'''[Statedef -3]
if RoundState = 2 && TeamSide = 2 && Map(arity_init) = 0 {{
    Map(arity_init) := 1;
    Map(exact_only) := 7;
    Map(known_bonus) := 21;
    PrintToConsole {{ text: "text-arity defender ready" }}
}}
if RoundState = 2 && TeamSide = 1 {{
    if {condition} {{
        Text {{
            {redirect}
            pos: (Var(32) := Var(30)), 12;
            text: "{label}";
            {params}
            removetime: IfElse((Var(31) := Var(30)) = 7, -1, 2);
            id: (Var(30) := 7);
            font: 0;
        }}
    }}
    if GameTime = 10 {{
        SaveFile {{ redirectid: (P2, ID); path: "probe.gob"; savedata: map; maps: "exact_only"; maps.include: {FILTERS}; }}
        PrintToConsole {{ text: "text-arity count=%d evaluated=%d/%d/%d"; params: NumText(7), Var(30), Var(31), Var(32); }}
    }}
    if GameTime = 11 {{
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "text-arity read exact=%.0f known=%.0f"; params: Map(exact_only), Map(known_bonus); }}
    }}
}}
'''
    return script, expected, witnesses


def main(cases=CASES, make_fixture=fixture, scenario_id="t42-text-arity", witness_prefix="text-arity ", extra_cns=None, config_override=None):
    parser = argparse.ArgumentParser(description=__doc__)
    for item in ("go", "dotnet", "observer", "stock", "match-trace", "runtime-lib-dir", "output"):
        parser.add_argument("--" + item, type=lambda path: Path(path).resolve(), required=True)
    args = parser.parse_args()
    lock = json.loads((ROOT / ".scratch/ikemen-godot-port/upstream/baseline.lock.json").read_text())
    stock = lock["archives"]["windows-x64"]["sha256"]
    if digest(args.stock) != stock or digest(args.observer) != OBSERVER:
        raise ValueError("Observer or stock archive differs from the fixed Linux arity fixture")
    args.output.mkdir()
    base = args.output / "base"
    with ZipFile(ROOT / "samples/SpriteDuel/content/duel.zip") as archive:
        archive.extractall(base)
    with ZipFile(args.stock) as archive:
        for entry in archive.namelist():
            if entry.startswith(STOCK_RUNTIME) and not (base / entry).is_file():
                archive.extract(entry, base)
    shutil.copyfile(base / P1.replace("arity.def", "robot.def"), base / P1)
    shutil.copyfile(base / FONT, (base / P1).with_name("arity.fnt"))
    change_once(base / P1, "st4 = round.cns", "st4 = round.cns\nst5 = arity.zss\nfont0 = arity.fnt")
    if extra_cns is not None:
        change_once(base / P1, "st5 = arity.zss", "st5 = arity.zss\nst6 = arity_extra.cns")
    change_once(base / "reference/match.lua", "hit-confirm/robot.def", "hit-confirm/arity.def")
    change_once(base / "reference/match.lua", "loadFightScreen(\"reference/fight.def\")",
                "loadFightScreen(\"reference/fight.def\")\nloadDebugFont(\"font/f-4x6.fnt\")")
    (args.output / "input.json").write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * INPUTS}))
    (args.output / "scenario.json").write_text(json.dumps({"schema": 1, "id": scenario_id, "entry": "engine",
        "seed": 783, "limits": {"battle": INPUTS, "ui": 0}, "prevent_frame_skip": True, "input": []}))
    gob = args.output / "gob-fixture"
    run([args.go, "build", "-o", gob, HERE / "gob_fixture.go"], args.output, args.output / "gob-build")
    report = {"observer_sha256": OBSERVER, "stock_sha256": stock, "match_trace_sha256": digest(args.match_trace),
              "core_sha256": digest(args.match_trace.with_name("Ikemen.Core.dll")), "cases": {}}

    for name in cases:
        case = args.output / name
        case.mkdir()
        script, expected, expected_witness = make_fixture(name)
        result = {"expected": expected, "expected_witness": expected_witness,
                  "script_sha256": hashlib.sha256(script.encode()).hexdigest()}
        tracks = {}
        for engine in ("reference", "candidate"):
            game = case / engine
            shutil.copytree(base, game)
            setting = config_override(name) if config_override is not None else "TextMax = 0" if name.startswith("capacity") else None
            if setting:
                change_once(game / "reference/config.ini", "[Config]", "[Config]\n" + setting)
            actor = (game / P1).parent
            (actor / "arity.zss").write_text(script)
            if extra_cns is not None:
                (actor / "arity_extra.cns").write_text(extra_cns(name))
            trace = case / f"{engine}.json"
            if engine == "reference":
                env = dict(os.environ, SDL_AUDIODRIVER="dummy", SDL_VIDEODRIVER="offscreen", LIBGL_ALWAYS_SOFTWARE="1",
                           LP_NUM_THREADS="2", LD_LIBRARY_PATH=str(args.runtime_lib_dir),
                           XDG_CACHE_HOME=str(args.output / "cache"), IKEMEN_HEADLESS_SCENARIO=str(args.output / "scenario.json"),
                           IKEMEN_HEADLESS_OUTPUT=str(trace))
                command = [args.observer, "-windowed", "-nojoy", "-p1", P1, "-p2", P1, "-s", STAGE,
                           "-config", "reference/config.ini", "-rounds", "1", "-time", "5", "-draws", "0"]
            else:
                env = None
                command = [args.dotnet, args.match_trace, "--root", game, "--p1", P1, "--p2", P1, "--stage", STAGE,
                           "--fight", "reference/fight.def", "--config", "reference/config.ini",
                           "--input", args.output / "input.json", "--output", trace]
            console = run(command, game, case / engine, env=env).decode()
            observed = json.loads(trace.read_bytes())
            if engine == "reference":
                end = [row for row in observed["observations"] if row["domain"] == "battle" and row["phase"] == "end"]
                frames, ticks = [row["values"] for row in end], [row["tick"] for row in end]
            else:
                frames = observed["frames"]
                ticks = [row["frame"] for row in frames]
            if ticks != list(range(INPUTS)):
                raise ValueError(f"{name}/{engine}: incomplete or reordered battle history: {ticks}")
            tracks[engine] = [(f["round_state"], f["time"], f["rng_state"], f["input"],
                               [(p["state"], p["life"], p["facing"]) for p in f["players"]]) for f in frames]
            values = json.loads(run([gob, "arity-read", actor], game, case / f"{engine}-decode"))
            witnesses = [line for line in console.splitlines() if line.startswith(witness_prefix)]
            if engine == "reference" and (values != expected or witnesses != expected_witness):
                raise ValueError(f"{name}: original did not demonstrate expected behavior: {values}, {witnesses}")
            result[engine] = {"gob": values, "witness": witnesses, "trace_sha256": digest(trace),
                              "log_sha256": digest(case / f"{engine}.log"), "gob_sha256": digest(actor / "probe.gob")}
        result["first_frame_difference"] = next((i for i, (a, b) in enumerate(zip(
            tracks["reference"], tracks["candidate"], strict=True)) if a != b), None)
        result["pass"] = result["first_frame_difference"] is None and             result["candidate"]["gob"] == expected and result["candidate"]["witness"] == expected_witness
        report["cases"][name] = result
    report["pass"] = all(case["pass"] for case in report["cases"].values())
    (args.output / "report.json").write_text(json.dumps(report, indent=2) + "\n")
    return 0 if report["pass"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
