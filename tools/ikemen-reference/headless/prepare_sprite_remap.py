"""Prepare the independent sprite selection fixture from the existing near case."""

import argparse
from pathlib import Path
import runpy
import struct


HERE = Path(__file__).resolve().parent


def prepare(directory):
    near = runpy.run_path(str(HERE.parent / "hits" / "cases.py"))
    near["prepare"](directory, "near")
    character = directory / "chars" / "reference-walker"
    definition = character / "reference-walker.def"
    definition.write_bytes(definition.read_bytes().replace(
        b"st = walker.cns", b"st = walker.cns\nst1 = sprite-remap.zss", 1))
    script = (HERE / "sprite-remap.zss").read_bytes().replace(b"\r\n", b"\n")
    (character / "sprite-remap.zss").write_bytes(script)
    constants = character / "walker.cns"
    constants.write_bytes(constants.read_bytes() + b"\n[RemapPreset Trail]\n0,0 = 0,1\n0,1 = 0,2\n")

    # Give every selected identity a real SFF record, with a distinct X axis for
    # follow-up pixel checks. The original fixture uses one unlinked SFFv1 sprite.
    sprites = character / "walker.sff"
    original = sprites.read_bytes()
    header_size = 512
    record_size = 32
    count = 4
    header = bytearray(original[:header_size])
    groups, images, first, length = struct.unpack_from("<4I", header, 16)
    if (groups, images, first, length) != (1, 1, header_size, record_size):
        raise ValueError("Expected the near fixture's single SFFv1 marker sprite")
    struct.pack_into("<I", header, 20, count)
    marker = original[header_size:]
    records = []
    for number in range(count):
        record = bytearray(marker)
        next_offset = header_size + (number + 1) * len(marker) if number < count - 1 else 0
        struct.pack_into("<I", record, 0, next_offset)
        struct.pack_into("<h", record, 8, 2 + number)
        struct.pack_into("<H", record, 14, number)
        records.append(record)
    sprites.write_bytes(header + b"".join(records))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("game", type=Path)
    prepare(parser.parse_args().game)
