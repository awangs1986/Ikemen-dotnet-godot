"""Encode captured CC0 model poses into a two-palette, raw-indexed SFF 2.1."""
import argparse
from collections import Counter
import colorsys
import json
from pathlib import Path
import struct

HERE = Path(__file__).resolve().parent
SIZE = 160
SPRITE = struct.Struct("<HHHHhhHBBIIHH")
PALETTE = struct.Struct("<HHHHII")


def encode(raw, output):
    poses, counts = [], Counter()
    for group, number, _, _ in json.loads((HERE / "poses.json").read_bytes()):
        rgba = (raw / f"{group}-{number}.rgba").read_bytes()
        if len(rgba) != SIZE * SIZE * 4:
            raise ValueError("Unexpected capture dimensions")
        opaque = {}
        for i in range(0, len(rgba), 4):
            if rgba[i+3] < 128:
                continue
            x, y = (i // 4) % SIZE, (i // 4) // SIZE
            if x in (0, SIZE-1) or y in (0, SIZE-1):
                raise ValueError(f"Cropped silhouette {group},{number}")
            rgb = tuple(rgba[i:i+3])
            opaque[x, y] = rgb
            counts[rgb] += 1
        poses.append((group, number, opaque))
    colors = [rgb for rgb, _ in sorted(counts.items(), key=lambda kv: (-kv[1], kv[0]))[:255]]
    mapped = {rgb: i+1 for i, rgb in enumerate(colors)}
    for rgb in counts.keys() - mapped.keys():
        mapped[rgb] = min(range(len(colors)), key=lambda i: sum((a-b)**2 for a,b in zip(rgb,colors[i]))) + 1

    def swatch(rgb, alternate):
        r, g, b = (x / 255 for x in rgb)
        h, s, v = colorsys.rgb_to_hsv(r, g, b)
        if alternate and .04 <= h <= .18 and s >= .26:
            r, g, b = colorsys.hsv_to_rgb(.50, min(1, s*.84), v*.92)
        return bytes((round(r*255), round(g*255), round(b*255), 255))

    # Index zero remains transparent in both character palettes.
    palettes = [bytes(4) + b"".join(swatch(rgb, second) for rgb in colors) for second in (False, True)]
    local = bytearray(b"".join(palettes))
    nodes = bytearray()
    for group, number, opaque in poses:
        xs, ys = zip(*opaque)
        left, top, right, bottom = min(xs), min(ys), max(xs), max(ys)
        width, height = right-left+1, bottom-top+1
        pixels = bytes(mapped.get(opaque.get((x, y)), 0) for y in range(top, bottom+1) for x in range(left, right+1))
        axis = SIZE//2-left
        if group == 5110:
            pixels = bytes(pixels[x*width + width-y-1] for y in range(width) for x in range(height))
            width, height = height, width
            axis = width // 2
        # Remove vertical animation root motion. Original battle coordinates establish the sole contact.
        nodes.extend(SPRITE.pack(group,number,width,height,axis,height,0,0,8,len(local),len(pixels),0,0))
        local.extend(pixels)
    table = b"".join(PALETTE.pack(1, i+1, len(colors)+1, 0, i*len(palettes[0]), len(palettes[i])) for i in range(2))
    header = bytearray(512)
    header[:16] = b"ElecbyteSpr\x00\x00\x00\x01\x02"
    pal_offset, data_offset = 512 + len(nodes), 512 + len(nodes) + len(table)
    struct.pack_into("<8I",header,36,512,len(poses),pal_offset,2,data_offset,len(local),data_offset+len(local),0)
    output.write_bytes(header + nodes + table + local)
    print(f"{len(poses)} poses, {len(colors)} shared colors, {output.stat().st_size} SFF bytes")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("raw", type=Path)
    parser.add_argument("output", type=Path)
    args = parser.parse_args()
    encode(args.raw, args.output)
