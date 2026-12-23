"""Rebuild the two sound matches and verify the real Go channel, CLI trace and Godot's mixed PCM."""
import argparse
import json
from pathlib import Path
import re
import subprocess
import tempfile

from capture import HERE, capture, prepare

ROOT = HERE.parents[2]
SAMPLE = ROOT / "samples/WalkingMatch"
FIGHTER = "chars/reference-walker/reference-walker.def"


def run(*args):
    cmd = [str(x) for x in args]
    child = subprocess.run(cmd, text=True, capture_output=True, timeout=100)
    if child.returncode or "ERROR:" in child.stderr:
        raise RuntimeError(f"{cmd[0]} exit {child.returncode}\n{child.stdout[-1800:]}\n{child.stderr[-1800:]}")
    return child.stdout


def verify(build, godot, dotnet, driver):
    original = capture(build)
    if original != json.loads((HERE / "original.json").read_bytes()):
        raise ValueError("Fresh Go SoundVar observations disagree with the pinned original.")
    run(dotnet, "build", SAMPLE / "WalkingMatch.csproj", "--nologo")
    run(dotnet, "build", ROOT / "tools/MatchTrace/MatchTrace.csproj", "-c", "Release", "--nologo")
    run(godot, "--headless", "--editor", "--path", SAMPLE, "--import")
    result = {"go": original["build"], "godot": run(godot, "--version").strip(), "audio_driver": driver, "cases": {}}
    with tempfile.TemporaryDirectory(prefix="ikemen-sound16-") as temp:
        root = Path(temp)
        tape = root / "inputs.json"
        tape.write_text(json.dumps({"schema": 1, "seed": 174, "inputs": [[0, 0]] * 12}))
        for name, expected in original["cases"].items():
            game = root / name
            identity = prepare(game, name)
            details = root / "details.json"
            run(dotnet, ROOT / "tools/MatchTrace/bin/Release/net8.0/MatchTrace.dll", "--root", game,
                "--config", "reference/config.ini", "--p1", FIGHTER, "--p2", FIGHTER, "--stage",
                "stages/reference-flat.def", "--fight", "reference/fight.def", "--input", tape,
                "--output", root / "trace.json", "--details", details)
            frames = json.loads(details.read_bytes())
            channels = []
            events = []
            for frame in frames:
                events.extend(frame["sound_events"])
                for p in (frame["player1"], frame["player2"]):
                    voice = next((c for c in p["sound_channels"] if c["channel"] == 1), {})
                    channels.append((frame["tick"], p["slot"], bool(voice), voice.get("group", -1),
                                     voice.get("number", -1), voice.get("samples", 0), voice.get("volume_scale", 0)))
            readings = [tuple(row[k] for k in ("tick", "slot", "playing", "group", "number", "samples", "volume_scale"))
                        for row in expected["channels"]]
            if any(identity[k] != expected[k] for k in identity) or channels != readings:
                raise ValueError(f"{name}: imported asset or character channel differs from the running Go interpreter")
            # The real sound changes three times on each player's logical channel in these two fixtures.
            player1 = [row for row in readings if row[1] == 1]
            transitions = [b[0] for a, b in zip(player1, player1[1:]) if a[2:] != b[2:]]
            render = {}
            for fps in (30, 120):
                log = run(godot, "--path", SAMPLE, "--max-fps", fps, "--audio-driver", driver,
                          "res://tests/SoundPlaybackCheck.tscn", "--", "--root", game)
                proof = re.search(r"SOUND_OK ticks=([\d,]+) starts=(\d+) stops=(\d+) render_frames=(\d+) mix_frames=(\d+) peak=([\d.eE+-]+)", log)
                if proof is None or list(map(int, proof[1].split(","))) != transitions:
                    raise ValueError(f"{name} at {fps}: no native mixer proof for the Go transition ticks\n{log[-1200:]}")
                starts, stops, renders, samples = map(int, proof.groups()[1:5])
                render[str(fps)] = {"start": starts, "stop": stops, "render_frames": renders,
                                    "stereo_pcm_frames": samples, "peak": float(proof[6])}
            result["cases"][name] = {**identity, "inputs": [[0, 0]] * len(frames), "seed": 174,
                                     "matched_go_channel_readings": len(readings), "events": events, "godot": render}
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--audio-driver", default="PulseAudio")
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    report = verify(args.build.resolve(), args.godot, args.dotnet, args.audio_driver)
    args.output.write_text(json.dumps(report, indent=2) + "\n")
    print(f"{len(report['cases'])} sound matches, 48 channel readings, 4 Godot mixer runs")
