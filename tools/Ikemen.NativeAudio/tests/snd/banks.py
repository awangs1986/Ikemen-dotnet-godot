"""Bounded SND fixtures. Every library is queried from disk and from its ZIP member."""
from hashlib import sha256
from pathlib import Path
from struct import pack
from zipfile import ZipFile, ZIP_DEFLATED, ZipInfo
import json
import uuid


def wave(channels=2, bits=16, *, frames=1537, rate=44100, extensible=False, flip=False,
         align=None, subformat=1, missing=0):
    width = bits // 8
    stride = channels * width
    pcm = bytes(((i * i * 13 + i * 19 + 31) & 255) ^ (255 if flip and i % stride >= 2*width else 0)
                for i in range(frames * stride))
    fmt = pack("<HHIIHH", 65534 if extensible else 1, channels, rate, rate*stride,
               stride if align is None else align, bits)
    if extensible:
        guid = uuid.UUID(f"{subformat:08x}-0000-0010-8000-00aa00389b71")
        fmt += pack("<HHI", 22, bits, 0) + guid.bytes_le
    payload = b"WAVEfmt " + pack("<I", len(fmt)) + fmt + b"data" + pack("<I", len(pcm)-missing) + pcm
    return b"RIFF" + pack("<I", len(payload)) + payload


def bank(items):
    parts = [b"ElecbyteSnd\x00" + pack("<HHII", 1, 0, len(items), 24)]
    offset = 24
    for i, (gn, body) in enumerate(items, 1):
        offset += 16 + len(body)
        parts.extend([pack("<IIii", offset if i < len(items) else 0, len(body), *gn), body])
    return b"".join(parts)


def fixtures():
    chosen, following = (7, 3), (7, 11)
    guard = wave(1, 16, frames=500, rate=22050)
    second = wave(2, 16, frames=555)
    def pair(primary, duplicate=None):
        items = [(chosen, primary)]
        if duplicate is not None:
            items.append((chosen, duplicate))
        return bank([*items, (following, guard)])
    for channels in (1, 2, 3, 4, 6, 8):
        for bits in (8, 16, 24):
            for ext in (False, True):
                tag = f"pcm-{channels}-{bits}-" + ("ext" if ext else "classic")
                yield tag, pair(wave(channels, bits, extensible=ext))
                if channels > 2:
                    yield tag+"-rest", pair(wave(channels, bits, extensible=ext, flip=True))
    for n in (2, 3, 4, 6, 8):
        yield f"align-{n}", pair(wave(n, 16, align=2*n-1))
    yield "bits-32", pair(wave(2, 32))
    yield "non-pcm", pair(wave(extensible=True, subformat=3))
    yield "wrong-signature", pair(b"RIFX" + wave()[4:])
    yield "empty-wave", pair(b"")
    yield "short", pair(wave()[:44+53*4])
    yield "odd", pair(wave(missing=1))
    yield "dup-odd", pair(wave(missing=1), second)
    yield "dup-ok", pair(wave(), second)
    yield "dup-unsupported", pair(wave(2, 32), second)
    yield "dup-bad", pair(b"RIFX" + wave()[4:], second)
    yield "later", bank([((-1, 2), guard), (following, guard), (chosen, second)])
    yield "header-only", bank([])
    yield "empty-bank", b""
    yield "wrong-bank", b"WrongSnd" + pair(wave())[8:]


def write(root: Path, original: Path, members):
    inputs = root / "banks"
    inputs.mkdir()
    files = {"test/" + name + ".snd": data for name, data in fixtures()}
    with ZipFile(original) as archive:
        for entry in members:
            path = entry["path"]
            if not path.lower().endswith(".snd"):
                continue
            if any(x in path for x in (":", "..", "\\")) or path.startswith("/") or entry["disposition"] != "retained":
                raise ValueError("Unexpected stock file")
            data = archive.read(path)
            if sha256(data).hexdigest() != entry["sha256"]:
                raise ValueError(path)
            files["stock/" + path] = data
    if len(files) != 88 or sum(s.startswith("stock/") for s in files) != 9:
        raise ValueError("SND fixture inventory")
    pins = {}
    with ZipFile(root/"banks.zip", "x") as z:
        for name, data in sorted(files.items()):
            file = inputs/name
            file.parent.mkdir(exist_ok=True, parents=True)
            with file.open("xb") as stream:
                stream.write(data)
            z.writestr(ZipInfo(name, (2024, 1, 1, 0, 0, 0)), data, compress_type=ZIP_DEFLATED)
            pins[name] = sha256(data).hexdigest()
    with (root/"banks.json").open("x", encoding="utf8", newline="\n") as out:
        json.dump(pins, out, indent=2)
    return pins
