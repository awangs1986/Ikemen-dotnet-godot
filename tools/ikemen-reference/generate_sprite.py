"""Generate the original 4x6 indexed marker sprite used by the fixture."""

from pathlib import Path
import struct


def marker_sff():
    pixels = (
        b"\0\1\1\0"
        b"\0\1\1\0"
        b"\0\1\1\0"
        b"\0\1\1\1"
        b"\0\1\1\0"
        b"\0\1\0\1"
    )
    pcx_header = bytearray(128)
    pcx_header[:4] = bytes((10, 5, 1, 8))
    struct.pack_into("<HHHHHH", pcx_header, 4, 0, 0, 3, 5, 72, 72)
    pcx_header[65] = 1
    struct.pack_into("<HH", pcx_header, 66, 4, 1)
    palette = bytes((0, 0, 0, 52, 184, 209)) + bytes(762)
    pcx = bytes(pcx_header) + pixels + b"\x0c" + palette

    header = b"ElecbyteSpr\0" + struct.pack("<4B4I", 0, 0, 0, 1, 1, 1, 512, 32)
    sprite = struct.pack("<IIhhHHHB", 0, len(pcx), 2, 6, 0, 0, 0, 0)
    return header.ljust(512, b"\0") + sprite.ljust(32, b"\0") + pcx


if __name__ == "__main__":
    root = Path(__file__).resolve().parent
    (root / "fixture/chars/reference-walker/walker.sff").write_bytes(marker_sff())
