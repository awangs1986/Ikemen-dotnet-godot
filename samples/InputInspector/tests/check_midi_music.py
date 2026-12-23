"""Check desktop MIDI playback, sample loop points, and a missing SoundFont."""
import argparse
import math
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile

from check_storyboard_sound import SAMPLE, capture


NOTES = (69, 76, 81, 72)
CASES = {
    "configured-mid": ("mid", "probe.sf2", False, 0, 0),
    "configured-midi": ("midi", "probe.sf2", False, 24000, 2),
    "missing-soundfont": ("mid", "absent.sf2", False, 0, 0),
    "damaged-soundfont": ("mid", "damaged.sf2", False, 24000, 4),
    "full-drone": ("mid", "probe.sf2", True, 0, 0),
    "seek-over-two-seconds": ("mid", "probe.sf2", True, 108000, 0),
    "four-loops": ("mid", "probe.sf2", False, 24000, 4),
    "four-loops-streamed": ("mid", "probe.sf2", False, 24000, 4),
}

# Relative to the first pass in the frozen Windows recording at 48 kHz.
LOOP_STARTS = {
    "four-loops": (0, 23937, 47937, 71937),
    "four-loops-streamed": (0, 24001, 48002, 72003),
}


def midi(drone=False):
    messages = bytearray(bytes.fromhex("00 ff 51 03 07 a1 20 00 c0 50"))
    notes = NOTES
    if drone:
        messages.extend(bytes.fromhex("00 c1 50 00 91 2d 64"))  # Hold A2 on the second MIDI channel.
        notes *= 2
    for index, key in enumerate(notes):
        messages.extend([120 if index else 0, 0x90, key, 100])
        messages.extend([0x82, 0x68, 0x80, key, 0])  # 360 ticks, then 120 ticks of release.
    if drone:
        messages.extend(bytes.fromhex("78 81 2d 00 83 60 ff 2f 00"))
    else:
        messages.extend(bytes.fromhex("84 58 ff 2f 00"))  # Pad the track to 2.5 s.
    return (struct.pack(">4sIHHH", b"MThd", 6, 0, 1, 480)
            + struct.pack(">4sI", b"MTrk", len(messages)) + messages)


def make_case(root, case):
    suffix, font, drone, start, loops = CASES[case]
    media = root / "midi-probe"
    media.mkdir(exist_ok=True)
    track = media / f"{case}.{suffix}"
    track.write_bytes(midi(drone))
    story = media / f"{case}.def"
    duration = 330 if drone or loops > 2 else 210
    body = (f"[SceneDef]\nstopmusic = 1\n[Scene 0]\nend.time = {duration}\nclearcolor = 40,60,80\n"
            f"bgmusic = {track.name}\nbgmvolume = 100\nbgmstartposition = {start}\n")
    if loops:
        body += f"bgmloop = 1\nbgmloopcount = {loops}\nbgmloopstart = 24000\nbgmloopend = 48000\n"
    else:
        body += "bgmloop = 0\n"
    story.write_text(body, encoding="utf-8")
    config = media / f"{case}.ini"
    ram_buffer = int(case != "four-loops-streamed")
    config.write_text("[Config]\nFirstRun = 0\nBootLoadingMode = 0\n[Video]\nGameWidth = 320\nGameHeight = 240\n"
                      f"[Sound]\nSampleRate = 48000\nMasterVolume = 100\nBGMVolume = 100\n"
                      f"SoundFont = midi-probe/{font}\nBGMRAMBuffer = {ram_buffer}\n", encoding="utf-8")
    return story, config


def energy(channel, key, rate):
    hertz = 440 * 2 ** ((key - 69) / 12)
    omega = math.tau * hertz / rate
    cosine = sum(sample * math.cos(omega * i) for i, sample in enumerate(channel))
    sine = sum(sample * math.sin(omega * i) for i, sample in enumerate(channel))
    return math.hypot(cosine, sine) / len(channel)


def verify_loop_starts(left, first, expected):
    # Compare a stable part of the repeated note, away from the attack and release.
    fragment_start = first + 4500
    fragment_size = 1024
    fragment = left[fragment_start:fragment_start + fragment_size]

    def error_at(offset):
        start = fragment_start + offset
        sample = left[start:start + fragment_size]
        assert len(sample) == fragment_size
        return sum((a - b) ** 2 for a, b in zip(fragment, sample))

    actual = tuple(min(range(max(0, start - 128), start + 129), key=error_at) for start in expected)
    assert actual == expected, ("MIDI loop sample boundaries", actual, expected)


def verify(pcm, rate, case, log):
    if case == "missing-soundfont":
        assert not any(pcm), "MIDI without its SoundFont must be silent"
        assert "absent.sf2" in log, "Expected the missing SoundFont in the diagnostics"
        return
    if case == "damaged-soundfont":
        assert not any(pcm), "MIDI with a damaged SoundFont must be silent"
        assert "cannot load background music" in log, "Expected a diagnostic for the damaged SoundFont"
        return
    first = next((index // 2 for index, sample in enumerate(pcm) if abs(sample) > 12), None)
    assert first is not None, f"{case} produced no audible MIDI"
    left = pcm[::2]
    _, _, drone, source_start, loops = CASES[case]
    if drone:
        # The original's long seek drops the held note that started before the seek look-behind.
        start = first + int(rate * (.03 if source_start else 2.28))
        window = left[start:start + int(rate * .08)]
        held = energy(window, 45, rate)
        melody = energy(window, 69, rate)
        assert melody > 100, (case, held, melody)
        if source_start:
            assert held < melody * .1, (case, held, melody)
        else:
            assert held > melody * .5, (case, held, melody)
        print(f"PASS {case}: expected held-note behavior at {rate} Hz")
        return
    expected = (NOTES[1],) * loops + NOTES[2:] if loops else NOTES
    for index, note in enumerate(expected):
        middle = first + int(rate * (index * .5 + .18))
        window = left[middle - rate // 20:middle + rate // 20]
        assert len(window) == 2 * (rate // 20), ("Early end", index, note)
        tones = {key: energy(window, key, rate) for key in NOTES}
        assert max(tones, key=tones.get) == note and tones[note] > 100, (index, note, tones)
    tail = left[first + int((len(expected) * .5 + .6) * rate):]
    assert len(tail) > rate // 10 and max(map(abs, tail)) <= 12, "Music continued past the finite sequence"
    if rate == 48000 and case in LOOP_STARTS:
        verify_loop_starts(left, first, LOOP_STARTS[case])
    print(f"PASS {case}: expected note order {expected} and silent tail at {rate} Hz")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--godot", default=os.getenv("GODOT_MONO", "godot"))
    parser.add_argument("--soundfont", type=Path, required=True, help="Path to TimGM6mb.sf2")
    parser.add_argument("--evidence", type=Path)
    args = parser.parse_args()

    with tempfile.TemporaryDirectory(prefix="ikemen-midi-music-") as folder:
        work = Path(folder)
        game = work / "game"
        subprocess.run([sys.executable, str(SAMPLE / "prepare_duel.py"), str(game)], check=True, timeout=30)
        media = game / "midi-probe"
        media.mkdir()
        shutil.copyfile(args.soundfont, media / "probe.sf2")
        (media / "damaged.sf2").write_bytes(b"This is not a SoundFont.\r\n")
        try:
            for case in CASES:
                story, config = make_case(game, case)
                command = [args.godot, "--path", str(SAMPLE), "--audio-driver", "Dummy",
                           "res://tests/StoryboardSoundCapture.tscn", "--", "--ikemen-root", str(game),
                           "-r", "reference/system.def", "-config", str(config), "-width", "320",
                           "-height", "240", "-windowed", "-nojoy", "-storyboard", str(story.relative_to(game))]
                pcm, rate = capture(work, game, command, case, original=False)
                verify(pcm, rate, case, (work / f"{case}.log").read_text())
        finally:
            if args.evidence:
                args.evidence.mkdir(parents=True, exist_ok=True)
                for file in [*work.glob("*.pcm"), *work.glob("*.log"), *media.glob("*.mid*"),
                             *media.glob("*.def"), *media.glob("*.ini")]:
                    shutil.copyfile(file, args.evidence / file.name)


if __name__ == "__main__":
    main()
