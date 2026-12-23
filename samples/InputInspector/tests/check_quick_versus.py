"""Exercise the native quick-versus entry with the redistributable two-sprite game."""
import argparse
import gzip
import json
from pathlib import Path
import re
import subprocess
import sys

PROJECT = Path(__file__).resolve().parents[1]
ROOT = PROJECT.parents[1]
REFERENCE = ROOT / "tools" / "ikemen-reference"
FIXTURE = Path(__file__).with_name("quick-versus")


def read_stats(path):
    """Discard the Lua dumper's process-local table addresses, retaining all fields and nesting."""
    result = {}
    tables = []
    table = re.compile(r"table:(?:\s+(?:0x)?[0-9a-fA-F]+)?\s*\{")
    for line in path.read_text(encoding="utf-8-sig").splitlines():
        line = line.strip()
        if table.fullmatch(line) and not tables:
            tables.append(result)
        elif line == "}" and tables:
            tables.pop()
        else:
            pair = re.fullmatch(r'\[("(?:[^"\\]|\\.)*"|\d+)\]\s*=>\s*(.+)', line)
            if pair is None or not tables:
                raise ValueError(f"{path}: invalid match-stat line {line!r}")
            key, value = str(json.loads(pair[1])), pair[2]
            if key in tables[-1]:
                raise ValueError(f"{path}: repeated statistic {key}")
            if table.fullmatch(value):
                child = {}
                tables[-1][key] = child
                tables.append(child)
            else:
                tables[-1][key] = json.loads(value)
    if tables or not result:
        raise ValueError(f"{path}: incomplete match statistics")
    return result


def play(args, label, gameplay, select_players=True):
    case = args.output / label
    case.mkdir()
    content = case / "content"
    subprocess.run([sys.executable, str(PROJECT / "prepare_duel.py"), str(content)], check=True)
    host = ["--headless", "--fixed-fps", "120" if label.endswith("120") else "30",
            "--log-file", str(case / "godot.log")]
    if args.launcher:
        command = [str(args.launcher), "--godot", *host, "--"]
    else:
        command = [str(args.godot), "--path", str(PROJECT), *host, "--", "--ikemen-launch-root", str(content)]
    options = ["-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def",
               "-s", "stages/robot-duel.def", "-p1.pal", "1", "-p2.pal", "2", "-draws", "0", "-log", "quick-match.log"]
    if not select_players:
        options = ["-config", "reference/config.ini", "-log", "quick-match.log"]
    with (case / "console.log").open("wb") as console:
        subprocess.run([*command, *options, *gameplay, "-ikemen-trace", str(case / "battle.json"),
                        "-ikemen-rounds", str(case / "rounds.json")], cwd=content, stdout=console,
                       stderr=subprocess.STDOUT, check=True, timeout=90)
    return read_stats(content / "quick-match.log")


def check(output):
    # The reference starts at the first playable tick. Round 2 includes its introduction.
    source = REFERENCE / "rounds" / "original.jsonl"
    expected, round_rows = [], []
    inside = False
    for line in source.read_text().splitlines():
        row = json.loads(line, parse_int=lambda v: -0.0 if v == "-0" else int(v))
        if "case" in row:
            inside = row["case"] == "keyboard"
        elif inside:
            expected.append(row["battle"])
            round_rows.append(row["round"])
    if len(expected) != 343:
        raise ValueError("Missing 343-frame upstream keyboard recording")
    tape = json.loads((REFERENCE / "rounds/keyboard.json").read_bytes())
    original = output / "reference-keyboard.json"
    original.write_text(json.dumps({"schema": 1, "seed": tape["seed"], "frames": expected}))
    cpu = json.loads(gzip.decompress((FIXTURE / "cpu-observations.json.gz").read_bytes()))
    original_cpu = output / "reference-cpu.json"
    original_cpu.write_text(json.dumps(cpu["battle"]))
    for label, fixture in (("neutral", "neutral"), ("keys-30", "keyboard"), ("keys-120", "keyboard"),
                           ("cpu", "cpu"), ("cpu-device-tape", "cpu"), ("registered", "keyboard")):
        case = output / label
        actual = read_stats(case / "content" / "quick-match.log")
        if fixture == "cpu":
            reference = json.loads((FIXTURE / "cpu-stats.json").read_bytes())
        else:
            expected_name = "robot-draw-expected.txt" if fixture == "neutral" else "robot-keyboard-expected.txt"
            reference = read_stats(ROOT / "tests/Ikemen.QuickMatch.Tests" / expected_name)
        if actual != reference:
            raise ValueError(f"{label}: native match log differs from the upstream game stats\n{actual}")
        if label == "neutral":
            continue
        battle = json.loads((case / "battle.json").read_bytes())
        if battle["seed"] != tape["seed"]:
            raise ValueError(f"{label}: incorrect seed")
        if fixture != "cpu" and [f["input"] for f in battle["frames"]] != tape["inputs"]:
            raise ValueError(f"{label}: incorrect input stream")
        expected_battle = original_cpu if fixture == "cpu" else original
        subprocess.run([sys.executable, str(REFERENCE / "reference.py"), "compare", str(expected_battle),
                        str(case / "battle.json")], check=True)
        expected_rounds = cpu["rounds"] if fixture == "cpu" else round_rows
        if json.loads((case / "rounds.json").read_bytes()) != expected_rounds:
            raise ValueError(f"{label}: round observations differ")
    print("PASS: native quick match, complete public statistics, 343 replay frames at 30/120 FPS and the 586-frame CPU match")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--launcher", type=Path, help="path to the Windows Ikemen.exe export")
    source.add_argument("--godot", type=Path, help="Godot .NET executable for a built editor project")
    source.add_argument("--check-only", action="store_true", help="verify a previously collected run")
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    args.output = args.output.resolve()
    if not args.check_only:
        args.launcher = args.launcher.resolve() if args.launcher else None
        args.godot = args.godot.resolve() if args.godot else None
        args.output.mkdir(parents=True, exist_ok=True)
        play(args, "neutral", ["-rounds", "1", "-time", "1"])
        for label in ("keys-30", "keys-120"):
            play(args, label, ["-rounds", "2", "-time", "99", "-ikemen-input",
                               str(REFERENCE / "rounds" / "keyboard.json")])
        cpu_options = ["-rounds", "1", "-time", "9", "-p1.ai", "8", "-p2.ai", "8", "-ikemen-seed", "783"]
        play(args, "cpu", cpu_options)
        neutral_tape = args.output / "neutral-devices.json"
        neutral_tape.write_text(json.dumps({"schema": 1, "seed": 783, "inputs": [[0, 0]] * 586}))
        play(args, "cpu-device-tape", [*cpu_options, "-ikemen-input", str(neutral_tape)])
        play(args, "registered", ["-ikemen-input", str(REFERENCE / "rounds" / "keyboard.json")],
             select_players=False)
    check(args.output)


if __name__ == "__main__":
    main()
