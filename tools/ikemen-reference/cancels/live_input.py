"""Record real X11 keyboard events in a private Xvfb Godot window; verify against the Go loop."""
import argparse
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import time

from capture import record
from cases import BY_NAME, prepare
from verify import hits, observed

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE.parent))
from x11_keyboard import Keyboard, owned_window


def run(godot, dotnet, assembly, build, output):
    output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as folder:
        work = Path(folder)
        game = work / "game"
        prepare(game, BY_NAME["normal-only"])
        replay = output / "keyboard.replay.json"
        trace, detail = work / "godot-trace.json", work / "godot-detail.json"
        args = [godot, "--path", HERE.parents[2] / "samples/WalkingMatch", "--rendering-method", "gl_compatibility",
                "--max-fps", "60", "--quit-after", "240", "--", "--preset", "hit-confirm", "--record", replay,
                "--trace", trace, "--details", detail]
        with (work / "display.log").open("wb") as log:
            proc = subprocess.Popen(args, stdout=log, stderr=log)
            keyboard = Keyboard()
            try:
                keyboard.focus(owned_window(proc, "Ikemen Walking Match"))
                time.sleep(.60)
                for _ in range(3):
                    keyboard.key("f", True)
                    time.sleep(.023)
                    keyboard.key("f", False)
                    time.sleep(.022)
                    keyboard.key("s", True)
                    time.sleep(.023)
                    keyboard.key("d", True)
                    time.sleep(.023)
                    keyboard.key("s", False)
                    keyboard.key("r", True)
                    time.sleep(.029)
                    keyboard.key("r", False)
                    keyboard.key("d", False)
                    time.sleep(.45)
                proc.wait(timeout=25)
            finally:
                keyboard.close()
                if proc.poll() is None:
                    proc.terminate()
                    proc.wait(timeout=10)
        if proc.returncode or "ERROR:" in (work / "display.log").read_text():
            raise RuntimeError((work / "display.log").read_text()[-1900:])
        saved = hits.read(replay)
        seed = saved["seed"]
        source = output / "keyboard-input.json"
        source.write_bytes((json.dumps({"schema": 1, "seed": seed, "inputs": saved["inputs"]}) + "\n").encode())
        reference = record(build, game, source, work / "go.json")
        rows = [observed(r, d) for r, d in zip(hits.read(trace)["frames"], hits.read(detail), strict=True)]
        hits.compare(reference["frames"], rows, "keyboard")
        specials = [r["frame"] for r in rows if r["players"][0]["state"] == 220 and r["script_start"][0]["state"] != 220]
        if not specials:
            raise ValueError("The OS input did not produce an actual cancel. Inspect the saved tape.")
        fresh, fresh_details = work / "replay.json", work / "replay-detail.json"
        subprocess.run([dotnet, assembly, "--root", game, "--replay", replay, "--output", fresh, "--details", fresh_details], check=True)
        if trace.read_bytes() != fresh.read_bytes() or detail.read_bytes() != fresh_details.read_bytes():
            raise ValueError("A fresh MatchTrace replay differed from the live Godot run")
        out = output / "keyboard-frames.jsonl"
        with out.open("x", encoding="utf-8", newline="\n") as stream:
            for row in rows:
                stream.write(json.dumps(row, separators=(",", ":")) + "\n")
        summary = {"input": "X11 XTest physical keys F, S, D, R; no diagnostic input tape supplied", "frames": len(rows),
                   "entered_special": specials, "hits": [r["frame"] for r in rows if r["contacts"]], "seed": seed,
                   "trace_sha256": hits.digest(trace), "details_sha256": hits.digest(detail), "frames_sha256": hits.digest(out),
                   "original_provenance": reference["provenance"], "replay_sha256": hits.digest(replay)}
        (output / "keyboard.json").write_text(json.dumps(summary, indent=2) + "\n")
        print(json.dumps({k: summary[k] for k in ("frames", "entered_special", "hits")}))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", required=True)
    parser.add_argument("--dotnet", default="dotnet")
    parser.add_argument("--assembly", type=Path, required=True)
    parser.add_argument("--build", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    run(args.godot, args.dotnet, args.assembly.resolve(), args.build.resolve(), args.output.resolve())
