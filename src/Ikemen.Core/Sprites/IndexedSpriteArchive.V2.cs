// Ikemen GO src/image.go: Sff.loadPalettes, ReadPalette, Sprite.readHeaderV2,
// readV2 and shareCopy. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;

namespace Ikemen.Core.Sprites;

public sealed partial class IndexedSpriteArchive
{
    private static byte[] DecodeRle8(ReadOnlySpan<byte> data, int length)
    {
        if (data.IsEmpty) return Array.Empty<byte>();
        var pixels = new byte[length];
        int offset = 0, written = 0;
        while (written < length)
        {
            byte color = (byte)NextByte(data, ref offset);
            int count = 1;
            if ((color & 0xc0) == 0x40)
            {
                count = color & 0x3f;
                color = (byte)NextByte(data, ref offset);
                // A pinned zero-run marker cannot advance either cursor.
                if (count == 0 && offset == data.Length - 1 && data[offset] == 0x40)
                    throw new InvalidDataException("RLE8 stream ends with a zero-length run");
            }
            WriteRun(pixels, ref written, count, color);
        }
        return pixels;
    }

    private static byte[] DecodeRle5(ReadOnlySpan<byte> data, int length)
    {
        if (data.IsEmpty) return Array.Empty<byte>();
        var pixels = new byte[length];
        int offset = 0, written = 0;
        while (written < length)
        {
            int count = NextByte(data, ref offset) + 1;
            int header = NextByte(data, ref offset);
            byte color = (header & 0x80) == 0 ? (byte)0 : (byte)NextByte(data, ref offset);
            WriteRun(pixels, ref written, count, color);

            int packedRuns = header & 0x7f;
            for (int i = 0; i < packedRuns && written < length; i++)
            {
                int packed = NextByte(data, ref offset);
                WriteRun(pixels, ref written, (packed >> 5) + 1, (byte)(packed & 0x1f));
            }
        }
        return pixels;
    }

    private static void WriteRun(Span<byte> pixels, ref int written, int count, byte color)
    {
        int available = Math.Min(count, pixels.Length - written);
        pixels.Slice(written, available).Fill(color);
        written += available;
    }

    // The control byte selects eight packets in LSB-first order. Four short
    // matches reuse their high two bits as the fourth match's distance.
    private static byte[] DecodeLz5(ReadOnlySpan<byte> data, int length)
    {
        if (data.IsEmpty) return Array.Empty<byte>();
        var pixels = new byte[length];
        int offset = 0, written = 0, savedDistance = 0, savedBits = 0;
        while (written < length)
        {
            int control = NextByte(data, ref offset);
            for (int bit = 0; bit < 8 && written < length; bit++)
            {
                int packet = NextByte(data, ref offset);
                if ((control & (1 << bit)) == 0)
                {
                    int run = packet >> 5;
                    if (run == 0) run = NextByte(data, ref offset) + 8;
                    WriteRun(pixels, ref written, run, (byte)(packet & 31));
                    continue;
                }
                int count, distance;
                if ((packet & 63) == 0)
                {
                    distance = ((packet << 2) | NextByte(data, ref offset)) + 1;
                    count = NextByte(data, ref offset) + 3;
                }
                else
                {
                    savedDistance |= (packet & 192) >> savedBits;
                    savedBits += 2;
                    count = (packet & 63) + 1;
                    if (savedBits == 8)
                    {
                        distance = savedDistance + 1;
                        savedDistance = savedBits = 0;
                    }
                    else distance = NextByte(data, ref offset) + 1;
                }
                if (distance > written) throw new InvalidDataException("invalid LZ5 back reference");
                for (int n = 0; n < count && written < length; n++, written++)
                    pixels[written] = pixels[written - distance];
            }
        }
        return pixels;
    }

    private static int NextByte(ReadOnlySpan<byte> data, ref int offset)
    {
        // The original decoder pins its source cursor at the final byte.
        int value = data[offset];
        if (offset < data.Length - 1) offset++;
        return value;
    }

    private static byte[] DecodeRawTrueColor(ReadOnlySpan<byte> data, int offset, int size,
        int width, int height, int depth)
    {
        int length = checked(width * height);
        int stride = depth / 8;
        int completeTexels = Math.Min(length, size / stride);
        var rgba = new byte[checked(length * 4)];

        // Go's binary.Read either fills the declared block or leaves its buffer zeroed.
        // Only complete texels in that block define pixel colors. An incomplete or absent
        // texel is rendered transparent here, since a read beyond the block is undefined.
        bool readComplete = offset <= data.Length && size <= data.Length - offset;
        if (depth == 32)
        {
            if (readComplete)
            {
                int colorBytes = completeTexels * 4;
                data.Slice(offset, colorBytes).CopyTo(rgba);
                for (int target = 0; target < colorBytes; target += 4)
                    if (rgba[target + 3] == 0) rgba.AsSpan(target, 3).Clear();
            }
            return rgba;
        }

        for (int texel = 0; texel < completeTexels; texel++)
        {
            int target = texel * 4;
            if (readComplete) data.Slice(offset + texel * 3, 3).CopyTo(rgba.AsSpan(target, 3));
            rgba[target + 3] = byte.MaxValue;
        }
        return rgba;
    }

    private void ReadV2(byte[] data, IReadOnlySet<(int, int)>? selected)
    {
        int table = U32(data, 36), count = U32(data, 40);
        int local = U32(data, 52), translated = U32(data, 60);
        int paletteTable = U32(data, 44), paletteCount = U32(data, 48);
        Block(data, paletteTable, checked(paletteCount * 16));
        Block(data, table, checked(count * 28));
        for (int i = 0; i < paletteCount; i++)
        {
            int header = paletteTable + i * 16;
            var key = (U16(data, header), U16(data, header + 2));
            if (key == (1, 1)) lastBasePaletteHeader = i;
            int size = U32(data, header + 12);
            int index = i;
            byte[] colors;
            bool duplicate = paletteKeys.TryGetValue(key, out int existing);
            if (duplicate || size == 0)
            {
                index = duplicate ? existing : U16(data, header + 6);
                colors = palettes.Count == 0 ? Array.Empty<byte>() : palettes[index < i ? index : 0];
            }
            else
            {
                var source = Block(data, checked(local + U32(data, header + 8)), size);
                int depth = 16;
                while (depth < 256 && depth < size / 4) depth *= 2;
                colors = new byte[depth * 4];
                source[..Math.Min(size / 4 * 4, colors.Length)].CopyTo(colors);
                if (data[13] == 0)
                    for (int k = 0; k < depth; k++) colors[k * 4 + 3] = (byte)(k == 0 ? 0 : 255);
            }
            palettes.Add(colors);
            if (index != i)
            {
                if (!duplicatePaletteIndices.TryGetValue(index, out var duplicates))
                    duplicatePaletteIndices[index] = duplicates = [];
                duplicates.Add(i);
            }
            paletteKeys[key] = index;
            paletteColorCounts[key] = U16(data, header + 4);
        }

        var needed = selected is null ? null : SelectSpriteRecords(count, selected, index =>
        {
            int offset = table + index * 28;
            return ((U16(data, offset), U16(data, offset + 2)),
                U32(data, offset + 20) == 0 ? U16(data, offset + 12) : -1);
        });
        var order = new IndexedSprite?[count];
        // Bound synthesized data across this archive. A small damaged file must not
        // allocate arbitrary textures just by declaring dimensions in its headers.
        int remainingRawIndexRecovery = data.Length;
        for (int i = 0; i < count; i++)
        {
            if (needed is not null && !needed[i]) continue;
            int h = table + i * 28;
            int group = U16(data, h), number = U16(data, h + 2);
            int width = U16(data, h + 4), height = U16(data, h + 6);
            int size = U32(data, h + 20), pal = U16(data, h + 24);
            int depth = data[h + 15];
            ReadOnlyMemory<byte> indices = default, colors = default;
            try
            {
                if (size == 0)
                {
                    int link = U16(data, h + 12);
                    var other = link < i ? order[link] : null;
                    if (other is { } source)
                    {
                        width = source.Width;
                        height = source.Height;
                        indices = source.Indices;
                        colors = source.TrueColorRgba;
                        depth = source.ColorDepth;
                    }
                    else
                    {
                        // An unresolved/forward link has no texture. The V2 header still
                        // defines the sprite's geometry, and the original resets palette index.
                        pal = 0;
                    }
                }
                else
                {
                    int bank = (U16(data, h + 26) & 1) == 0 ? local : translated;
                    int offset = checked(bank + U32(data, h + 16));
                    int format = data[h + 14];
                    if (format == 0 && depth == 8)
                    {
                        // The original suppresses a raw indexed block whose declared count
                        // differs from the sprite area, independent of its physical bytes.
                        if (size == checked(width * height))
                        {
                            if (offset <= data.Length && size <= data.Length - offset)
                                indices = data.AsSpan(offset, size).ToArray();
                            else
                            {
                                // Go's failed binary.Read leaves the whole buffer zeroed,
                                // including its readable prefix. Do not keep partial indices.
                                if (size > remainingRawIndexRecovery)
                                    throw new InvalidDataException("truncated raw indexed data exceeds archive recovery budget");
                                remainingRawIndexRecovery -= size;
                                indices = new byte[size];
                            }
                        }
                    }
                    else if (format == 0 && depth is 24 or 32)
                    {
                        colors = DecodeRawTrueColor(data, offset, size, width, height, depth);
                    }
                    else
                    {
                        var bytes = Block(data, offset, size);
                        if (format is 11 or 12 && bytes.Length >= 4)
                        {
                            (width, height, var pixels) = SpritePng.ReadRgba(bytes[4..]);
                            colors = pixels;
                        }
                        else
                        {
                            // Compressed encodings decide their texture carrier from the
                            // format, not the reported depth. Only raw pixels use depth
                            // to determine which byte layout can be read.
                            if (format == 0)
                                throw new InvalidDataException($"unsupported SFF v2 color depth {depth}");
                            int length = checked(width * height);
                            indices = format switch
                            {
                                2 => DecodeRle8(bytes[Math.Min(4, bytes.Length)..], length),
                                3 => DecodeRle5(bytes[Math.Min(4, bytes.Length)..], length),
                                4 when bytes.Length >= 4 => DecodeLz5(bytes[4..], length),
                                10 when bytes.Length >= 4 => SpritePng.ReadIndexed(bytes[4..], width, height),
                                _ => throw new InvalidDataException($"unsupported or incomplete SFF v2 format {format}")
                            };
                        }
                    }
                }
            }
            catch (Exception error) when (error is InvalidDataException or IOException or OverflowException)
            {
                throw new InvalidDataException($"sprite {group},{number}: {error.Message}", error);
            }
            var sprite = new IndexedSprite(group, number, I16(data, h + 8), I16(data, h + 10), width, height, pal, indices)
            {
                TrueColorRgba = colors,
                ColorDepth = depth
            };
            order[i] = sprite;
            if (selected is null || selected.Contains((group, number))) sprites.TryAdd((group, number), sprite);
        }
    }
}
