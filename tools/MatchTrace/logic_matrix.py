"""Compare a freshly built MatchTrace against pinned Go with no display requirement on the candidate."""
import argparse
import json
from pathlib import Path
import shutil
import subprocess
import sys

from verify_hosts import ROOT, REF, CASES, FIGHTER, prepare, capture, sha

sys.path.insert(0, str(REF))
from reference import REVISION, ARCHIVE_SHA256

FROZEN_SHA256 = {
    "walk": "bd3a822d09b34c9c9be2ce4b58a0bcd9f123266a1dc9cd3a2fda66e1f7f5078d",
    "walk-delayed": "929a23ea7318e56696887bab3148bf41320e223060840b7945cd68dcdfa568b9",
    "matches": "d2faadc622f836dbd04cce096b7fc5ff3463c0d13ea883da2e0148165012c645",
}


def verify_frozen(name, path):
    if sha(path) != FROZEN_SHA256[name]:
        raise ValueError(f"Frozen {name} observation digest differs")


def run_process(command, log, timeout=90):
    with log.open("x", encoding="utf-8") as stream:
        return subprocess.run([str(arg) for arg in command], cwd=ROOT, stdout=stream,
                              stderr=subprocess.STDOUT, timeout=timeout).returncode


def read(path):
    return json.loads(path.read_bytes(), parse_int=lambda text: -0.0 if text == "-0" else int(text))


def write(path, value):
    with path.open("x", encoding="utf-8") as stream:
        json.dump(value, stream, indent=2, allow_nan=False)
        stream.write("\n")


def case_run(name, args, originals, work):
    work.mkdir()
    reference = work / "go.json"
    if name in CASES:
        game = work / "fixture"
        prepare(game, name)
        tape = work / "input.json"
        seed, inputs = CASES[name]
        tape.write_text(json.dumps({"schema": 1, "seed": seed, "inputs": inputs}), encoding="utf-8")
        write(reference, originals[name]["trace"])
        # Historical Go cases add observation-only RunOrder prints to the otherwise same fixture.
        observed = work / "go-fixture"
        prepare(observed, name, observe=True)
    else:
        game = observed = REF / "fixture"
        tape = REF / "cases" / f"{name}.json"
        if args.reference_build:
            code = run_process([sys.executable, REF / "reference.py", "record", "--build", args.reference_build,
                                "--fixture", game, "--input", tape, "--output", reference], work / "go.log")
            if code:
                raise ValueError(f"Live Go recorder exited {code}; see go.log")
        else:
            archived = REF / "evidence" / f"{name}.json"
            verify_frozen(name, archived)
            shutil.copyfile(archived, reference)
    released = read(reference)
    witness = released["provenance"]
    used = {path.relative_to(observed).as_posix(): sha(path)
            for path in observed.rglob("*") if path.is_file()}
    if (witness["upstream_commit"], witness["source_sha256"], witness["input_sha256"], witness["fixture_files"]) != (
            REVISION, ARCHIVE_SHA256, sha(tape), used):
        raise ValueError("Go source, input, or fixture does not match the pinned evidence")
    input_tape = read(tape)
    frames = released["frames"]
    if not frames or released["seed"] != input_tape["seed"] or [r["input"] for r in frames] != input_tape["inputs"]:
        raise ValueError("Reference did not consume the declared nonempty input tape and seed")
    core = args.assembly.with_name("Ikemen.Core.dll")
    if sha(core) != args.core_sha256:
        raise ValueError("Candidate Core differs from supplied build digest")
    trace = work / "candidate.json"
    code = run_process([args.dotnet, args.assembly, "--root", game, "--config", "reference/config.ini",
                        "--p1", FIGHTER, "--p2", FIGHTER, "--fight", "reference/fight.def",
                        "--stage", "stages/reference-flat.def", "--input", tape, "--output", trace,
                        "--details", work / "candidate-details.json"], work / "candidate.log")
    if code or sha(core) != args.core_sha256:
        raise ValueError(f"Candidate failed or Core changed (exit {code})")
    candidate = read(trace)
    if candidate["seed"] != input_tape["seed"]:
        raise ValueError("Candidate trace did not report the declared seed")
    difference = work / "comparison.json"
    result = run_process([sys.executable, REF / "reference.py", "compare", reference, trace,
                          "--require-tick-span", frames[0]["tick"], frames[-1]["tick"]], difference)
    if result not in (0, 1):
        raise ValueError(f"Trace validation exited {result}; see comparison.json")
    return {"status": "pass" if result == 0 else "behavior-difference", "frames": len(frames),
            "input_sha256": sha(tape), "go_trace_sha256": sha(reference), "candidate_trace_sha256": sha(trace),
            "go_binary_sha256": witness["binary_sha256"], "comparison": read(difference)}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    source = parser.add_mutually_exclusive_group(required=True)
    source.add_argument("--reference-build", type=Path, help="Run existing pinned Go reference (requires its configured runtime).")
    source.add_argument("--frozen-reference", action="store_true", help="Reuse pinned recorded frames; does not run Go.")
    parser.add_argument("--assembly", type=lambda path: Path(path).resolve(), required=True)
    parser.add_argument("--core-sha256", required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--output", type=lambda path: Path(path).resolve(), required=True)
    parser.add_argument("--case", choices=("walk", "walk-delayed", *CASES), action="append")
    args = parser.parse_args()
    args.output.mkdir()
    cases = args.case or ["walk", "walk-delayed", *CASES]
    originals = {}
    archive_error = None
    if any(name in CASES for name in cases):
        archive = args.output / "live-original.json" if args.reference_build else REF / "matches/original.json"
        try:
            if args.reference_build:
                capture(args.reference_build.resolve(), archive)
            else:
                verify_frozen("matches", archive)
            originals = read(archive)
        except (RuntimeError, OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError) as error:
            archive_error = str(error)

    results = {}
    for name in dict.fromkeys(cases):
        try:
            if name in CASES and archive_error is not None:
                raise ValueError(archive_error)
            results[name] = case_run(name, args, originals, args.output / name)
        except (OSError, ValueError, KeyError, TypeError, subprocess.SubprocessError) as error:
            results[name] = {"status": "unverifiable", "reason": str(error)}
        print(f'{name}: {results[name]["status"]}', flush=True)
    source_kind = "live-go-capture" if args.reference_build else "frozen-go-observation"
    write(args.output / "receipt.json", {"reference_mode": source_kind, "candidate_mode": "fresh-matchtrace-run",
        "candidate_assembly_sha256": sha(args.assembly), "candidate_core_sha256": args.core_sha256,
        "scope": "battle-logic-only", "not_run": ["native pixels", "physical audio", "physical controls"], "cases": results})
    return max({"pass": 0, "behavior-difference": 1, "unverifiable": 2}[row["status"]] for row in results.values())


if __name__ == "__main__":
    raise SystemExit(main())
