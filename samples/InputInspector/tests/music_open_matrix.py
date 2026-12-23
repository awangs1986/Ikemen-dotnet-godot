"""Prepare the same small, local decoder inputs for both engines, without a device.

Use the pinned beep/v2 source ZIP supplied by the offline Go module store. The two
tiny decoder fixtures and the public domain sample bank stay in the test directory.
"""
from hashlib import sha256
from io import BytesIO
from zipfile import ZipFile, ZipInfo
import json
import wave

from check_midi_music import midi
from check_tracker_music import FORMATS
from flac_open_cases import samples, pcm_bytes, flac, without_total
from prepare_duel import prepare

MODULE = "github.com/gopxl/beep/v2@v2.1.1-0.20240921133731-defe79638e99/"
ARCHIVE = "28c6a6f7438040a61cb15618e0e8f6a6e4834cfc4a136c8911b3693f1c7d0e41"
SOURCES = {
    "ogg": ("internal/testdata/valid_44100hz_22050_samples.ogg",
            "3ca57608442f421fed1f5d9a27f06594aba25efae1d0b7e52d597cdfc5c45636"),
    "mp3": ("internal/testdata/valid_44100hz_x_padded_samples.mp3",
            "9bda5091c0afd433cbbcc7e9c0597a82c93b15eb7a87c1a71256960e707f088d"),
    "sf2": ("examples/midi/Florestan-Basic-GM-GS-by-Nando-Florestan(Public-Domain).sf2",
            "6cc153f925bc3c0136d431802bd0039587dd3b3ef4a05b2e9d316c48f41a0363"),
}
MODES = {"normal": 48000, "low": 22050, "cd": 44100, "missing": 48000, "damaged": 48000, "empty": 48000}
SUFFIXES = ("wav", "flac", "ogg", "mp3", "mid", "midi", "mod", "xm", "it", "s3m")


def sources(module):
    if sha256(module.read_bytes()).hexdigest() != ARCHIVE:
        raise ValueError("Unexpected audio reference source")
    with ZipFile(module) as packed:
        assets = {}
        for key, (member, expected) in SOURCES.items():
            data = packed.read(MODULE + member)
            if sha256(data).hexdigest() != expected:
                raise ValueError("Changed " + member)
            assets[key] = data
    font = assets.pop("sf2")
    values = samples(24000, 1)
    sink = BytesIO()
    with wave.open(sink, "wb") as writer:
        writer.setparams((1, 2, 48000, 0, "NONE", ""))
        writer.writeframes(pcm_bytes(values))
    assets.update(wav=sink.getvalue(), mid=midi(), midi=midi(), flac=flac(values))
    assets.update({ext: make() for ext, make in FORMATS.items()})
    if set(assets) != set(SUFFIXES):
        raise ValueError("Unexpected test suffix")
    return font, assets


def files(assets):
    yield "valid.zzz", assets["wav"]
    yield "live.flac", without_total(assets["flac"])
    for ext in SUFFIXES:
        raw = assets[ext]
        yield "tone." + ext, raw
        yield "wrong." + ext, assets["ogg"] if ext == "wav" else assets["wav"]
        yield "cut." + ext, raw[:8]
        yield "bad." + ext, b"no media here" * 8
        yield "empty." + ext, b""


def paths(mode):
    if mode == "normal":
        keys = ["valid.zzz", "live.flac", "absent.zzz"]
        keys += [arm + "." + ext for arm in ("tone", "bad", "cut", "empty", "wrong", "absent") for ext in SUFFIXES]
    else:
        keys = ["tone.mid", "tone.midi", "cut.mid", "wrong.midi", "tone.wav"]
    return [prefix + name for prefix in ("", "pack.zip/") for name in keys] + (["unresolved.wav"] if mode == "normal" else [])


def stage(target, module):
    font, assets = sources(module)
    for mode, rate in MODES.items():
        folder = target / mode
        prepare(folder, sample_keys=False)
        valid = mode not in ("missing", "damaged", "empty")
        if valid or mode == "damaged":
            with (folder / "probe.sf2").open("xb") as f:
                f.write(font if valid else b"malformed sound font")
        with (folder / "save/config.ini").open("a", encoding="utf8", newline="\n") as config:
            config.write("\n[Sound]\nSoundFont = " + ("" if mode == "empty" else "probe.sf2"))
            config.write(f"\nSampleRate = {rate}\nBGMRAMBuffer = 0\n")
        chosen = paths(mode)
        with ZipFile(folder / "pack.zip", "x") as archive:
            for key, data in files(assets):
                if key not in chosen:
                    continue
                with (folder / key).open("xb") as f:
                    f.write(data)
                archive.writestr(ZipInfo(key), data)
        with (folder / "paths.txt").open("x", encoding="utf8", newline="\n") as f:
            f.write("\n".join(chosen) + "\n")
    manifest = {p.relative_to(target).as_posix(): sha256(p.read_bytes()).hexdigest()
                for p in sorted(target.rglob("*")) if p.is_file()}
    with (target.parent / "music-files.json").open("x", encoding="utf8", newline="\n") as f:
        json.dump(manifest, f, indent=2)
    return manifest
