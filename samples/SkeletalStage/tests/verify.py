"""Run actual Go, C#, Godot 2D/3D, and rendered pose comparisons. Run with an active display."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import tempfile

SAMPLE = Path(__file__).resolve().parents[1]
ROOT = SAMPLE.parents[1]
REFERENCE = ROOT / "tools/ikemen-reference"
FIGHTER = "chars/reference-walker/reference-walker.def"


def run(command, env, log):
    with log.open("w") as output:
        proc = subprocess.run(command, cwd=ROOT, env=env, stdout=output, stderr=subprocess.STDOUT,
                              timeout=150)
    text = log.read_text(errors="replace")
    if proc.returncode or any(line.startswith("ERROR:") for line in text.splitlines()):
        raise RuntimeError(f"{log.name}: exit {proc.returncode}\n{text[-3000:]}")


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--go-build", type=Path, required=True)
    parser.add_argument("--godot", default=os.environ.get("GODOT_MONO", "godot"))
    parser.add_argument("--dotnet", default=os.environ.get("DOTNET", "dotnet"))
    parser.add_argument("--turn", action="store_true", help="also exercise the real side switch from movement ticket 17")
    args = parser.parse_args()
    output = args.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    env = dict(os.environ, SDL_AUDIODRIVER="dummy")
    engine = [args.godot, "--path", str(SAMPLE), "--rendering-method", "gl_compatibility", "--audio-driver", "Dummy"]
    run([args.dotnet, "build", "samples/SkeletalStage/SkeletalStage.csproj"], env, output / "build.log")
    run([args.dotnet, "run", "--project", "tests/Ikemen.Skeletal3D.Tests"], env, output / "map.log")
    run(engine + ["--headless", "--editor", "--import"], env, output / "import.log")
    run(engine + ["res://tests/PresentationCheck.tscn", "--", str(REFERENCE / "fixture")], env, output / "element.log")
    results = {}
    with tempfile.TemporaryDirectory(prefix="skeletal-stage-matches-") as temp:
        temporary = Path(temp)
        matches = [("walk", REFERENCE / "fixture", REFERENCE / "cases/walk.json")]
        both = temporary / "both-input.json"
        both.write_text(json.dumps({"schema": 1, "seed": 1729,
                                   "inputs": [[0, 0]] * 6 + [[8, 4]] * 8 + [[0, 0]] * 4}) + "\n")
        matches.append(("opposed", REFERENCE / "fixture", both))
        if args.turn:
            for case in ("cross", "embedded"):
                game = temporary / case
                inputs = temporary / (case + "-input.json")
                run([sys.executable, str(REFERENCE / "movement/movement_cases.py"), case, str(game), str(inputs)],
                    env, output / (case + "-input.log"))
                matches.append((case, game, inputs))
        for name, root, source_tape in matches:
            folder = output / name
            folder.mkdir(exist_ok=True)
            tape = folder / "input.json"
            tape.write_bytes(source_tape.read_bytes())
            expected = folder / "go.json"
            run([sys.executable, str(REFERENCE / "reference.py"), "record", "--build", str(args.go_build.resolve()),
                 "--input", str(tape), "--fixture", str(root), "--output", str(expected)],
                env, folder / "go.log")
            core = folder / "core.json"
            run([args.dotnet, "run", "--project", "tools/MatchTrace", "--", "--root", str(root), "--p1", FIGHTER,
                 "--p2", FIGHTER, "--config", "reference/config.ini", "--stage", "stages/reference-flat.def",
                 "--fight", "reference/fight.def", "--input", str(tape), "--output", str(core)], env, folder / "core.log")
            variants = {"core": core}
            host_root = [] if name == "embedded" else ["--root", str(root)]
            for slot in (0, 1, 2):
                label = f"slot-{slot}"
                trace = folder / (label + ".json")
                run(engine + ["--fixed-fps", "60", "--", *host_root, "--input", str(tape),
                              "--trace", str(trace), "--model-slot", str(slot)], env, folder / (label + ".log"))
                variants[label] = trace
            for label, trace in variants.items():
                run([sys.executable, str(REFERENCE / "reference.py"), "compare", str(expected), str(trace)], env,
                    folder / (label + "-compare.json"))
                if trace.read_bytes() != core.read_bytes():
                    raise ValueError(f"{name}/{label}: trace changed when changing presentations")
            results[name] = {"frames": len(json.loads(tape.read_bytes())["inputs"]), "input_sha256": digest(tape),
                             "original_sha256": digest(expected), "core_and_all_presentations_sha256": digest(core)}
            if name in ("opposed", "cross"):
                visual = folder / "render"
                visual.mkdir(exist_ok=True)
                pose_env = dict(env, IKEMEN_STAGE_EVIDENCE=str(visual), IKEMEN_TURN_TAPE=str(tape) if name == "cross" else "")
                run(engine + ["res://tests/StageRenderCheck.tscn", "--", "--root", str(root)], pose_env, folder / "render.log")
                results[name]["poses"] = json.loads((visual / "poses.json").read_bytes())
    (output / "comparison.json").write_text(json.dumps(results, indent=2) + "\n")
    print("PASS pinned Go, headless C# and all three Godot bindings:", {k: v["frames"] for k, v in results.items()})


if __name__ == "__main__":
    main()
