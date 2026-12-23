"""Compare independent current core forks to uninterrupted and native Go snapshot traces."""
import argparse
import gzip
import hashlib
import json
from pathlib import Path
import platform
import subprocess
import shutil
from concurrent.futures import ThreadPoolExecutor

from cases import CASES, HERE, REF, module, prepare, rounds

cancel = module("snapshot_cancel_verify", REF / "cancels/verify.py")
hits = cancel.hits


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def read_rows(path):
    with gzip.open(path, "rb") as stream:
        return {r["case"]: r for line in stream if (r := json.loads(line, parse_int=lambda s: -0.0 if s == "-0" else int(s)))}


def observation(row, detail):
    value = cancel.observed(row, detail)
    value["sounds"] = [[[s["voice"], s["channel"], s["group"], s["number"]] for s in detail[player]["sound_channels"]]
                       for player in ("player1", "player2")]
    value["sound_events"] = detail["sound_events"]
    value["view"] = [detail["view_left"], detail["view_right"]]
    value["round"] = detail["round"]
    value["motion"] = []
    for player in ("player1", "player2"):
        p = detail[player]
        h, recovery = p["hit"], p["recovery"]
        value["motion"].append({"control": p["control"], "run_order": p["run_order"],
            "size": [p["size_box"][axis] for axis in ("left","top","right","bottom")],
            "velocity": [p["velocity"][axis] for axis in ("x","y","z")], "limits": [p["screen_left"],p["screen_right"]],
            "local_scale":p["local_scale"], "guarding":h["guarding"], "in_guard_distance":h["in_guard_distance"],
            "guarded":h["get_hit_guarded"], "ctrl_time":h["control_time"], "guard_count":h["guard_count"],
            "alive":recovery["alive"], "down":recovery["down_time"], "fall":recovery["falling"], "fall_count":recovery["fall_count"],
            "over_alive":recovery["over_alive"], "over_ko":recovery["over_ko"]})
    return value


def equal_fields(expected, actual, path, floating=False):
    if isinstance(expected, dict) and isinstance(actual, dict):
        if expected.keys() != actual.keys():
            raise ValueError(f"{path}: different fields {expected.keys() ^ actual.keys()}")
        for k in expected:
            equal_fields(expected[k], actual[k], f"{path}.{k}", k in {
                "view", "volume_scale", "size", "limits", "velocity", "local_scale", "position", "facing", "attack", "hurt", "hit_velocity"})
    elif isinstance(expected, list) and isinstance(actual, list):
        if len(expected) != len(actual): raise ValueError(f"{path}: expected {len(expected)} entries, received {len(actual)}")
        for i, (left, right) in enumerate(zip(expected, actual)):
            equal_fields(left, right, f"{path}[{i}]", floating)
    else:
        hits.compare(expected, actual, path, floating)


ORIGINAL_SHA256 = "db89dc2d0818bf3c7c7f0964e0b409dcd0273b5c2d0a16e48f96c1ac1bfd66ee"
SOURCE_COMMIT = "81c6da71d689625e20db79586815b695da00dd6d"
SOURCE_SHA256 = "e1afd0b6923f0579ec06c5e81855dfa8e4b45e32f23ccbfb131d02767852d77a"
KNOWN_LIVE_AUDIO = {"already-stopped-voices", "winning-pose", "round-transition"}
MIB = 1024**2
DEFAULT_RESERVE_MIB = 12 * 1024
MIN_RESERVE_MIB = 2048
DEFAULT_CAP_MIB = 1024


def first_difference(expected, actual, label, fields=None):
    if len(expected) != len(actual):
        return {"field": label, "expected_length": len(expected), "actual_length": len(actual)}
    for index, (before, after) in enumerate(zip(expected, actual, strict=True)):
        try:
            if fields is not None:
                before, after = ({key: row[key] for key in fields} for row in (before, after))
            equal_fields(before, after, f"{label}[{index}]")
        except (ValueError, KeyError, TypeError) as difference:
            return {"index": index, "field": str(difference)}
    return None


def prepare_case(case, source, folder):
    folder.mkdir()
    tape_a, tape_b, flags = prepare(folder / "game", case)
    rounds.normalize_text_files(folder / "game")
    if flags != source["options"] or case.next_input != source["next_input"]:
        raise ValueError("Fixture options or snapshot boundary differ from original Go")
    for label, tape in (("a", tape_a), ("b", tape_b)):
        if tape != source[label]:
            raise ValueError(f"Input {label} differs from original Go")
        (folder / f"{label}.json").write_bytes((json.dumps(tape) + "\n").encode())
    if digest(folder / "a.json") != source["source"]["input_sha256"]:
        raise ValueError("Input A bytes differ from the recorded Go digest")
    hashes = {path.relative_to(folder / "game").as_posix(): digest(path)
              for path in (folder / "game").rglob("*") if path.is_file()}
    if hashes != source["source"]["fixture_files"]:
        changed = sorted(path for path in hashes.keys() | source["source"]["fixture_files"].keys()
                         if hashes.get(path) != source["source"]["fixture_files"].get(path))
        raise ValueError(f"Fixture content differs from original Go: {', '.join(changed)}")
    return flags


def play_case(dotnet, assembly, expected_core, case, source, folder, reserve):
    if shutil.disk_usage(folder.parent).free < reserve:
        raise ValueError("Available storage is below the configured test reserve")
    flags = prepare_case(case, source, folder)
    common = [dotnet, assembly, "--root", folder / "game", *flags]
    branches = folder / "branches"
    binding = folder / "loaded-core.json"
    for name in ("a", "b"):
        args = [*common, "--input", folder / f"{name}.json", "--output", folder / f"full-{name}.json",
                "--details", folder / f"full-{name}-details.json"]
        if name == "a":
            args += ["--snapshot-at", str(case.next_input), "--branch-input", folder / "b.json",
                     "--branches", branches, "--core-binding", binding]
        with (folder / f"{name}.log").open("xb") as log:
            subprocess.run(args, stdout=log, stderr=subprocess.STDOUT, check=True, timeout=60)
    provenance = hits.read(binding)
    actual_core = Path(provenance["assembly"]).resolve()
    if actual_core != assembly.with_name("Ikemen.Core.dll") or provenance["sha256"] != expected_core or (
            digest(actual_core) != expected_core or provenance["trace_sha256"] != digest(folder / "full-a.json")):
        raise ValueError("Trace is not bound to the expected release core and uninterrupted A output")
    operations = hits.read(branches / "operations.json")
    expected_operations = [{"kind": "capture" if i == 0 else "restore", "branch": branch, "next_input": case.next_input}
                           for i, branch in enumerate(("a", "b", "a", "a-repeat"))]
    if operations != expected_operations:
        raise ValueError(f"Unexpected candidate capture/restore sequence: {operations}")
    native = source["operations"]
    boundary = case.next_input
    if native != [[kind, i, boundary, native[0][3]] for i, kind in enumerate(("SAVE", "LOAD", "LOAD"))]:
        raise ValueError(f"Unexpected Go save/load sequence: {native}")

    data, details = {}, {}
    for label, path in (("full_a", folder / "full-a"), ("full_b", folder / "full-b"),
                        ("loaded_a", branches / "a"), ("loaded_b", branches / "b"),
                        ("repeat_a", branches / "a-repeat")):
        values = hits.read(path.with_suffix(".json"))["frames"]
        details[label] = hits.read(path.with_name(path.name + "-details.json"))
        low = 0 if label.startswith("full") else boundary
        source_tape = source["b" if label.endswith("_b") else "a"]
        if [row["frame"] for row in values] != list(range(low, len(source_tape["inputs"]))) or (
                [row["input"] for row in values] != source_tape["inputs"][low:]):
            raise ValueError(f"{label}: incorrect numbered inputs or incomplete suffix")
        data[label] = [observation(row, detail) for row, detail in zip(values, details[label], strict=True)]
    if hits.read(branches / "boundary.json") != details["full_a"][max(0, boundary - 1):boundary]:
        raise ValueError("Candidate boundary does not identify the last completed frame")

    projected_fields = tuple(key for key in source["full_a"][0] if key not in {"sounds", "sound_events"})
    exact = {label: first_difference(source[label], data[label], label)
             for label in ("full_a", "full_b", "loaded_a", "loaded_b")}
    combat = {label: first_difference(source[label], data[label], label, projected_fields) for label in exact}
    # Candidate branches have their own restored logical mixer. These comparisons
    # cover the full published C# details including fields Go does not observe.
    repeat = {}
    for branch, baseline in (("loaded_b", "full_b"), ("loaded_a", "full_a"), ("repeat_a", "full_a")):
        expected = details[baseline][boundary:]
        actual = details[branch]
        try:
            hits.compare(expected, actual, branch)
        except (ValueError, TypeError) as difference:
            repeat[branch] = str(difference)
        else:
            repeat[branch] = None
    native_live = {}
    for name in ("a", "b"):
        continued, restored = source[f"full_{name}"][boundary:], source[f"loaded_{name}"]
        native_live[name] = {"difference": first_difference(continued, restored, f"go_live_{name}"),
                             "combat_difference": first_difference(continued, restored, f"go_live_{name}", projected_fields)}
    same_core = not any(repeat.values()) and not any(combat.values())
    # A copied mixer should match Go's uninterrupted branch, not the live device
    # after a rewind. Still require the live-Go combat projection for every case.
    fork_exact = {label: exact[label] for label in ("full_a", "full_b")}
    for name in ("a", "b"):
        label = f"loaded_{name}"
        fork_exact[label] = first_difference(source[f"full_{name}"][boundary:], data[label],
                                             f"independent_{name}")
    exact_cross = not any(fork_exact.values())
    branch_inputs = first_difference(data["loaded_a"], data["loaded_b"], "branch_inputs", ("input",))
    if case.changes and branch_inputs is None:
        raise ValueError("The restored A and B branches did not consume different future inputs")
    return {"next_input": boundary, "native_operations": native, "candidate_operations": operations,
            "loaded_core": provenance, "independent_core_repeat_differences": repeat,
            "native_live_rewind_differences": native_live, "known_native_live_audio_case": case.name in KNOWN_LIVE_AUDIO,
            "projected_go_combat_first_differences": combat, "full_go_first_differences": exact,
            "independent_go_first_differences": fork_exact,
            "branch_first_input_difference": branch_inputs,
            "verdict": "pass" if same_core and exact_cross else "behavior-difference",
            "observed_artifacts": {path.relative_to(folder).as_posix(): digest(path)
                                   for path in sorted(folder.rglob("*.json"))
                                   if (folder / "game") not in path.parents}}


def run(args):
    if digest(args.original) != ORIGINAL_SHA256:
        raise ValueError("Original Go snapshot archive digest differs")
    assembly = args.assembly.resolve(strict=True)
    if digest(assembly.with_name("Ikemen.Core.dll")) != args.core_sha256:
        raise ValueError("MatchTrace does not name the pinned release core")
    rows = read_rows(args.original)
    if set(rows) != {case.name for case in CASES} or any(
            row["source"]["upstream_commit"] != SOURCE_COMMIT or row["source"]["source_sha256"] != SOURCE_SHA256
            for row in rows.values()):
        raise ValueError("Frozen snapshot case registry or Go source differs")
    cap = args.output_cap_mib * MIB
    if not 1 <= args.output_cap_mib <= DEFAULT_CAP_MIB:
        raise ValueError("The output budget must be between 1 MiB and 1024 MiB")
    if not MIN_RESERVE_MIB <= args.reserve_mib <= DEFAULT_RESERVE_MIB:
        raise ValueError("The storage reserve must be between 2048 MiB and 12288 MiB")
    reserve = args.reserve_mib * MIB
    if shutil.disk_usage(args.output.parent).free < reserve + cap:
        raise ValueError("Available storage is below the test reserve plus the output budget")
    args.output.mkdir()
    cases = [case for case in CASES if not args.case or case.name in args.case]

    def attempt(case):
        try:
            observation = play_case(args.dotnet, assembly, args.core_sha256, case,
                                    rows[case.name], args.output / case.name, reserve)
        except (OSError, ValueError, TypeError, KeyError, IndexError, subprocess.SubprocessError) as error:
            observation = {"verdict": "unverifiable", "reason": str(error)}
        return case.name, observation

    with ThreadPoolExecutor(max_workers=2) as pool:
        results = dict(pool.map(attempt, cases))
    used = sum(path.stat().st_size for path in args.output.rglob("*") if path.is_file())
    verdicts = {item["verdict"] for item in results.values()}
    verdict = "behavior-difference" if "behavior-difference" in verdicts else (
        "pass" if verdicts == {"pass"} else "unverifiable")
    if used > cap:
        verdict = "unverifiable"
    report = {"verdict": verdict, "output_bytes": used, "output_cap_bytes": cap, "storage_reserve_bytes": reserve,
              "platform": platform.system(), "machine": platform.machine(),
              "original_go_sha256": ORIGINAL_SHA256, "cli_sha256": digest(assembly),
              "pinned_core_sha256": args.core_sha256, "cases": results}
    with (args.output / "receipt.json").open("x", encoding="utf-8", newline="\n") as result:
        json.dump(report, result, indent=2)
        result.write("\n")
    for name, item in results.items():
        print(name, item["verdict"], item.get("reason", ""), flush=True)
    return {"pass": 0, "behavior-difference": 1, "unverifiable": 2}[verdict]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--assembly", type=Path, required=True)
    parser.add_argument("--core-sha256", required=True)
    parser.add_argument("--original", type=Path, default=HERE / "original.jsonl.gz")
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--output-cap-mib", type=int, default=DEFAULT_CAP_MIB,
                        help="Output budget in MiB, separate from the storage reserve.")
    parser.add_argument("--reserve-mib", type=int, default=DEFAULT_RESERVE_MIB,
                        help="Free-space floor in MiB (default: 12288; use a dedicated volume if lowering it).")
    parser.add_argument("--case", action="append", choices=[case.name for case in CASES])
    raise SystemExit(run(parser.parse_args()))
