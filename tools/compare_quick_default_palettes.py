#!/usr/bin/env python3
"""Compare public Quick Versus stats for a two-slot same-character palette control."""

import argparse
import hashlib
import json
from pathlib import Path
import re
import sys


ROLES = ("reference", "candidate")
SIDES = ("1", "2")
DEFAULT_PALETTES = [1, 2]
PALETTE_FLAGS = {"-p1.pal", "-p2.pal", "-p1.color", "-p2.color"}


def read_json(path):
    raw = path.read_bytes()
    return json.loads(raw.decode("utf-8-sig")), hashlib.sha256(raw).hexdigest()


def require(condition, message):
    if not condition:
        raise ValueError(message)


def public_arguments(command, role):
    require(command and isinstance(command, list)
            and all(isinstance(token, str) for token in command), "invalid receipt command")
    if role == "candidate" and command[1:2] == ["--godot"]:
        require("--" in command, "candidate launcher is missing the engine argument separator")
        return command[command.index("--") + 1:]
    return command[1:]


def read_capture(stem, role, arguments, expected=None):
    run, run_hash = read_json(stem.with_name(f"{stem.name}-run.json"))
    stats, stats_hash = read_json(stem.with_name(f"{stem.name}-stats.json"))
    require(run["scene"] == "quick-match" and run["exit"] == 0
            and run["completion"] == "complete", f"{stem}: Quick Versus did not complete")
    require(run["stats_sha256"] == stats_hash, f"{stem}: stats hash differs from receipt")
    require(public_arguments(run["command"], role) == arguments,
            f"{stem}: unexpected Quick Versus arguments")

    rounds = stats["Rounds"]
    require(type(stats["LastRound"]) is int and stats["LastRound"] > 0
            and rounds.keys() == {str(index) for index in range(1, stats["LastRound"] + 1)},
            f"{stem}: missing public round stats")
    require(stats["TeamModes"] == dict.fromkeys(SIDES, 0), f"{stem}: expected single mode")
    palettes = {}
    for index, round_stats in rounds.items():
        fighters = round_stats["Fighters"]
        require(round_stats["Index"] == int(index) and fighters.keys() == set(SIDES)
                and all(fighters[side].keys() == {"1"} for side in SIDES),
                f"{stem}: expected one fighter on each side in round {index}")
        first, second = (fighters[side]["1"] for side in SIDES)
        require(first["Name"] and first["Name"] == second["Name"],
                f"{stem}: different fighter names in round {index}")
        assigned = [first["PalNo"], second["PalNo"]]
        require(all(type(palette) is int for palette in assigned),
                f"{stem}: invalid PalNo in round {index}")
        legal = sorted(assigned) == DEFAULT_PALETTES if expected is None else assigned == expected
        require(legal,
                f"{stem}: invalid palette assignment {assigned} in round {index}")
        require(not palettes or assigned == next(iter(palettes.values())),
                f"{stem}: palette assignment changed in round {index}")
        palettes[index] = assigned
        del first["PalNo"], second["PalNo"]

    identity = (run["exe_sha256"], run["initial_config_sha256"])
    for digest in identity:
        require(re.fullmatch("[a-f0-9]{64}", digest), f"{stem}: malformed receipt digest")
    evidence = {"run_sha256": run_hash, "stats_sha256": stats_hash, "palettes_by_round": palettes}
    return evidence, identity, stats


def compare(scenario_path, default, repeat, explicit, explicit_palettes):
    scenario, scenario_hash = read_json(scenario_path)
    arguments = scenario["arguments"]
    for slot in ("-p1", "-p2"):
        require(arguments.count(slot) == 1 and arguments.index(slot) < len(arguments) - 1,
                f"expected exactly one {slot} character argument")
    p1, p2 = (arguments[arguments.index(slot) + 1] for slot in ("-p1", "-p2"))
    require(p1 and not p1.startswith("-") and p1 == p2, "expected the same character in both slots")
    require(not ({token.lower() for token in arguments} & PALETTE_FLAGS),
            "default scenario has an explicit palette")
    require({token for token in arguments if re.fullmatch(r"(?i)-p[0-9]+", token)} == {"-p1", "-p2"},
            "expected only slots -p1 and -p2")
    require(sorted(explicit_palettes) == DEFAULT_PALETTES,
            "explicit control must assign palette 1 and palette 2")
    control_arguments = [*arguments, "-p1.pal", str(explicit_palettes[0]),
                         "-p2.pal", str(explicit_palettes[1])]

    captures = {}
    identities, outcomes = {}, {}
    for label, directory, prefix, public_args, expected in (
        ("default", default, "", arguments, None),
        ("repeat", repeat.parent, repeat.name, arguments, None),
        ("explicit", explicit.parent, explicit.name, control_arguments, explicit_palettes),
    ):
        captures[label] = {}
        for role in ROLES:
            stem = directory / f"{prefix}{role}"
            evidence, identity, outcome = read_capture(stem, role, public_args, expected)
            require(identity == identities.setdefault(role, identity),
                    f"{stem}: executable or initial configuration differs from default run")
            captures[label][role] = evidence
            # Canonical JSON preserves value types while ignoring object key order.
            outcomes[label, role] = json.dumps(outcome, sort_keys=True)
    baseline = outcomes["default", "reference"]
    for (label, role), outcome in outcomes.items():
        require(outcome == baseline, f"{label}/{role}: public stats differ outside PalNo")
    return {
        "scope": "public Quick Versus stats",
        "scenario_sha256": scenario_hash,
        "declared_seed": scenario.get("seed"),
        "character": p1,
        "default_palette_rule": "one use of each palette 1 and 2, independent of side",
        "explicit_palettes": explicit_palettes,
        "verdict": "public-stats-match-under-palette-rule",
        "public_stats_without_palette_sha256": hashlib.sha256(baseline.encode("utf-8")).hexdigest(),
        "engine_identity": {role: {"exe_sha256": executable, "initial_config_sha256": configuration}
                            for role, (executable, configuration) in identities.items()},
        "captures": captures,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--scenario", type=Path, required=True)
    parser.add_argument("--default", type=Path, required=True, help="directory for the first capture")
    parser.add_argument("--repeat", type=Path, required=True,
                        help="capture prefix, including any trailing dash")
    parser.add_argument("--explicit", type=Path, required=True,
                        help="explicit control prefix, including any trailing dash")
    parser.add_argument("--palettes", nargs=2, type=int, required=True, metavar=("P1", "P2"))
    args = parser.parse_args()
    try:
        result = compare(args.scenario, args.default, args.repeat, args.explicit, args.palettes)
    except (OSError, ValueError, TypeError, KeyError, AttributeError) as error:
        print(error, file=sys.stderr)
        return 1
    print(json.dumps(result, indent=2))
    return 0


if __name__ == "__main__":
    sys.exit(main())
