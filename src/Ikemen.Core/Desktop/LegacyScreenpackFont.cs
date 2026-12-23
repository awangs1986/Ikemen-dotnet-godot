// Ikemen GO v1.0.0 src/font.go loadFntV1.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core;

/// <summary>Decodes a legacy FNT's mapped PCX strip and its palette banks.</summary>
internal sealed class LegacyScreenpackFont
{
    private static readonly char[] MapSeparators = [' ', '\t', '\n', '\f', '\r'];

    private readonly Dictionary<int, IndexedSprite> glyphs;
    private readonly byte[][] palettes;
    internal CharacterSection Definition { get; }

    private LegacyScreenpackFont(CharacterSection definition, Dictionary<int, IndexedSprite> glyphs, byte[][] palettes)
    {
        Definition = definition;
        this.glyphs = glyphs;
        this.palettes = palettes;
    }

    internal static LegacyScreenpackFont Read(byte[] file, string path)
    {
        try
        {
            if (file.Length < 32 || !file.AsSpan(0, 12).SequenceEqual("ElecbyteFnt\0"u8))
                throw new InvalidDataException("invalid FNT header");
            var pcx = ReadBlock(file, 16);
            var mapping = ReadBlock(file, 24);
            if (pcx.Length < 128 + 768 || pcx[3] != 8)
                throw new InvalidDataException("expected an 8-bit PCX and an RGB palette");

            int width = U16(pcx, 8) - U16(pcx, 4) + 1;
            int height = U16(pcx, 10) - U16(pcx, 6) + 1;
            int stride = pcx[2] == 1 ? U16(pcx, 66) : 0;
            var encoded = pcx[128..^768];
            int size = checked(width * height);
            if (width <= 0 || height <= 0 || (stride > 0 && stride < width) ||
                (long)encoded.Length * (stride == 0 ? 1 : 63) < size)
                throw new InvalidDataException("invalid FNT atlas dimensions or stride");
            var pixels = IndexedSpriteArchive.DecodePcx(stride == 0 ? encoded[..size] : encoded, width, height, stride);

            var definition = CharacterIni.Read(path, mapping.ToArray()).FirstOrDefault(section => section.Name == "def")
                ?? new CharacterSection("def");
            int defaultWidth = ClampU16(CharacterIni.ReadInteger(definition.Get("size")?.Text ?? ""));
            int colors = Math.Clamp(CharacterIni.ReadInteger(definition.Get("colors")?.Text ?? ""), 1, 255);
            return new(definition, ReadGlyphs(mapping, pixels, width, height, defaultWidth), ReadPalettes(pcx[^768..], colors));
        }
        catch (Exception error) when (error is InvalidDataException or OverflowException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException($"{path}: {error.Message}", error);
        }
    }

    internal IndexedSprite? FindGlyph(int code) => glyphs.GetValueOrDefault(code);

    internal byte[] DecodeGlyph(IndexedSprite glyph, int bank) =>
        IndexedSpriteArchive.DecodeIndexedColors(glyph.Indices.Span, palettes[(uint)bank < palettes.Length ? bank : 0]);

    private static Dictionary<int, IndexedSprite> ReadGlyphs(ReadOnlySpan<byte> mapping, byte[] pixels,
        int width, int height, int defaultWidth)
    {
        var glyphs = new Dictionary<int, IndexedSprite>();
        var strips = new Dictionary<(int Offset, int Width), byte[]>();
        int offset = 0;
        bool readingMap = false;
        // Keep a one-character-per-byte view: the original takes the first byte
        // of a literal label and uses its hex prefix only for 0x labels.
        int activeDefaultWidth = 0;
        foreach (var raw in Encoding.Latin1.GetString(mapping).Split('\n'))
        {
            string line = raw.Trim(MapSeparators);
            if (line.StartsWith('['))
            {
                if (readingMap) break;
                string header = line.Split(';', 2)[0].Trim(MapSeparators);
                if (!header.EndsWith(']')) continue;
                header = header[..(header.IndexOf(']') + 1)];
                if (header.Equals("[def]", StringComparison.OrdinalIgnoreCase))
                    activeDefaultWidth = defaultWidth;
                else if (header.Equals("[map]", StringComparison.OrdinalIgnoreCase))
                    readingMap = true;
                continue;
            }
            if (!readingMap || line.Length == 0) continue;
            string[] fields = line.Split(';', 2)[0].Split(MapSeparators, StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length == 0) continue;
            string character = fields[0];
            int code = character[0];
            if (character.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                code = 0;
                foreach (char digit in character.AsSpan(2))
                {
                    int value = digit switch
                    {
                        >= '0' and <= '9' => digit - '0',
                        >= 'a' and <= 'f' => digit - 'a' + 10,
                        >= 'A' and <= 'F' => digit - 'A' + 10,
                        _ => -1,
                    };
                    if (value < 0) break;
                    code = unchecked((code << 4) | value);
                }
            }
            if (fields.Length > 1) offset = ClampU16(CharacterIni.ReadInteger(fields[1]));
            int start = offset;
            int requestedWidth = fields.Length > 2 ? CharacterIni.ReadInteger(fields[2]) : activeDefaultWidth;
            if (requestedWidth < 0)
            {
                offset = unchecked((ushort)(offset + ClampU16(unchecked(offset - requestedWidth))));
                requestedWidth = unchecked(-requestedWidth);
            }
            int glyphWidth = ClampU16(requestedWidth);
            offset = unchecked((ushort)(offset + glyphWidth));
            if (!Rune.IsValid(code)) continue;

            var key = (start, glyphWidth);
            if (!strips.TryGetValue(key, out var indices))
            {
                indices = new byte[checked(glyphWidth * height)];
                int copy = Math.Min(glyphWidth, width - start);
                if (copy > 0)
                    for (int y = 0; y < height; y++)
                        pixels.AsSpan(y * width + start, copy).CopyTo(indices.AsSpan(y * glyphWidth));
                strips.Add(key, indices);
            }
            glyphs[code] = new IndexedSprite(0, code, 0, 0, glyphWidth, height, 0, indices) { ColorDepth = 8 };
        }
        return glyphs;
    }

    private static byte[][] ReadPalettes(ReadOnlySpan<byte> rgb, int colors)
    {
        int bankSize = Math.Min(255, (colors + 15) / 16 * 16);
        var source = new byte[256 * 4];
        for (int i = 0; i < 256; i++)
        {
            rgb.Slice(i * 3, 3).CopyTo(source.AsSpan(i * 4));
            source[i * 4 + 3] = i == 0 ? (byte)0 : byte.MaxValue;
        }
        var banks = new byte[255 / bankSize][];
        for (int bank = 0; bank < banks.Length; bank++)
        {
            banks[bank] = (byte[])source.Clone();
            source.AsSpan((256 - (bank + 1) * bankSize) * 4, bankSize * 4)
                .CopyTo(banks[bank].AsSpan((256 - bankSize) * 4));
        }
        return banks;
    }

    private static ReadOnlySpan<byte> ReadBlock(byte[] file, int table)
    {
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(table, 4));
        uint length = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(table + 4, 4));
        if (offset > file.Length || length > file.Length - offset)
            throw new InvalidDataException("FNT block extends outside its file");
        return file.AsSpan((int)offset, (int)length);
    }

    private static int U16(ReadOnlySpan<byte> bytes, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(bytes[offset..]);
    private static int ClampU16(long value) => (int)Math.Clamp(value, 0, ushort.MaxValue);
}
