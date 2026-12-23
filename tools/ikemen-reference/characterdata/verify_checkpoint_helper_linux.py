"""Compare live script checkpoint compaction and helper-owned argument preheating."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
from zipfile import ZipFile

from verify_arity_linux import HERE, ROOT, OBSERVER, P1, STAGE, STOCK_RUNTIME, change_once, digest, run

SEED = 783
INPUT_COUNT = 15
X, Y, Z, W, M = (1 << key for key in (7, 8, 9, 12, 13))
CASES = ("checkpoint-restore", "checkpoint-no-restore", "helper-warm", "helper-narrow")
FILTERS = ', '.join(['"known_"', *(f'"ignore{i:02d}_"' for i in range(1, 25))])
INITIAL_MAP = """if RoundState = 2 && TeamSide = 2 && Map(arity_marker) = 0 {
    Map(arity_marker) := 1;
    Map(exact_only) := 7;
    Map(known_bonus) := 21;
    PrintToConsole { text: "arity-fixture defender ready" }
}"""


def packet(label, width):
    template = label + ' ' + ' '.join(['%d'] * width)
    arguments = ', '.join(map(str, range(1, width + 1)))
    return f'PrintToConsole {{ text: "{template}"; params: {arguments}; }}'


def save(name):
    return (f'SaveFile {{ redirectid: (P2, ID); path: "{name}"; savedata: map; '
            f'maps: "exact_only"; maps.include: {FILTERS}; }}')


def fixture(case):
    tape = [[0, 0] for _ in range(INPUT_COUNT)]
    if case.startswith("checkpoint"):
        restore = case == "checkpoint-restore"
        for tick, button in ((2, X), (4, W), (6, Y), (8, M if restore else 0), (10, Z)):
            tape[tick][0] = button
        script = f'''[Statedef -3]
{INITIAL_MAP}
if RoundState = 2 && TeamSide = 1 {{
    if InputTime(x) = 1 {{
        {packet("arity-fixture checkpoint preheat", 25)}
    }}
    if InputTime(w) = 1 {{
        Var(32) := 7;
        PrintToConsole {{ text: "arity-fixture save tick=%d marker=%d"; params: GameTime, Var(32); }}
        SaveState {{}}
    }}
    if InputTime(y) = 1 {{
        Var(32) := 99;
        PrintToConsole {{ text: "arity-fixture hot tick=%d marker=%d"; params: GameTime, Var(32); }}
        {save("first.gob")}
    }}
    if InputTime(m) = 1 {{
        PrintToConsole {{ text: "arity-fixture load tick=%d marker=%d"; params: GameTime, Var(32); }}
        LoadState {{}}
    }}
    if InputTime(z) = 1 {{
        PrintToConsole {{ text: "arity-fixture second tick=%d marker=%d"; params: GameTime, Var(32); }}
        {save("second.gob")}
    }}
}}
'''
        warm = {"known_": 0, "known_bonus": 21}
        cold = {"exact_only": 7, "known_bonus": 21}
        return script, tape, {"first.gob": warm, "second.gob": cold if restore else warm}

    width = 25 if case == "helper-warm" else 24
    tape[8][0], tape[10][0] = X, Y
    script = f'''[Statedef -3]
{INITIAL_MAP}
if RoundState = 2 && TeamSide = 1 && !IsHelper {{
    if Var(33) = 0 {{
        Var(33) := 1;
        Helper {{ id: 23; stateno: 1820; pos: -24,0; }}
    }}
    if InputTime(x) = 1 {{
        PrintToConsole {{ text: "arity-fixture parent helper_count=%d tick=%d"; params: NumHelper(23), GameTime; }}
        {save("probe.gob")}
    }}
    if InputTime(y) = 1 {{
        LoadFile {{ path: "probe.gob"; savedata: map; }}
        PrintToConsole {{ text: "arity-fixture script-read exact=%.0f known=%.0f"; params: Map(exact_only), Map(known_bonus); }}
    }}
}}
[Statedef 1820; type: S; movetype: I; physics: N; ctrl: 0;]
if Time = 1 {{
    PrintToConsole {{ text: "arity-fixture helper id23=%d"; params: IsHelper(23); }}
    {packet("arity-fixture helper preheat", width)}
}}
'''
    maps = {"known_": 0, "known_bonus": 21} if width == 25 else {"exact_only": 7, "known_bonus": 21}
    return script, tape, {"probe.gob": maps}


def witness(case, console, engine):
    fixture_lines = [line for line in console.splitlines() if line.startswith("arity-fixture ")]
    if fixture_lines.count("arity-fixture defender ready") != 1:
        raise ValueError("Defender initialization was not executed exactly once")
    if case.startswith("checkpoint"):
        preheat = "arity-fixture checkpoint preheat " + ' '.join(map(str, range(1, 26)))
        if fixture_lines.count(preheat) != 1:
            raise ValueError("Checkpoint preheat did not run exactly once")
        events = []
        for line in fixture_lines:
            match = re.fullmatch(r'arity-fixture (save|hot|load|second) tick=(\d+) marker=(\d+)', line)
            if match:
                events.append((match[1], int(match[2]), int(match[3])))
        restore = case == "checkpoint-restore"
        expected = [("save", 7), ("hot", 99)] + ([("load", 99)] if restore else []) + [("second", 7 if restore else 99)]
        if [(kind, marker) for kind, _, marker in events] != expected:
            raise ValueError(f"Actual checkpoint witness is missing or misordered: {events}")
        if events[-1][1] != (events[0][1] + 2 if restore else events[0][1] + 6):
            raise ValueError(f"Checkpoint clock did not {'rewind' if restore else 'advance'}: {events}")
        lines = [line for line in console.splitlines() if "Game state saved" in line or "Game state loaded" in line]
        # The pinned Go engine presents its internal notification in the debug overlay, not stdout.
        if engine == "candidate" and (sum("Game state saved" in line for line in lines) != 1 or
                                      sum("Game state loaded" in line for line in lines) != int(restore)):
            raise ValueError(f"Unexpected engine checkpoint log: {lines}")
        return events
    width = 25 if case == "helper-warm" else 24
    if fixture_lines.count("arity-fixture helper id23=1") != 1 or             fixture_lines.count("arity-fixture helper preheat " + ' '.join(map(str, range(1, width + 1)))) != 1 or             sum(line.startswith("arity-fixture parent helper_count=1 tick=") for line in fixture_lines) != 1 or             fixture_lines.count(f"arity-fixture script-read exact={0 if width == 25 else 7} known=21") != 1:
        raise ValueError(f"Actual helper and readback witness did not run: {fixture_lines}")
    return fixture_lines


def main(cases=CASES, make_fixture=fixture, read_witness=witness, extra_cns=None, copy_fixture_file=shutil.copy2, opponent_script=None, setup_base=None, setup_characters=None):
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
    if setup_base is not None:
        setup_base(base, args.stock)
    shutil.copyfile(base / P1.replace("arity.def", "robot.def"), base / P1)
    change_once(base / P1, "st4 = round.cns", "st4 = round.cns\nst5 = arity.zss")
    if extra_cns is not None:
        change_once(base / P1, "st5 = arity.zss", "st5 = arity.zss\nst6 = arity_extra.cns")
    lua = base / "reference/match.lua"
    change_once(lua, "hit-confirm/robot.def", "hit-confirm/arity.def")
    p2 = P1
    if opponent_script is not None:
        p2 = P1.replace("arity.def", "arity-opponent.def")
        shutil.copyfile(base / P1, base / p2)
        change_once(base / p2, "st5 = arity.zss", "st5 = arity_opponent.zss")
        change_once(lua, 'assert(addStage', 'assert(addChar("hit-confirm/arity-opponent.def"))\nassert(addStage')
        change_once(lua, "selectChar(player, 0, player)", "selectChar(player, player - 1, player)")
    if setup_characters is not None:
        setup_characters(base, P1, p2)
    gob = args.output / "gob-fixture"
    run([args.go, "build", "-o", gob, HERE / "gob_fixture.go"], args.output, args.output / "gob-build")
    report = {"observer_sha256": OBSERVER, "stock_sha256": stock, "match_trace_sha256": digest(args.match_trace),
              "core_sha256": digest(args.match_trace.with_name("Ikemen.Core.dll")), "cases": {}}

    for name in cases:
        case = args.output / name
        case.mkdir()
        script, tape, expected = make_fixture(name)
        (case / "input.json").write_text(json.dumps({"schema": 1, "seed": SEED, "inputs": tape}))
        scenario = {"schema": 1, "id": name, "entry": "engine", "seed": SEED,
                    "limits": {"battle": INPUT_COUNT, "ui": 0}, "prevent_frame_skip": True,
                    "input": [{"domain": "battle", "tick": tick, "players": pair}
                              for tick, pair in enumerate(tape) if any(pair)]}
        (case / "scenario.json").write_text(json.dumps(scenario))
        result = {"expected": expected, "script_sha256": hashlib.sha256(script.encode()).hexdigest()}
        tracks = {}
        for engine in ("reference", "candidate"):
            game = case / engine
            shutil.copytree(base, game, copy_function=copy_fixture_file)
            actor = (game / P1).parent
            (actor / "arity.zss").write_text(script)
            if opponent_script is not None:
                (actor / "arity_opponent.zss").write_text(opponent_script(name))
            if extra_cns is not None:
                (actor / "arity_extra.cns").write_text(extra_cns(name))
            trace = case / f"{engine}.json"
            if engine == "reference":
                env = dict(os.environ, SDL_AUDIODRIVER="dummy", SDL_VIDEODRIVER="offscreen", LIBGL_ALWAYS_SOFTWARE="1",
                           LP_NUM_THREADS="2", LD_LIBRARY_PATH=str(args.runtime_lib_dir),
                           XDG_CACHE_HOME=str(args.output / "cache"), IKEMEN_HEADLESS_SCENARIO=str(case / "scenario.json"),
                           IKEMEN_HEADLESS_OUTPUT=str(trace))
                command = [args.observer, "-windowed", "-nojoy", "-p1", P1, "-p2", p2, "-s", STAGE,
                           "-config", "reference/config.ini", "-rounds", "1", "-time", "5", "-draws", "0"]
            else:
                env = None
                command = [args.dotnet, args.match_trace, "--root", game, "--p1", P1, "--p2", p2, "--stage", STAGE,
                           "--fight", "reference/fight.def", "--config", "reference/config.ini",
                           "--input", case / "input.json", "--output", trace]
            console = run(command, game, case / engine, env=env).decode()
            observed = json.loads(trace.read_bytes())
            if engine == "reference":
                end = [row for row in observed["observations"] if row["domain"] == "battle" and row["phase"] == "end"]
                frames, ticks = [row["values"] for row in end], [row["tick"] for row in end]
            else:
                frames = observed["frames"]
                ticks = [row["frame"] for row in frames]
            if ticks != list(range(INPUT_COUNT)):
                raise ValueError(f"{name}/{engine}: incomplete or reordered battle history: {ticks}")
            tracks[engine] = [(f["round_state"], f["time"], f["rng_state"], f["input"],
                               [(p["state"], p["life"], p["facing"]) for p in f["players"]]) for f in frames]
            values = {}
            for filename, expected_map in expected.items():
                scratch = case / f"{engine}-decode-{filename.removesuffix('.gob')}"
                scratch.mkdir()
                shutil.copyfile(actor / filename, scratch / "probe.gob")
                values[filename] = json.loads(run([gob, "arity-read", scratch], game, scratch / "decode"))
                if engine == "reference" and values[filename] != expected_map:
                    raise ValueError(f"{name}: original did not demonstrate required Gob values: {values}")
            result[engine] = {"gobs": values, "trace_sha256": digest(trace),
                              "log_sha256": digest(case / f"{engine}.log"),
                              "gob_sha256": {filename: digest(actor / filename) for filename in expected}}
            try:
                result[engine]["witness"] = read_witness(name, console, engine)
            except ValueError as error:
                if engine == "reference":
                    raise
                result[engine]["witness"] = None
                result[engine]["witness_error"] = str(error)
        result["first_frame_difference"] = next((i for i, (a, b) in enumerate(zip(
            tracks["reference"], tracks["candidate"], strict=True)) if a != b), None)
        result["pass"] = result["first_frame_difference"] is None and             result["candidate"]["gobs"] == expected and result["reference"]["witness"] == result["candidate"]["witness"]
        report["cases"][name] = result
    report["pass"] = all(case["pass"] for case in report["cases"].values())
    (args.output / "report.json").write_text(json.dumps(report, indent=2) + "\n")
    return 0 if report["pass"] else 1


if __name__ == "__main__":
    raise SystemExit(main())
