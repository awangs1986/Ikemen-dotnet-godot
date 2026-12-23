"""Create original test tones and run the deployed BGM opener under a true headless driver."""
import argparse
import hashlib
import io
import json
import math
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import wave
from zipfile import ZipFile

SAMPLE = Path(__file__).resolve().parents[1]
sys.path[:0] = [str(SAMPLE), str(SAMPLE.parents[1] / "tools")]
from prepare_duel import prepare
from check_tracker_music import fasttracker_module, protracker_module, screamtracker_module, impulsetracker_module
from check_midi_music import midi
from verify_cpu_bgm_open import FONTS, FONT_CASES, names

NATIVE = "7a89f63b8149b9b00b5f07d1462f03e27fe0d05b1ab2431bfb6c160d4ca2122e"


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream, "sha256").hexdigest()


def tones():
    data = io.BytesIO()
    with wave.open(data, "wb") as writer:
        writer.setparams((1, 2, 48000, 0, "NONE", ""))
        writer.writeframes(b"".join(struct.pack("<h", int(10000 * math.sin(i*2*math.pi*440/48000)))
                                    for i in range(24000)))
    wav = data.getvalue()
    assets = {"wav": wav, "mid": midi(), "midi": midi(), "mod": protracker_module(), "xm": fasttracker_module(),
              "it": impulsetracker_module(), "s3m": screamtracker_module()}
    for ext in ("flac", "ogg", "mp3"):
        assets[ext] = subprocess.check_output(["ffmpeg", "-v", "error", "-f", "wav", "-i", "pipe:0",
            "-threads", "1", "-ar", "48000", "-f", ext, "pipe:1"], input=wav, timeout=20)
    yield "valid.zzz", wav
    for ext, raw in assets.items():
        yield "tone." + ext, raw
        yield "cut." + ext, raw[:8]
        yield "wrong." + ext, assets["ogg"] if ext == "wav" else wav
        yield "bad." + ext, b"no media here" * 8


def stage(game, font):
    prepare(game, sample_keys=False)
    shutil.copyfile(font, game / "probe.sf2")
    with (game / "save/config.ini").open("a", encoding="utf8") as config:
        config.write("\n[Sound]\nSoundFont = probe.sf2\nSampleRate = 48000\nBGMRAMBuffer = 0\n")
    with ZipFile(game / "pack.zip", "x") as archive:
        for path, data in tones():
            (game / path).write_bytes(data)
            archive.writestr(path, data)
    (game / "paths.txt").write_text("\n".join(sorted(names())) + "\n", encoding="utf8")
    for mode in FONTS:
        root = game.parent / mode
        shutil.copytree(game, root, ignore=shutil.ignore_patterns("probe.sf2"))
        if mode == "damaged":
            (root / "probe.sf2").write_bytes(b"malformed sound font")
        if mode == "empty":
            config = root / "save/config.ini"
            config.write_text(config.read_text(encoding="utf8").replace("SoundFont = probe.sf2", "SoundFont ="),
                              encoding="utf8")
        (root / "paths.txt").write_text("\n".join(FONT_CASES) + "\n", encoding="utf8")


def run(root, godot, font, plugin):
    if digest(plugin) != NATIVE:
        raise ValueError("Expected the frozen 4.7.2 Linux IkemenMusicStream extension")
    root.mkdir(parents=True, exist_ok=False)
    project = root / "host"
    audio = project / "native/audio_ducking"
    audio.mkdir(parents=True)
    (project / "tests").mkdir()
    shutil.copyfile(plugin, audio / "libikemen_sfx.so")
    descriptor = "native/audio_ducking/ikemen_sfx.gdextension"
    (project / descriptor).write_text('[configuration]\nentry_symbol = "ikemen_sfx_library_init"\n'
        'compatibility_minimum = "4.7.2"\nreloadable = false\n\n[libraries]\n'
        'linux.x86_64 = "res://native/audio_ducking/libikemen_sfx.so"\n', encoding="utf8")
    shutil.copyfile(SAMPLE / "project.godot", project / "project.godot")
    binaries = Path(".godot/mono/temp/bin/Debug")
    shutil.copytree(SAMPLE / binaries, project / binaries)
    for ext in ("cs", "tscn"):
        script = Path("tests/DesktopBgmOpenCheck." + ext)
        shutil.copyfile(SAMPLE / script, project / script)
    (project / ".godot/extension_list.cfg").write_text("res://" + descriptor + "\n", encoding="utf8")
    stage(root / "normal", font)
    manifest = {p.relative_to(root).as_posix(): digest(p) for p in sorted(root.rglob("*")) if p.is_file()}
    manifest["godot"] = digest(godot)
    (root / "manifest.json").write_text(json.dumps(manifest, indent=2)+"\n", encoding="utf8")
    env = dict(os.environ, HOME=str(root / "home"), XDG_DATA_HOME=str(root / "xdg"),
               SDL_VIDEODRIVER="dummy", SDL_AUDIODRIVER="dummy")
    env.pop("DISPLAY", None)
    env.pop("WAYLAND_DISPLAY", None)
    for mode in ("normal", *FONTS):
        game = root / mode
        command = [str(godot), "--headless", "--audio-driver", "Dummy", "--disable-render-loop",
                   "--single-threaded-scene", "--fixed-fps", "60", "--path", str(project),
                   "res://tests/DesktopBgmOpenCheck.tscn", "--", "-nosound", "-nojoy",
                   str(game), str(game / "paths.txt"), str(root / f"after-{mode}.json")]
        with (root / f"after-{mode}.log").open("xb") as log:
            subprocess.run(command, stdout=log, stderr=subprocess.STDOUT, env=env, check=True, timeout=90)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for option in ("--output", "--godot", "--font", "--plugin"):
        parser.add_argument(option, required=True, type=Path)
    args = parser.parse_args()
    run(args.output.resolve(), args.godot.resolve(), args.font.resolve(), args.plugin.resolve())
