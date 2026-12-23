"""Check PCM from the desktop -storyboard entry using an isolated audio capture."""
import argparse
from array import array
from bisect import bisect_right
import csv
import io
from itertools import groupby
import json
import math
import os
from pathlib import Path
import re
import struct
import subprocess
import sys
import tempfile
import wave

SAMPLE = Path(__file__).resolve().parents[1]
RATE = 48000
STORYBOARD = """[SceneDef]
snd = cues.snd
[Scene 0]
clearcolor = 40,60,80
end.time = 41
sound0.value = 1,0
sound0.starttime = 0
sound2.value = 1,1
sound2.starttime = 23
sound2.volumescale = 50
sound2.startposition = 5760
sound2.pan = 160
sound2.loopstart = 100
sound2.loopend = 200
sound3.value = 99,99
sound3.starttime = 28
sound4.value = 1,3
sound4.starttime = 46
[Scene 1]
clearcolor = 80,60,40
end.time = 50
sound_2.value = 1,2
sound_2.starttime = 20
"""


def prepare_storyboard(game):
    reference = game / "reference"
    reference.mkdir(exist_ok=True)
    path = reference / "sound-story.def"
    path.write_text(STORYBOARD, encoding="utf-8")
    waves = [
        [(400, 5760)],
        [(300, 5760), (700, 25440)],
        [(900, 7680)],
        [(1200, 5760)],
    ]
    write_sound_bank(reference / "cues.snd", waves)
    return path


def prepare_voice_priority_storyboard(game):
    reference = game / "reference"
    reference.mkdir(exist_ok=True)
    path = reference / "cue-clock.def"
    path.write_text("""[Info]
localcoord = 320,240
[SceneDef]
snd = tones.snd
[Scene 0]
end.time = 40
clearcolor = 32,50,66
sound0.value = 1,0
sound0.starttime = 12
sound1.value = 1,1
sound1.starttime = 12
sound2.value = 1,2
sound2.starttime = 12
sound3.value = 1,3
sound3.starttime = 12
[Scene 1]
end.time = 65
clearcolor = 79,109,139
sound0.value = 1,4
sound0.starttime = 0
sound1.value = 1,5
sound1.starttime = 0
""", encoding="utf-8")
    write_sound_bank(reference / "tones.snd",
                     [[(frequency, RATE * 4 // 5)] for frequency in (400, 600, 800, 1000, 1200, 1400)])
    return path


def write_sound_bank(path, waves):
    snd = bytearray(b"ElecbyteSnd\0" + struct.pack("<III", 0, len(waves), 24))
    for number, segments in enumerate(waves):
        samples = array("h", [
            int(6000 * math.sin(math.tau * hz * frame / RATE))
            for hz, frames in segments
            for frame in range(frames)
        ])
        if sys.byteorder != "little":
            samples.byteswap()
        output = io.BytesIO()
        with wave.open(output, "wb") as stream:
            stream.setparams((1, 2, RATE, 0, "NONE", "not compressed"))
            stream.writeframes(samples.tobytes())
        payload = output.getvalue()
        next_offset = len(snd) + 16 + len(payload) if number + 1 < len(waves) else 0
        snd.extend(struct.pack("<IIII", next_offset, len(payload), 1, number) + payload)
    path.write_bytes(snd)


def capture(work, game, command, label, *, original, timeout=30):
    recording = work / f"{label}.pcm"
    env = dict(os.environ, LIBGL_ALWAYS_SOFTWARE="1")
    if original:
        env.update(SDL_AUDIODRIVER="disk", SDL_DISKAUDIOFILE=str(recording))
    else:
        command += ["--capture-storyboard-audio", str(recording)]
    with (work / f"{label}.log").open("wb") as log:
        run = subprocess.run(command, cwd=game, env=env, stdout=log, stderr=subprocess.STDOUT, timeout=timeout)
    if run.returncode != 0:
        raise RuntimeError(f"Storyboard exited {run.returncode}:\n{Path(log.name).read_text()}")
    rate = RATE
    if not original:
        match = re.search(r"^STORYBOARD_PCM_RATE (\d+)$", Path(log.name).read_text(), re.MULTILINE)
        assert match, "Godot did not report the Master bus sample rate"
        rate = int(match[1])
    return read_pcm(recording, rate), rate


def read_pcm(recording, rate):
    pcm = array("h")
    pcm.frombytes(recording.read_bytes())
    if sys.byteorder != "little":
        pcm.byteswap()
    assert len(pcm) >= rate, "Captured fewer than half a second of stereo PCM"
    return pcm


def tone_windows(channel, hertz, rate):
    window_size = rate // 100
    sin = [math.sin(math.tau * hertz * i / rate) for i in range(window_size)]
    cos = [math.cos(math.tau * hertz * i / rate) for i in range(window_size)]
    result = []
    for start in range(0, len(channel) - window_size + 1, window_size):
        window = channel[start:start + window_size]
        imag = sum(x * y for x, y in zip(window, sin))
        real = sum(x * y for x, y in zip(window, cos))
        result.append(math.hypot(real, imag) * 2 / window_size)
    return result


def verify(pcm, rate, jitter_ticks):
    tick = rate / 60
    window = rate // 100
    left, right = pcm[::2], pcm[1::2]
    assert max(abs(a - b) for a, b in zip(left, right)) <= 2, "Storyboard cues must have centered audio"
    spans = []
    for frequency in (400, 700, 900):
        levels = tone_windows(left, frequency, rate)
        peak = max(levels)
        assert peak > 500, f"Missing {frequency} Hz storyboard cue (peak {peak:.1f})"
        start, end = longest_interval(levels, peak * .45)
        spans.append((start * window, end * window, max(levels[start:end])))
    first, second, third = spans
    assert abs(second[0] - first[0] - 23 * tick) < jitter_ticks * tick, spans
    assert abs(third[0] - first[0] - (41 + 20) * tick) < jitter_ticks * tick, spans
    assert abs(second[1] - second[0] - rate * .53) < 4 * tick, spans
    assert .45 < second[2] / first[2] < .55, spans
    for frequency in (300, 1200):
        start, end = longest_interval(tone_windows(left, frequency, rate), 400)
        assert end - start < 3, f"Unexpected sustained {frequency} Hz audio"
    return spans


def longest_interval(levels, threshold):
    longest = (0, 0)
    start = 0
    for end, level in enumerate(levels, 1):
        if level <= threshold:
            start = end
        elif end - start > longest[1] - longest[0]:
            longest = (start, end)
    return longest


def verify_voice_priority(pcm, rate):
    """Check which cues survive on two channels, using the Windows reference mix."""
    frequencies = (400, 600, 800, 1000, 1200, 1400)
    left = pcm[::2]
    levels = [tone_windows(left, frequency, rate) for frequency in frequencies]
    active = [tuple(hz for hz, amplitude in zip(frequencies, row) if amplitude > 400) for row in zip(*levels)]
    stable = []
    start = 0
    for tones, windows in groupby(active):
        count = sum(1 for _ in windows)
        if tones and count >= 5:
            stable.append((tones, start, start + count))
        start += count
    observed = [tones for tones, _, _ in stable]
    assert observed == [(600, 1000), (1200, 1400)], f"Unexpected two-channel cue order: {stable}"
    return stable


def verify_device_capture(directory):
    """Check the process loopback PCM and map its known cue windows to QPC timestamps."""
    pcm = read_pcm(directory / "device.pcm", RATE)
    packets = []
    total = 0
    gap_error = 0
    packet_path = directory / "device-packets.csv"
    with packet_path.open(encoding="utf-8", newline="") as stream:
        for line, row in enumerate(csv.DictReader(stream), 2):
            try:
                first, count, time, flags = (int(row[key]) for key in ("first_frame", "frames", "qpc_100ns", "flags"))
            except (KeyError, ValueError, TypeError) as error:
                raise ValueError(f"{packet_path}:{line}: malformed audio packet") from error
            if first != total or count <= 0:
                raise ValueError(f"{packet_path}:{line}: expected a nonempty packet at PCM frame {total}")
            if flags & 0x5:
                raise ValueError(f"{packet_path}:{line}: WASAPI reported a discontinuity or timestamp error (flags {flags})")
            if time <= 0 or (packets and time <= packets[-1][2]):
                raise ValueError(f"{packet_path}:{line}: non-increasing QPC timestamp {time}")
            if packets:
                _, previous_count, previous_time = packets[-1]
                expected = previous_count * 10_000_000 / RATE
                gap_error = max(gap_error, abs(time - previous_time - expected))
            packets.append((first, count, time))
            total += count
    if not packets or total * 2 != len(pcm):
        raise ValueError(f"{packet_path}: packet lengths do not account for the stereo PCM file")

    starts = [packet[0] for packet in packets]
    cues = []
    for tones, first_window, _ in verify_voice_priority(pcm, RATE):
        audio_frame = first_window * (RATE // 100)
        frame_start, _, packet_time = packets[bisect_right(starts, audio_frame) - 1]
        cues.append({"tones_hz": tones, "first_window_pcm_frame": audio_frame,
                     "qpc_100ns": packet_time + round((audio_frame - frame_start) * 10_000_000 / RATE)})
    return {"sample_rate": RATE, "pcm_frames": total, "packets": len(packets),
            "max_qpc_step_error_ms": gap_error / 10_000, "cue_windows": cues}


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--original", type=Path, help="Run the reference Linux executable.")
    parser.add_argument("--original-root", type=Path, help="An isolated v1.0.0 content directory for the reference.")
    parser.add_argument("--evidence", type=Path)
    parser.add_argument("--voice-priority", action="store_true", help="Check simultaneous cues with two available channels.")
    parser.add_argument("--device-capture", type=Path, help="Verify an existing Windows process loopback capture of the two-channel fixture.")
    args = parser.parse_args()
    if args.device_capture is not None:
        try:
            print(json.dumps(verify_device_capture(args.device_capture), indent=2))
        except (OSError, ValueError, AssertionError) as error:
            parser.exit(1, f"{error}\n")
        return
    with tempfile.TemporaryDirectory(prefix="ikemen-storyboard-sound-") as temporary:
        work = Path(temporary)
        game = args.original_root.resolve() if args.original_root else work / "game"
        if not args.original:
            subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
        if not game.is_dir():
            parser.error("--original requires an existing --original-root")
        storyboard = prepare_voice_priority_storyboard(game) if args.voice_priority else prepare_storyboard(game)
        config = work / "test.ini"
        config.write_text(
            "[Config]\nSystem = external/script/main.lua\nFirstRun = 0\nBootLoadingMode = 0\n"
            "[Video]\nGameWidth = 320\nGameHeight = 240\n"
            "[Sound]\nSampleRate = 48000\nMasterVolume = 100\nWavVolume = 100\nAudioDucking = 0\n",
            encoding="utf-8",
        )
        if args.voice_priority:
            with config.open("a", encoding="utf-8") as output:
                output.write("WavChannels = 2\n")
        flags = ["-config", str(config), "-width", "320", "-height", "240", "-windowed", "-nojoy",
                 "-storyboard", str(storyboard.relative_to(game))]
        if not args.original:
            flags += ["-r", "reference/system.def"]
        command = [str(args.original.resolve())] if args.original else [
            args.godot, "--path", str(SAMPLE), "--audio-driver", "Dummy",
            "res://tests/StoryboardSoundCapture.tscn", "--", "--ikemen-root", str(game),
        ]
        try:
            original = bool(args.original)
            # Capture devices handle buffered PCM on a separate clock. Frame-accurate
            # cue starts are checked independently through StoryboardPlayback.
            pcm, rate = capture(work, game, command + flags + ["-nomusic"], "audible", original=original)
            spans = verify_voice_priority(pcm, rate) if args.voice_priority else verify(pcm, rate, jitter_ticks=12)
            silent, _ = capture(work, game, command + flags + ["-nosound"], "muted", original=original)
            assert max(map(abs, silent)) <= 3, "The -nosound launch mixed audible PCM"
            checks = "two-channel cue priority and mute" if args.voice_priority else "cue offsets, one-shot tail, volume and mute"
            print(f"PASS storyboard {checks} at {rate} Hz: {spans}")
        finally:
            if args.evidence:
                args.evidence.mkdir(parents=True, exist_ok=True)
                for name in ("audible.pcm", "muted.pcm", "audible.log", "muted.log"):
                    if (work / name).is_file():
                        (args.evidence / name).write_bytes((work / name).read_bytes())


if __name__ == "__main__":
    main()
