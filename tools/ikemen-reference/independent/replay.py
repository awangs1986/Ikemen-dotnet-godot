#!/usr/bin/env python3
"""Compare the frozen independent-character tapes in MatchTrace and Godot WalkingMatch."""

import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

from capture import LOCK, ROOT, file_hash, prepare_fixture, replace_field


PROJECT = ROOT.parents[2]
DUMMY = "chars/trainingdummy/trainingdummy.def"
FIGHTER = {"dummy": DUMMY, "kfm": "chars/kfm/kfm.def"}
DESKTOP_CASES = {"dummy-guard", "kfm-palm"}
DESKTOP_FRAME_COUNT = 6195


def run(folder, label, command):
    result = subprocess.run(command, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, timeout=45)
    (folder / f"{label}.log").write_text(result.stdout, encoding="utf-8")
    (folder / f"{label}-command.json").write_text(json.dumps([str(arg) for arg in command], indent=2) + "\n")
    return result


def run_case(args, output, name, fixture, tape, prepare=None):
    folder = output / name
    folder.mkdir()
    prepare_fixture(fixture, name, args.archive)
    if prepare:
        prepare(fixture)
    fighter = FIGHTER[name.split("-")[0]]
    options = ["--root", fixture, "--p1", fighter, "--p2", fighter,
               "--stage", "stages/compatibility-flat.def", "--config", "reference/config.ini",
               "--fight", "reference/fight.def", "--round-ticks", "5940", "--input", tape]
    result = {}
    for label, command, flag in (
        ("cli", [args.dotnet, args.match_trace], "--output"),
        ("godot", [args.godot, "--headless", "--path", PROJECT / "samples/WalkingMatch", "--"], "--trace"),
    ):
        trace = folder / f"{label}.json"
        match = run(folder, label, [*command, *options, flag, trace, "--details", folder / f"{label}-details.json"])
        result[label] = match
    return result


def check_tape(args, fixture_root, tape):
    name = tape.stem
    folder = args.output / name
    fixture = fixture_root / name
    results = run_case(args, args.output, name, fixture, tape)
    if args.desktop and name in DESKTOP_CASES:
        results["desktop"] = run_desktop(args, folder, name, fixture, tape)
    statuses = {}
    frozen = ROOT / "evidence" / f"{name}.json"
    for label, match in results.items():
        if match.returncode:
            statuses[label] = {"exit": match.returncode, "diagnostic": match.stdout.splitlines()[:4]}
        else:
            comparison = run(folder, f"{label}-compare", [sys.executable, ROOT.parent / "reference.py",
                             "compare", frozen, folder / f"{label}.json"])
            statuses[label] = {"exit": comparison.returncode, **json.loads(comparison.stdout)}
    return statuses


def run_desktop(args, folder, name, fixture, tape):
    # Quick-versus accepts a whole match tape. Preserve the frozen prefix and use
    # neutral inputs until this single 99-second round reaches the settlement.
    inputs = json.loads(tape.read_bytes())
    frozen_length = len(inputs["inputs"])
    inputs["inputs"].extend([[0, 0]] * (DESKTOP_FRAME_COUNT - frozen_length))
    full_input = folder / "desktop-input.json"
    full_input.write_text(json.dumps(inputs), encoding="utf-8")
    fighter = FIGHTER[name.split("-")[0]].removeprefix("chars/")
    full_trace = folder / "desktop-full.json"
    result = run(folder, "desktop", [args.godot, "--headless", "--fixed-fps", "60",
                 "--path", PROJECT / "samples/InputInspector", "--", "--ikemen-launch-root", fixture,
                 "-config", "reference/config.ini", "-p1", fighter, "-p2", fighter,
                 "-s", "stages/compatibility-flat.def", "-p1.pal", "1", "-p2.pal", "1",
                 "-rounds", "1", "-draws", "0", "-time", "99", "-ikemen-input", full_input,
                 "-ikemen-trace", full_trace, "-log", "quick-match.log"])
    if result.returncode == 0:
        trace = json.loads(full_trace.read_bytes(), parse_int=lambda value: -0.0 if value == "-0" else int(value))
        if len(trace["frames"]) != DESKTOP_FRAME_COUNT:
            raise ValueError(f"{name}: desktop match did not settle on frame {DESKTOP_FRAME_COUNT - 1}")
        trace["frames"] = trace["frames"][:frozen_length]
        (folder / "desktop.json").write_text(json.dumps(trace), encoding="utf-8")
        shutil.copyfile(fixture / "quick-match.log", folder / "quick-match.log")
    return result


def check_diagnostics(args, fixture_root):
    def remove_sprite(fixture):
        (fixture / DUMMY).with_suffix(".sff").unlink()

    def unknown_controller(fixture):
        replace_field((fixture / DUMMY).with_suffix(".cns"), "[State 200, hit]\ntype = HitDef",
                      "[State 200, hit]\ntype = UnknownRequiredController")

    tape = ROOT / "inputs/dummy-guard.json"
    name = "dummy-missing-sprite"
    folder = args.output / name
    fixture = fixture_root / name
    missing = run_case(args, args.output, name, fixture, tape, remove_sprite)
    imported = run(folder, "import", [args.dotnet, args.character_import,
                   "--root", fixture, "--def", DUMMY, "--config", "reference/config.ini"])
    check = json.loads(imported.stdout)
    expected = {"source": DUMMY, "sourceLine": 20, "key": "sprite", "reference": "trainingdummy.sff"}
    reports = {"missing_sprite_import": {
        "exit": imported.returncode, "diagnostic": check,
        "matched": imported.returncode == 1 and all(check.get(k) == v for k, v in expected.items())}}
    name = "dummy-unknown-controller"
    unknown = run_case(args, args.output, name, fixture_root / name, tape, unknown_controller)
    for label, result in missing.items():
        reports[f"missing_sprite_{label}"] = {
            "exit": result.returncode,
            "matched": result.returncode == 1 and f"{DUMMY}:20:" in result.stdout
            and "sprite" in result.stdout and "trainingdummy.sff" in result.stdout}
    for label, result in unknown.items():
        reports[f"unknown_controller_{label}"] = {
            "exit": result.returncode,
            "matched": result.returncode == 1 and "chars/trainingdummy/trainingdummy.cns:181:" in result.stdout
            and "unknownrequiredcontroller" in result.stdout and "Unsupported state controller" in result.stdout
            and (label != "godot" or "state 200" in result.stdout)}
    return reports


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--archive", type=Path, required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--godot", required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--desktop", action="store_true", help="also settle Dummy guard and KFM palm in DesktopGame")
    args = parser.parse_args()
    args.match_trace = PROJECT / "tools/MatchTrace/bin/Debug/net8.0/MatchTrace.dll"
    args.character_import = PROJECT / "tools/CharacterImport/bin/Debug/net8.0/CharacterImport.dll"
    if not args.archive.is_file() or file_hash(args.archive) != LOCK["kfm"]["archive"]["sha256"]:
        parser.error("the input archive must match the official Windows ZIP in sources.json")
    args.output = args.output.resolve()
    args.output.mkdir(parents=True)
    with tempfile.TemporaryDirectory(prefix="ikemen-independent-replay-") as scratch:
        fixture_root = Path(scratch)
        tapes = sorted((ROOT / "inputs").glob("*.json"))
        # Run the unmodified files last to demonstrate that the failure probes leave them usable.
        diagnostics = check_diagnostics(args, fixture_root)
        cases = {tape.stem: check_tape(args, fixture_root, tape) for tape in tapes}
    report = {"cases": cases, "diagnostics": diagnostics}
    content = json.dumps(report, indent=2, ensure_ascii=False) + "\n"
    (args.output / "report.json").write_text(content, encoding="utf-8")
    print(content, end="")
    return int(any(status["exit"] for routes in cases.values() for status in routes.values())
               or any(not status["matched"] for status in diagnostics.values()))


if __name__ == "__main__":
    sys.exit(main())
