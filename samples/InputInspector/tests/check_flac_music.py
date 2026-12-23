"""Play an authored 24-bit FLAC through the desktop storyboard entry."""
import argparse
from array import array
import ctypes as c
from ctypes.util import find_library
import math
import os
from pathlib import Path
import subprocess
import sys
import tempfile
from zipfile import ZipFile

from check_storyboard_sound import SAMPLE, capture, tone_windows


RATE = 48000
PART = RATE // 5
FREQUENCIES = (440, 660, 880, 1100)


class SoundInfo(c.Structure):
    _fields_ = [("frames", c.c_int64), ("samplerate", c.c_int), ("channels", c.c_int),
                ("format", c.c_int), ("sections", c.c_int), ("seekable", c.c_int)]


def flac_module(path):
    snd = c.CDLL(find_library("sndfile"))
    snd.sf_open.argtypes = (c.c_char_p, c.c_int, c.POINTER(SoundInfo))
    snd.sf_open.restype = c.c_void_p
    snd.sf_writef_int.argtypes = (c.c_void_p, c.POINTER(c.c_int), c.c_int64)
    snd.sf_writef_int.restype = c.c_int64
    snd.sf_close.argtypes = (c.c_void_p,)
    total = PART * len(FREQUENCIES)
    data = (c.c_int * (2 * total))()
    for part, hertz in enumerate(FREQUENCIES):
        for i, amplitude in enumerate(tone_source(hertz)):
            frame = part * PART + i
            data[2 * frame] = amplitude << 8
            data[2 * frame + 1] = -amplitude << 7
    info = SoundInfo(total, RATE, 2, 0x170000 | 0x0003, 0, 0)  # SF_FORMAT_FLAC | SF_FORMAT_PCM_24
    handle = snd.sf_open(os.fsencode(path), 0x20, c.byref(info))  # SFM_WRITE
    assert handle, "libsndfile could not encode FLAC"
    try:
        assert snd.sf_writef_int(handle, data, total) == total
    finally:
        assert snd.sf_close(handle) == 0


def tone_source(hertz):
    return (round(2**20 * math.sin(math.tau * hertz * i / RATE)) for i in range(PART))


def verify(pcm, rate, infinite):
    levels = {tone: tone_windows(pcm[::2], tone, rate) for tone in FREQUENCIES}
    start_levels = levels[660]
    peak = max(start_levels)
    assert peak > 500, f"FLAC BGM was silent or too weak: {peak}"
    first = next(i for i, amplitude in enumerate(start_levels) if amplitude > peak * .6)
    assert max(levels[440]) < peak * .2, "initial seek played the skipped sound"
    sequence = (660, 880) * (5 if infinite else 3)
    if not infinite:
        sequence += (1100,)
    for index, tone in enumerate(sequence):
        begin = first + 20 * index
        body = levels[tone][begin + 4:begin + 16]
        assert len(body) == 12 and min(body) > peak * .7, (index, tone, begin, body)
    if infinite:
        assert max(levels[1100]) < peak * .2, "an infinite loop must not reach the tail"
    else:
        silence_start = (first + 145) * (rate // 100)
        assert len(pcm) // 2 >= silence_start + rate // 4
        assert max(abs(sample) for sample in pcm[2 * silence_start:]) < 32, "finite loops and tail must end in silence"
    print(f"PASS 24-bit FLAC seek and {'unbounded repeats' if infinite else 'three passes then tail and silence'} at {rate} Hz")


def verify_precision(recording, rate):
    assert rate == RATE, f"Precision check requires a {RATE} Hz Godot output, observed {rate} Hz"
    captured = array("f", recording.read_bytes())
    if sys.byteorder != "little":
        captured.byteswap()
    expected = array("f")
    # The fixture writes the known 24-bit samples, with a half-level inverted right channel.
    # The public BGM gain for authored volume=100, BGM=100 and Master=100 is 2.
    for tone in (660, 880, 660, 880, 660, 880, 1100):
        for sample in tone_source(tone):
            expected.extend((sample / 2**22, (-sample // 2) / 2**22))
    first = next(i for i, sample in enumerate(captured[::2]) if abs(sample) > 1e-6)
    # At the natural end Godot 4.7.2 tapers its 64-frame audio lookahead.
    # The cubic resampler's two-frame history makes the affected span 66 at 1x.
    taper_samples = 2 * 66
    taper_start = len(expected) - taper_samples
    compare_indices = range(4096, taper_start, 197)
    offset = min(range(2 * max(0, first - 64), 2 * (first + 65), 2), key=lambda shift: sum(
        abs(captured[i + shift] - expected[i]) for i in compare_indices
    ))
    # Skip the initial Godot gain transition. Both channels and loop boundaries retain
    # sub-16-bit steps until the final taper.
    max_difference = max(abs(captured[i + offset] - expected[i]) for i in range(4096, taper_start))
    assert max_difference <= 2 ** -23, f"24-bit steps changed in the mix: maximum difference {max_difference}"
    taper_difference = max(abs(captured[i + offset] - expected[i] * .94 ** (1 + (i - taper_start) // 2))
                           for i in range(taper_start, len(expected)))
    assert taper_difference <= 2 ** -23, f"The final Godot taper differs by {taper_difference}"
    assert max(abs(sample) for sample in captured[len(expected) + offset:]) == 0
    print(f"PASS {taper_start - 4096} sample values preserve 24-bit precision, max delta {max_difference}, then 66-frame taper")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--infinite", action="store_true")
    parser.add_argument("--archive", action="store_true")
    parser.add_argument("--precision", action="store_true", help="Check float PCM at the fixture's native 48000 Hz.")
    args = parser.parse_args()
    if args.precision and args.infinite:
        parser.error("The 24-bit precision trace uses the finite loop fixture.")
    with tempfile.TemporaryDirectory(prefix="ikemen-flac-music-") as folder:
        work = Path(folder)
        game = work / "game"
        subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
        fixture = game / "reference"
        module = fixture / "probe.flac"
        flac_module(module)
        music = module.name
        if args.archive:
            archive = fixture / "probe.zip"
            with ZipFile(archive, "w") as bundle:
                bundle.write(module, module.name)
            music = f"reference/{archive.name}/{module.name}"
        story = fixture / "flac-story.def"
        story.write_text(
            "[SceneDef]\nstopmusic = 1\n[Scene 0]\nend.time = 156\nclearcolor = 40,60,80\n"
            f"bgmusic = {music}\nbgmvolume = 100\nbgmloop = 1\nbgmloopstart = 9600\n"
            f"bgmloopend = 28800\nbgmloopcount = {-1 if args.infinite else 3}\nbgmstartposition = 9600\n",
            encoding="utf-8",
        )
        config = work / "flac.ini"
        config.write_text(
            "[Config]\nSystem = external/script/main.lua\nFirstRun = 0\nBootLoadingMode = 0\n"
            "[Video]\nGameWidth = 320\nGameHeight = 240\n"
            "[Sound]\nSampleRate = 48000\nMasterVolume = 100\nBGMVolume = 100\n",
            encoding="utf-8",
        )
        command = [args.godot, "--path", str(SAMPLE), "--audio-driver", "Dummy",
                   "res://tests/StoryboardSoundCapture.tscn", "--", "--ikemen-root", str(game),
                   "-config", str(config), "-width", "320", "-height", "240", "-windowed", "-nojoy",
                   "-storyboard", str(story.relative_to(game)), "-r", "reference/system.def"]
        if args.precision:
            command += ["--capture-storyboard-float", str(work / "audible.f32")]
        try:
            pcm, rate = capture(work, game, command, "audible", original=False, timeout=60)
            assert "STORYBOARD_PCM_DISCARDED 0" in (work / "audible.log").read_text(), "Master capture dropped frames"
            verify(pcm, rate, args.infinite)
            if args.precision:
                verify_precision(work / "audible.f32", rate)
        finally:
            if args.evidence:
                args.evidence.mkdir(parents=True)
                fixture_files = [module, story, config, *work.glob("audible.*")]
                if args.archive:
                    fixture_files.append(archive)
                for file in fixture_files:
                    (args.evidence / file.name).write_bytes(file.read_bytes())


if __name__ == "__main__":
    main()
