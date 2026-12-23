"""Capture the six stock story paths plus both decoder timelines in a new, headless-only sandbox."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
from zipfile import ZipFile

SAMPLE = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(SAMPLE))
sys.path.insert(0, str(SAMPLE.parents[1] / "tools"))
from prepare_duel import prepare
from check_cpu_stock_media import RELEASE
from verify_cpu_webm_schedule import verify, MOVIES


def sha(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def run(stock, godot, root):
    if sha(stock) != RELEASE:
        raise ValueError("Not the frozen stock release")
    root.mkdir(parents=True, exist_ok=False)
    game = root / "game"
    prepare(game, sample_keys=False)
    files = ["data/ikemen1/logo.def", "data/ikemen1/credits.def", "data/ikemen1/system.sff",
             *(f"video/{name}.webm" for name in MOVIES)]
    with ZipFile(stock) as archive:
        for path in files:
            target = game / path
            target.parent.mkdir(parents=True, exist_ok=True)
            with target.open("xb") as output:
                output.write(archive.read(path))
    build = SAMPLE / ".godot/mono/temp/bin/Debug"
    identities = dict(stock=RELEASE, godot=sha(godot),
                      files={p: sha(game / p) for p in files},
                      assemblies={a: sha(build / a) for a in ["InputInspector.dll", "Ikemen.Core.dll", "Ikemen.Godot.dll"]})
    (root / "manifest.json").write_text(json.dumps(identities, indent=2) + "\n", encoding="utf8")
    env = dict(os.environ, SDL_VIDEODRIVER="dummy", SDL_AUDIODRIVER="dummy",
               HOME=str(root / "home"), XDG_DATA_HOME=str(root / "profile"))
    for key in ("DISPLAY", "WAYLAND_DISPLAY"):
        env.pop(key, None)
    for name in MOVIES:
        for kind in "va":
            cmd = ["ffprobe", "-v", "error", "-threads", "1", "-select_streams", kind + ":0", "-show_entries",
                   "stream=codec_name,time_base,sample_rate:frame=pts,duration,nb_samples", "-of", "json",
                   str(game / "video" / (name + ".webm"))]
            data = json.loads(subprocess.check_output(cmd, env=env, timeout=60))
            (root / f"{name}-{kind}.json").write_text(json.dumps(data, separators=(",", ":"))+"\n", encoding="utf8")
    command = [str(godot), "--headless", "--audio-driver", "Dummy", "--disable-render-loop", "--single-threaded-scene",
               "--fixed-fps", "60", "--path", str(SAMPLE), "res://tests/DesktopMediaScheduleCheck.tscn",
               "--", "-nosound", "-nojoy", str(game), str(root / "story.json")]
    with (root / "observe.log").open("xb") as log:
        subprocess.run(command, stdout=log, stderr=subprocess.STDOUT, env=env, check=True, timeout=360)
    for a, expected in identities["assemblies"].items():
        if sha(build / a) != expected:
            raise RuntimeError(f"{a} changed during capture")
    print(json.dumps(verify(root), indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for flag in ("--stock", "--godot", "--output"):
        parser.add_argument(flag, type=Path, required=True)
    args = parser.parse_args()
    run(args.stock.resolve(), args.godot.resolve(), args.output.resolve())
