"""Replay the movement oracles through the standalone core and the actual Godot scene."""
import argparse
import json
from pathlib import Path
import shutil
import sys
import tempfile

from compare_movement import compare, original
from movement_cases import CASES, FIGHTER, HERE, prepare

ROOT = HERE.parents[2]
sys.path.insert(0, str(ROOT / "tools/MatchTrace"))
from verify_hosts import run, sha


def verify(dotnet, godot, output):
    output.mkdir(parents=True, exist_ok=True)
    sample = ROOT / "samples/WalkingMatch"
    project = ROOT / "tools/MatchTrace"
    run(dotnet, "build", project / "MatchTrace.csproj", "-c", "Release")
    run(dotnet, "build", sample / "WalkingMatch.csproj")
    run(godot, "--headless", "--path", sample, "--editor", "--import")
    cases = original(HERE / "original.jsonl")
    records, shots = [], []
    with tempfile.TemporaryDirectory() as temp:
        for name in CASES:
            folder = Path(temp) / name
            folder.mkdir()
            game, tape = folder / "game", folder / "input.json"
            prepare(game, tape, name)
            data = ["--root", game, "--config", "reference/config.ini", "--p1", FIGHTER,
                    "--p2", "chars/second/reference-walker.def" if name == "weighted" else FIGHTER,
                    "--stage", "stages/reference-flat.def", "--fight", "reference/fight.def", "--input", tape]
            core, details = folder / "core.json", folder / "core-details.json"
            run(dotnet, project / "bin/Release/net8.0/MatchTrace.dll", *data, "--output", core, "--details", details)
            difference = compare(cases[name], core, details)
            if difference:
                raise ValueError(f"{name} core: {difference}")
            # Walk and cross in the editor's installed default example as well as user-supplied roots.
            godot_data = ["--input", tape] if name == "embedded" else data
            hosts = []
            for fps in (30, 120):
                trace, debug = folder / f"godot-{fps}.json", folder / f"godot-{fps}-detail.json"
                log = run(godot, "--headless", "--path", sample, "--fixed-fps", fps, "--", *godot_data,
                          "--trace", trace, "--details", debug)
                if core.read_bytes() != trace.read_bytes() or details.read_bytes() != debug.read_bytes():
                    raise ValueError(f"{name} Godot {fps} FPS differs from core: {compare(cases[name], trace, debug)}")
                renders = next(int(s.split()[1]) for s in log.splitlines() if s.startswith("RENDER_FRAMES "))
                hosts.append({"fps": fps, "render_frames": renders, "trace_sha256": sha(trace), "details_sha256": sha(debug)})
            records.append({"case": name, "game_root": "embedded" if name == "embedded" else "external", "logic_frames": len(cases[name]), "tape_sha256": sha(tape),
                            "trace_sha256": sha(core), "details_sha256": sha(details), "godot": hosts})
            if name in ("cross", "right-corner"):
                run(godot, "--path", sample, "--rendering-method", "gl_compatibility", "--fixed-fps", 60,
                    "--write-movie", folder / "movie.png", "--", *data, "--trace", folder / "movie-trace.json")
                if core.read_bytes() != (folder / "movie-trace.json").read_bytes():
                    raise ValueError(f"{name}: the displayed replay changed the simulation")
                for index in ((18, 36) if name == "cross" else (54,)):
                    shot = output / f"{name}-frame-{index}.png"
                    shutil.copyfile(folder / f"movie{index:08}.png", shot)
                    shots.append({"case": name, "frame": index, "file": shot.name, "sha256": sha(shot)})
    summary = {"source_commit": run("git", "rev-parse", "HEAD").strip(),
               "upstream_recording_sha256": sha(HERE / "original.jsonl"),
               "godot": run(godot, "--version").strip(), "dotnet": run(dotnet, "--version").strip(),
               "comparisons": records, "screenshots": shots}
    (output / "comparison.json").write_text(json.dumps(summary, indent=2) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--godot", required=True)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    verify(args.dotnet, args.godot, args.output)
