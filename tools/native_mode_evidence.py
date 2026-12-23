"""Recompute the three T61-A02 Windows launcher checks from reviewed captures."""

import configparser
import hashlib
import json
from pathlib import Path, PureWindowsPath
import re

from upstream_evidence import read_evidence, require_fields


KIND = "windows-formal-native-system"
ASSERTION = "T61-A02"
SYSTEMS = {
    "formal-entry-data-and-native-modules-only": "external/script/main.lua",
    "formal-entry-alternate-registered-mode": "reference/match.lua",
    "formal-entry-missing-module-exit": "missing/module",
}
DEFAULT, ALTERNATE, MISSING = SYSTEMS
APPROVALS = Path(__file__).with_name("native_mode_capture_approvals.json")
KEYBOARD_SHA = "842041b2b56c271a21d68bbefcfeed4fd60b7e453da2b35321b7b3484fe5115d"
KEYBOARD_RESULT_SHA = "37adf62eb7a08f59d4dda935c461d6b0e605ba97b037079abde075bce18deb4e"
FIXTURE_PINS = {
    "prepare": "060c03cfe9473784b78d09d577c3933986a5ca559b15147599f564b23c1bc5b3",
    "duel": "68bd9d69d1773b642754819c82e01e805112d66e8fa4d5d487d5697ef7eb1c32",
    "keyboard": KEYBOARD_SHA,
    "keyboard_result": KEYBOARD_RESULT_SHA,
}
QUICK = ("-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
         "-p1.ai", "8", "-p2.ai", "8", "-rounds", "1", "-draws", "0", "-time", "9")
RUNTIME_PATHS = {
    "launcher": "Ikemen.exe",
    "game": "IkemenGame.exe",
    "core": "data_InputInspector_windows_x86_64/Ikemen.Core.dll",
}
ERROR = re.compile(r"^\s*(?:(?:SCRIPT )?ERROR:|Unhandled exception\b)", re.IGNORECASE)
LUA_RUNTIME = re.compile(r"(?:lib)?(?:lua|luajit|luac|luaw)[\d.\-_]*\.(?:dll|exe|so|dylib)", re.I)
LUA_MANAGED = {"keralua.dll", "nlua.dll", "moonsharp.dll", "moonsharp.interpreter.dll", "neo.ironlua.dll"}


def is_lua_artifact(path):
    """Check a Windows installation member, not a configured virtual system identifier."""
    name = PureWindowsPath(path).name.rstrip(" .").casefold()
    return (name.endswith((".lua", ".luac")) or name in LUA_MANAGED or
            (name.startswith("lua") and name.endswith(".dll")) or LUA_RUNTIME.fullmatch(name) is not None)


TABLE = re.compile(r"table:(?:\s+(?:0x)?[0-9a-fA-F]+)?\s*\{")
PAIR = re.compile(r'\[("(?:[^"\\]|\\.)*"|\d+)\]\s*=>\s*(.+)')


def require(condition, message):
    if not condition:
        raise ValueError(message)


def read_json(reference, root, label):
    return json.loads(read_evidence(reference, root, label))


def sha(raw):
    return hashlib.sha256(raw).hexdigest()


def game_command(case, launcher, folder, keyboard):
    argv = [str(launcher), "--godot", "--headless", "--verbose", "--fixed-fps", "60",
            "--log-file", str(folder / "godot.log"), "--"]
    if case == ALTERNATE:
        argv.extend(("-config", "reference/config.ini", "-ikemen-input", str(keyboard)))
    else:
        argv.extend(QUICK)
    return [*argv, "-log", "quick-match.log", "-ikemen-trace", str(folder / "battle.json"),
            "-ikemen-rounds", str(folder / "rounds.json")]


def stats(raw):
    result, tables = {}, []
    for line in raw.decode("utf-8-sig").splitlines():
        line = line.strip()
        if TABLE.fullmatch(line) and not tables:
            require(not result, "quick result: duplicate root table")
            tables.append(result)
        elif line == "}" and tables:
            tables.pop()
        else:
            pair = PAIR.fullmatch(line)
            require(pair is not None and tables, "quick result: invalid table line")
            key, value = str(json.loads(pair[1])), pair[2]
            require(key not in tables[-1], f"quick result: duplicate field {key}")
            if TABLE.fullmatch(value):
                child = {}
                tables[-1][key] = child
                tables.append(child)
            else:
                tables[-1][key] = json.loads(value)
    require(not tables and result, "quick result: incomplete table")
    return result


def inventory(raw, *, content=False):
    rows = json.loads(raw)
    require(isinstance(rows, list) and rows, "expected a populated file inventory")
    files = {}
    for row in rows:
        require(isinstance(row, dict), "invalid inventory entry")
        path = PureWindowsPath(row["path"])
        require(not path.drive and not path.root and path.parts and ".." not in path.parts and path not in files,
                f"invalid or duplicate inventory path: {path}")
        require(not is_lua_artifact(path) and (not content or
                path.suffix.lower() not in (".exe", ".dll", ".so", ".dylib")),
                f"source or interpreter in data-only installation/content: {path}")
        require(type(row["bytes"]) is int and row["bytes"] >= 0 and re.fullmatch(r"[0-9a-f]{64}", row["sha256"]),
                f"invalid inventory metadata: {path}")
        files[path] = row
    return files


def candidate_install(receipt, root, candidate):
    pin = read_json(receipt["candidate_pin"], root, "native launcher candidate pin")
    manifest = read_evidence(receipt["installation"], root, "native launcher installation")
    require_fields(candidate, {"platform": "windows-x64", "architecture": "x64",
                               "build": pin["core"], "installation_sha256": pin["installation"]}, "native launcher candidate")
    require(sha(manifest) == pin["installation"], "native launcher installation pin differs")
    files = inventory(manifest)
    require_fields(receipt, {"files_verified_before": len(files), "files_verified_after": len(files)},
                   "native launcher installation verification")
    for name, path in RUNTIME_PATHS.items():
        require(files[PureWindowsPath(path)]["sha256"] == pin[name], f"native launcher {name} pin differs")
    launcher = PureWindowsPath(receipt["launcher"])
    require(launcher.is_absolute() and launcher.name.lower() == "ikemen.exe", "expected an absolute Windows launcher path")
    return launcher


def content_inventory(receipt, root, case):
    ref = receipt["runs"][case]["initial_inventory"]
    files = inventory(read_evidence(ref, root, f"{case} content inventory"), content=True)
    expected = root / case / "initial-content"
    actual = {}
    for file in expected.rglob("*"):
        if file.is_file():
            require(file.resolve().is_relative_to(root), f"{case}: content file escapes evidence directory")
            actual[PureWindowsPath(file.relative_to(expected))] = file
    require(actual.keys() == files.keys(), f"{case}: pristine content inventory differs")
    for path, row in files.items():
        raw = actual[path].read_bytes()
        require(len(raw) == row["bytes"] and sha(raw) == row["sha256"], f"{case}: pristine data differs: {path}")
    return files


def observe(receipt, root, case, launcher, fixtures):
    run = receipt["runs"][case]
    folder = PureWindowsPath(run["output"])
    keyboard = PureWindowsPath(receipt["keyboard"])
    require(folder.is_absolute() and folder.name == case and keyboard.is_absolute(), f"{case}: expected isolated absolute paths")
    require(run["cwd"] == str(folder / "cwd") and run["command"] == game_command(case, launcher, folder, keyboard),
            f"{case}: launcher command or content root differs")
    require(type(run["exit"]) is int and run["limit"] is None, f"{case}: unfinished launch")
    files = content_inventory(receipt, root, case)
    config_path = PureWindowsPath("reference/config.ini" if case == ALTERNATE else "save/config.ini")
    config = read_evidence(run["config"], root, f"{case} initial configuration")
    require(files[config_path]["sha256"] == sha(config), f"{case}: initial config and inventory differ")
    parsed = configparser.ConfigParser(interpolation=None, strict=False, allow_no_value=True)
    parsed.read_string(config.decode("utf-8-sig"))
    selected = parsed["Config"]["System"]
    console = read_evidence(run["console"], root, f"{case} console").decode("utf-8")
    godot = read_evidence(run["godot"], root, f"{case} Godot log").decode("utf-8")
    error = f"No native game mode is registered for [Config] System '{SYSTEMS[case]}'"
    outputs = {"stats": f"{case}/cwd/quick-match.log", "battle": f"{case}/battle.json", "rounds": f"{case}/rounds.json"}
    for name, path in outputs.items():
        reference = run.get(name)
        target = root / path
        if reference is None:
            require(not target.exists(), f"{case}: output exists which is absent from the launch receipt: {name}")
        else:
            require(reference["path"] == path, f"{case}: {name} came from a different launch")
            read_evidence(reference, root, f"{case} raw {name}")
    result = {"configured_system": selected, "exit": run["exit"],
              "desktop_scene": "Completed load for: 'res://DesktopGame.tscn' remapped " in godot,
              "locator": any(error in row for row in (console + "\n" + godot).splitlines()),
              "result_created": run.get("stats") is not None}
    expected = {"configured_system": SYSTEMS[case], "exit": 2 if case == MISSING else 0,
                "desktop_scene": True, "locator": case == MISSING, "result_created": case != MISSING}
    if case == MISSING:
        result["fight_started"] = run.get("battle") is not None or run.get("rounds") is not None
        expected["fight_started"] = False
    elif result["result_created"]:
        result["error_logged"] = any(ERROR.match(line) for line in (console + "\n" + godot).splitlines())
        expected["error_logged"] = False
        match = stats(read_evidence(run["stats"], root, f"{case} public match result"))
        battle = read_json(run["battle"], root, f"{case} battle trace")
        rounds = read_json(run["rounds"], root, f"{case} round trace")
        frames = battle["frames"]
        result["completed_rounds"] = match["LastRound"]
        result["match_over"] = bool(rounds and rounds[-1]["match_over"] is True)
        result["contiguous_battle"] = bool(frames) and [frame["frame"] for frame in frames] == list(range(len(frames)))
        expected.update(completed_rounds=2 if case == ALTERNATE else 1, match_over=True, contiguous_battle=True)
        if case == ALTERNATE:
            tape = json.loads(fixtures["keyboard"])
            result["frozen_keyboard_and_stats"] = (
                [frame["input"] for frame in frames] == tape["inputs"] and battle["seed"] == tape["seed"]
                and match == stats(fixtures["keyboard_result"]))
            expected["frozen_keyboard_and_stats"] = True
    differ = next(({"field": key, "expected": value, "observed": result[key]}
                   for key, value in expected.items() if result[key] != value), None)
    return {"verdict": "behavior-difference" if differ else "pass", "observations": result,
            "strict_first_difference": differ}


def proof_results(proof, root, candidate):
    require_fields(proof, {"schema": 1, "kind": KIND, "assertion": ASSERTION}, "native launcher proof")
    source = proof["receipt"]
    receipt = read_json(source, root, "native launcher collection")
    directory = (root / source["path"]).resolve().parent
    require_fields(receipt, {"schema": 1, "kind": KIND, "assertion": ASSERTION}, "native launcher collection")
    approvals = json.loads(APPROVALS.read_bytes())
    expected = approvals.get(source["sha256"])
    require(expected is not None, "native launcher collection has no reviewed Windows receipt")
    collector = read_evidence(receipt["collector"], directory, "native launcher collector")
    require(sha(collector) == expected["collector_sha256"], "native launcher reviewed collector identity differs")
    validator = read_evidence(receipt["validator"], directory, "native launcher capture validator")
    require(sha(validator) == expected["validator_sha256"], "native launcher reviewed capture validator differs")
    launcher = candidate_install(receipt, directory, candidate)
    fixtures = {}
    for key, expected in FIXTURE_PINS.items():
        data = read_evidence(receipt["fixtures"][key], directory, f"native launcher {key} fixture")
        require(sha(data) == expected, f"native launcher {key} fixture digest differs")
        fixtures[key] = data
    results = {}
    for case in SYSTEMS:
        try:
            results[case] = observe(receipt, directory, case, launcher, fixtures)
        except (OSError, ValueError, KeyError, TypeError, IndexError, configparser.Error) as error:
            results[case] = {"verdict": "unverifiable", "reason": str(error)}
    return results
