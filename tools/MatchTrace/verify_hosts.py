"""Regenerate the five real Go / .NET / Godot match comparisons, the diagnostic and the screenshot."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

ROOT = Path(__file__).resolve().parents[2]
REF = ROOT / "tools/ikemen-reference"
TOOL = ROOT / "tools/MatchTrace"
SAMPLE = ROOT / "samples/WalkingMatch"
sys.path.insert(0, str(REF / "matches"))
from cases import CASES, FIGHTER, prepare
from capture import capture


def run(*arguments, expected=0):
    process = subprocess.run([str(a) for a in arguments], cwd=ROOT, capture_output=True, text=True, timeout=150)
    if process.returncode != expected or "ERROR:" in process.stderr:
        raise RuntimeError(process.stdout[-1800:] + process.stderr[-1800:])
    return process.stdout


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def compare(before, after):
    run(sys.executable, REF / "reference.py", "compare", before, after)


def verify(dotnet, godot, build, output):
    output.mkdir(parents=True, exist_ok=True)
    run(dotnet, "build", TOOL / "MatchTrace.csproj", "-c", "Release")
    run(dotnet, "build", SAMPLE / "WalkingMatch.csproj")
    run(godot, "--headless", "--path", SAMPLE, "--editor", "--import")
    matrix = []
    with tempfile.TemporaryDirectory() as directory:
        work = Path(directory)
        original = work / "extra-original.json"
        capture(build, original)
        if original.read_bytes() != (REF / "matches/original.json").read_bytes():
            raise ValueError("The repeated three-match Go capture differs from the recorded original.")
        records = json.loads(original.read_bytes())

        for name in ("walk", "walk-delayed", *CASES):
            case = work / name
            case.mkdir()
            expected = case / "go.json"
            if name in CASES:
                game = case / "game"
                prepare(game, name)
                tape = case / "input.json"
                seed, inputs = CASES[name]
                tape.write_text(json.dumps({"schema": 1, "seed": seed, "inputs": inputs}))
                expected.write_text(json.dumps(records[name]["trace"]))
            else:
                game = REF / "fixture"
                tape = REF / "cases" / f"{name}.json"
                run(sys.executable, REF / "reference.py", "record", "--build", build, "--fixture", game,
                    "--input", tape, "--output", expected)
                compare(REF / "evidence" / f"{name}.json", expected)

            host_args = ["--root", game, "--config", "reference/config.ini", "--p1", FIGHTER, "--p2", FIGHTER,
                         "--fight", "reference/fight.def", "--stage", "stages/reference-flat.def", "--input", tape]
            core = output / f"{name}-core.json"
            details = case / "details.json"
            run(dotnet, TOOL / "bin/Release/net8.0/MatchTrace.dll", *host_args, "--output", core, "--details", details)
            compare(expected, core)
            render_runs = []
            for fps in (30, 120):
                destination = output / f"{name}-godot-{fps}.json"
                log = run(godot, "--headless", "--path", SAMPLE, "--fixed-fps", fps, "--", *host_args, "--trace", destination)
                compare(expected, destination)
                if core.read_bytes() != destination.read_bytes():
                    raise ValueError(f"{name} at {fps} FPS: port trace bytes differ across hosts")
                count = next(int(line.split()[1]) for line in log.splitlines() if line.startswith("RENDER_FRAMES "))
                render_runs.append({"fixed_render_fps": fps, "render_frames": count,
                                    "path": destination.name, "sha256": sha(destination)})
            matrix.append({"case": name, "input_sha256": sha(tape), "frames": len(json.loads(core.read_bytes())["frames"]),
                           "core": {"path": core.name, "sha256": sha(core)}, "godot": render_runs})
            if name == "walk-delayed":
                diagnostic = run(sys.executable, TOOL / "first_difference.py", REF / "evidence/walk.json", core,
                                 "--candidate-details", details, expected=1)
                (output / "delay-comparison.json").write_text(diagnostic)

        # The unmodified consumer entry loads its embedded assets. The movie is taken on an actual display.
        movie_trace = work / "movie-trace.json"
        run(godot, "--path", SAMPLE, "--rendering-method", "gl_compatibility", "--fixed-fps", "60",
            "--write-movie", work / "walking.png", "--", "--input", REF / "cases/walk.json", "--trace", movie_trace)
        compare(REF / "evidence/walk.json", movie_trace)
        shot = output / "walking-frame-10.png"
        shutil.copyfile(work / "walking00000010.png", shot)
        summary = {"source_commit": run("git", "rev-parse", "HEAD").strip(),
                   "platform": sys.platform, "godot": run(godot, "--version").strip(),
                   "dotnet_sdk": run(dotnet, "--version").strip(), "original_build": json.loads((build / "build.json").read_bytes()),
                   "extra_original_capture_sha256": sha(original),
                   "screenshot": {"path": shot.name, "sha256": sha(shot), "frame": 10, "engine_tick": 14},
                   "comparisons": matrix}
        (output / "comparison.json").write_text(json.dumps(summary, indent=2) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--godot", required=True)
    parser.add_argument("--reference-build", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    verify(args.dotnet, args.godot, args.reference_build.resolve(), args.output.resolve())
