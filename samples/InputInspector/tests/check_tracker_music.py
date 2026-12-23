"""Exercise tracker music through the desktop storyboard and its observed Master PCM."""
import argparse
import math
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile

from check_storyboard_sound import SAMPLE, capture, tone_windows


def sine_sample():
    return bytes(round(100 * math.sin(math.tau * i / 32)) & 255 for i in range(32))


def protracker_module():
    """An original four-channel module with two sustained notes per 0.8 s pattern."""
    sample = sine_sample()
    instrument = b"Probe sine".ljust(22, b"\0") + struct.pack(">HBBHH", 16, 0, 56, 0, 16)
    header = b"Ikemen tracker probe".ljust(20, b"\0") + instrument + bytes(30 * 30)
    header += b"\x01\x00" + bytes(128) + b"M.K."
    pattern = bytearray(64 * 4 * 4)

    def event(row, channel, period=0, instrument=0, effect=0, parameter=0):
        offset = (row * 4 + channel) * 4
        pattern[offset:offset + 4] = bytes((period >> 8, period & 255, instrument << 4 | effect, parameter))

    event(0, 0, period=428, instrument=1)
    # One 50 Hz tracker tick per row. Jump to order zero at row 39.
    event(0, 3, effect=0xF, parameter=1)
    event(20, 0, period=285, instrument=1)
    event(39, 3, effect=0xB)
    return header + pattern + sample


def fasttracker_module():
    header = b"Extended Module: " + b"Ikemen tracker probe" + b"\x1a" + b"FastTracker v2.00".ljust(20)
    header += struct.pack("<HI8H", 0x0104, 276, 1, 0, 4, 1, 1, 1, 1, 125) + bytes(256)
    data = bytearray(40 * 4 * 5)
    for row, note in ((0, 49), (20, 56)):
        start = row * 4 * 5
        data[start:start + 2] = bytes((note, 1))
    pattern = struct.pack("<IBHH", 9, 0, 40, len(data)) + data
    instrument = struct.pack("<I22sBHI", 263, b"Probe sine", 0, 1, 40).ljust(263, b"\0")
    sample_header = struct.pack("<IIIBbBBbB22s", 32, 0, 32, 56, 0, 1, 128, 0, 0, b"Probe sine")
    sample = sine_sample()
    deltas = bytes((value - previous) & 255 for value, previous in zip(sample, b"\0" + sample))
    return header + pattern + instrument + sample_header + deltas


def screamtracker_module():
    header = struct.pack("<28sBBH6H4s6B10x", b"Ikemen tracker probe", 0x1A, 16, 0,
                         2, 1, 1, 0, 0x1320, 1, b"SCRM", 64, 1, 125, 0xB0, 0, 0)
    header += b"\x00" + b"\xff" * 31 + b"\x00\xff"
    instrument_offset, pattern_offset, sample_offset = 112, 192, 288
    header += struct.pack("<HH", instrument_offset // 16, pattern_offset // 16)
    instrument = struct.pack("<B12sBH3IBBBB I12x28s4s", 1, b"PROBE.RAW", 0, sample_offset // 16,
                             32, 0, 32, 56, 0, 0, 1, 8363, b"Probe sine", b"SCRS")
    rows = [b""] * 64
    rows[0], rows[20], rows[39] = b"\x20\x40\x01", b"\x20\x47\x01", b"\x80\x02\x00"
    pattern = b"".join(row + b"\x00" for row in rows)
    module = header.ljust(instrument_offset, b"\0") + instrument + struct.pack("<H", len(pattern)) + pattern
    return module.ljust(sample_offset, b"\0") + sine_sample()


def impulsetracker_module():
    header = struct.pack("<4s26sH8H6BHII", b"IMPM", b"Ikemen tracker probe", 0,
                         2, 0, 1, 1, 0x0214, 0x0214, 1, 0, 128, 64, 1, 125, 128, 0, 0, 0, 0)
    header += bytes([32] + [255] * 63) + bytes([64] * 64) + b"\x00\xff"
    sample_offset, pattern_offset = 202, 282
    rows = [b""] * 40
    rows[0], rows[20] = b"\x81\x03\x30\x01", b"\x81\x03\x37\x01"
    rows[19] = rows[39] = b"\x81\x01\xfe"
    pattern = b"".join(row + b"\x00" for row in rows)
    sample_data = pattern_offset + 8 + len(pattern)
    sample_header = struct.pack("<4s12sBBBB26sBB7I4B", b"IMPS", b"PROBE.RAW", 0, 64, 0x11, 56,
                                b"Probe sine", 1, 32, 32, 0, 32, 8363, 0, 0, sample_data, 0, 0, 0, 0)
    return (header + struct.pack("<II", sample_offset, pattern_offset) + sample_header
            + struct.pack("<HHI", len(pattern), 40, 0) + pattern + sine_sample())


FORMATS = {"mod": protracker_module, "xm": fasttracker_module, "s3m": screamtracker_module, "it": impulsetracker_module}


def verify(pcm, rate, module="mod"):
    # The four formats tune the same original sample through their own period tables.
    left = pcm[::2]
    low = tone_windows(left, 259 if module == "mod" else 261, rate)
    high = tone_windows(left, 389 if module == "mod" else 392, rate)
    assert max(low) > 100 and max(high) > 100, (f"No audible tracker pattern at {rate} Hz", max(low), max(high))
    first = next(i for i, value in enumerate(low) if value > max(low) * .5)
    assert len(low) >= first + 220, ("Tracker capture ended before the third pattern", first, len(low))
    # The source continues looping even with bgmloop disabled, and ignores a sample seek.
    for lap in range(3):
        start = first + 80 * lap
        assert min(low[start + 8:start + 24]) > max(low) * .45, (lap, first, "low note")
        assert min(high[start + 47:start + 60]) > max(high) * .45, (lap, first, "high note")
    print(f"PASS {module.upper()} BGM mixed three two-tone patterns at {rate} Hz despite loop=0 and a nonzero starting sample")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--original", type=Path, help="Original Linux executable")
    parser.add_argument("--original-root", type=Path, help="Isolated original content directory")
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--format", choices=FORMATS, default="mod")
    args = parser.parse_args()
    if bool(args.original_root) != bool(args.original):
        parser.error("--original and --original-root are paired")

    with tempfile.TemporaryDirectory(prefix="ikemen-tracker-music-") as folder:
        work = Path(folder)
        game = args.original_root.resolve() if args.original_root else work / "game"
        if not args.original:
            subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
        reference = Path(tempfile.mkdtemp(prefix=f"tracker-probe-{args.format}-", dir=game))
        module = reference / f"probe.{args.format}"
        module.write_bytes(FORMATS[args.format]())
        story = reference / "probe.def"
        story.write_text(
            "[SceneDef]\nstopmusic = 1\n"
            "[Scene 0]\nend.time = 180\nclearcolor = 40,60,80\n"
            f"bgmusic = {module.name}\nbgmvolume = 100\nbgmloop = 0\nbgmstartposition = 22050\n",
            encoding="utf-8",
        )
        config = work / "tracker.ini"
        config.write_text(
            "[Config]\nSystem = external/script/main.lua\nFirstRun = 0\nBootLoadingMode = 0\n"
            "[Video]\nGameWidth = 320\nGameHeight = 240\n"
            "[Sound]\nSampleRate = 48000\nMasterVolume = 100\nBGMVolume = 100\n",
            encoding="utf-8",
        )
        flags = ["-config", str(config), "-width", "320", "-height", "240", "-windowed", "-nojoy",
                 "-storyboard", str(story.relative_to(game))]
        command = [str(args.original.resolve())] if args.original else [
            args.godot, "--path", str(SAMPLE), "--audio-driver", "Dummy",
            "res://tests/StoryboardSoundCapture.tscn", "--", "--ikemen-root", str(game),
        ]
        if not args.original:
            flags += ["-r", "reference/system.def"]
        try:
            pcm, rate = capture(work, game, command + flags, "audible", original=bool(args.original))
            verify(pcm, rate, args.format)
        finally:
            if args.evidence:
                args.evidence.mkdir(parents=True)
                for file in [module, story, config, *work.glob("audible.*")]:
                    (args.evidence / file.name).write_bytes(file.read_bytes())


if __name__ == "__main__":
    main()
