"""Rebuild the original 4×3 indexed sprite, linked element and two character palettes."""
from pathlib import Path
import struct

HERE = Path(__file__).resolve().parents[2] / "fixture/chars/prism"
pixels = bytes([0, 1, 2, 0, 1, 2, 0, 0, 0, 0, 1, 2])
blue = bytes([0, 0, 0, 0, 64, 188, 219, 255, 250, 215, 39, 255])
red = bytes([0, 0, 0, 0, 230, 92, 55, 255, 250, 215, 39, 255])
header = bytearray(512)
header[:16] = b"ElecbyteSpr\0" + bytes([0, 1, 0, 2])
sprite = struct.Struct("<4H2hHBBIIHH")
palette = struct.Struct("<4H2I")
palette_offset = 512 + 2 * sprite.size
data_offset = palette_offset + 2 * palette.size
struct.pack_into("<8I", header, 36, 512, 2, palette_offset, 2, data_offset, 36, 0, 0)
with (HERE / "prism.sff").open("wb") as target:
    target.write(header)
    target.write(sprite.pack(0, 0, 4, 3, 1, 3, 0, 0, 8, 24, 12, 0, 0))
    target.write(sprite.pack(0, 1, 0, 0, 3, 1, 0, 0, 8, 0, 0, 0, 0))
    target.write(palette.pack(1, 1, 3, 0, 0, 12))
    target.write(palette.pack(1, 2, 3, 0, 12, 12))
    target.write(blue + red + pixels)
