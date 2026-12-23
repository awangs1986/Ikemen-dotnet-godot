"""Small, deterministic FLAC inputs. No encoder, device or recorded media required."""
from hashlib import md5, sha256
from io import BytesIO
import struct
import wave
from zipfile import ZipFile, ZipInfo


def crc(data, width, polynomial):
    value = 0
    for byte in data:
        value ^= byte << (width - 8)
        for _ in range(8):
            value = (value << 1) ^ (polynomial if value & (1 << (width - 1)) else 0)
            value &= (1 << width) - 1
    return value.to_bytes(width // 8, "big")


def samples(length, channels):
    return [tuple(((i * 89 + c * 311) % 24577) - 12288 for c in range(channels))
            for i in range(length)]


def pcm_bytes(pcm):
    return b"".join(struct.pack("<" + "h" * len(frame), *frame) for frame in pcm)


def flac(pcm):
    """48 kHz fixed-block verbatim subframes with CRC-8, CRC-16 and interleaved MD5."""
    size = 4096
    channels = len(pcm[0])
    if channels not in (1, 2) or not 16 <= len(pcm) <= size * 127:
        raise ValueError("Use mono or stereo, with a one-byte frame number")
    fields = (48000 << 44) | ((channels - 1) << 41) | (15 << 36) | len(pcm)
    info = struct.pack(">HH6xQ", size, size, fields) + md5(pcm_bytes(pcm), usedforsecurity=False).digest()
    output = bytearray(b"fLaC\x80\x00\x00\x22" + info)
    for number, start in enumerate(range(0, len(pcm), size)):
        block = pcm[start:start + size]
        header = struct.pack(">HBBBH", 0xfff8, 0x7a, (channels - 1) << 4 | 8, number, len(block) - 1)
        frame = bytearray(header + crc(header, 8, 0x07))
        for column in zip(*block, strict=True):
            frame.extend(b"\x02")
            frame.extend(struct.pack(f">{len(column)}h", *column))
        output.extend(frame)
        output.extend(crc(frame, 16, 0x8005))
    return bytes(output)


def without_total(data):
    # STREAMINFO packs 20-bit rate, channels, precision and 36-bit sample count
    # into one word. Never zero the top nibble containing the precision.
    return data[:21] + bytes([data[21] & 0xf0]) + bytes(4) + data[26:]


def write_cases(root):
    mono = samples(24000, 1)
    stereo = samples(9601, 2)
    sink = BytesIO()
    with wave.open(sink, "wb") as wav:
        wav.setparams((1, 2, 48000, 0, "NONE", ""))
        wav.writeframes(pcm_bytes(mono))
    known, two = flac(mono), flac(stereo)
    cases = {
        "tone.wav": sink.getvalue(),
        "tone.flac": known,
        "unknown.flac": without_total(known),
        "stereo.flac": two,
        "stereo-unknown.flac": without_total(two),
        "empty.flac": b"",
        "header.flac": known[:8],
        "wrong.flac": sink.getvalue(),
        "tail.flac": known[:-13],
        "bad-magic.flac": b"xLaC" + known[4:],
    }
    with ZipFile(root / "pack.zip", "x") as archive:
        for name, raw in cases.items():
            with (root / name).open("xb") as out:
                out.write(raw)
            archive.writestr(ZipInfo(name), raw)
    names = sorted(cases) + ["absent.flac"]
    with (root / "paths.txt").open("x", encoding="utf8", newline="\n") as out:
        for prefix in ("", "pack.zip/"):
            for name in names:
                out.write(prefix + name + "\n")
    return {name: sha256(data).hexdigest() for name, data in cases.items()}
