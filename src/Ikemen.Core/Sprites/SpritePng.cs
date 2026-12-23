using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace Ikemen.Core.Sprites;

// Ikemen GO Sprite.readV2 reads indexed PNG as palette indices and decodes formats
// 11/12 as color pixels. Keep straight RGBA8 for consumers using straight-alpha blending.
internal static class SpritePng
{
    private static readonly uint[] CrcTable = CreateCrcTable();
    private static readonly Pass FullImage = new(0, 0, 1, 1);
    private static readonly Pass[] Adam7 =
    [
        new(0, 0, 8, 8),
        new(4, 0, 8, 8),
        new(0, 4, 4, 8),
        new(2, 0, 4, 4),
        new(0, 2, 2, 4),
        new(1, 0, 2, 2),
        new(0, 1, 1, 2)
    ];

    private readonly record struct Pass(int X, int Y, int StepX, int StepY);
    private readonly record struct Header(int Width, int Height, int Depth, int ColorType, bool Interlaced)
    {
        internal int Channels => ColorType switch
        {
            2 => 3,
            4 => 2,
            6 => 4,
            _ => 1
        };

        internal int BitsPerPixel => Depth * Channels;
    }

    private readonly record struct Colors(byte[] Palette, byte[] Transparency);

    internal static byte[] ReadIndexed(ReadOnlySpan<byte> data, int width, int height) =>
        Read(data, (width, height)).Pixels;

    internal static (int Width, int Height, byte[] Pixels) ReadRgba(ReadOnlySpan<byte> data) =>
        Read(data, expectedIndexedSize: null);

    private static (int Width, int Height, byte[] Pixels) Read(ReadOnlySpan<byte> data,
        (int Width, int Height)? expectedIndexedSize)
    {
        ReadOnlySpan<byte> signature = [137, 80, 78, 71, 13, 10, 26, 10];
        if (!data.StartsWith(signature)) throw new InvalidDataException("invalid PNG signature");
        data = data[8..];
        Header header = default;
        byte[] palette = [], transparency = [];
        bool end = false;
        using var compressed = new MemoryStream();
        while (data.Length >= 12)
        {
            int size = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data));
            if (size > data.Length - 12) throw new InvalidDataException("truncated PNG chunk");
            var type = data.Slice(4, 4);
            var bytes = data.Slice(8, size);
            uint crc = uint.MaxValue;
            foreach (byte value in data.Slice(4, size + 4))
                crc = (crc >> 8) ^ CrcTable[(crc ^ value) & 0xff];
            if (~crc != BinaryPrimitives.ReadUInt32BigEndian(data[(8 + size)..]))
                throw new InvalidDataException("invalid PNG chunk CRC");
            if (type.SequenceEqual("IHDR"u8))
            {
                if (header.Width != 0) throw new InvalidDataException("duplicate PNG header");
                header = ReadHeader(bytes);
            }
            else if (type.SequenceEqual("PLTE"u8))
            {
                if (size is 0 or > 768 || size % 3 != 0)
                    throw new InvalidDataException("invalid PNG palette length");
                palette = bytes.ToArray();
            }
            else if (type.SequenceEqual("tRNS"u8))
            {
                bool validLength = header.ColorType switch
                {
                    0 => size == 2,
                    2 => size == 6,
                    3 => size <= 256,
                    _ => false
                };
                if (!validLength) throw new InvalidDataException("invalid PNG transparency length");
                transparency = bytes.ToArray();
            }
            else if (type.SequenceEqual("IDAT"u8)) compressed.Write(bytes);
            else if (type.SequenceEqual("IEND"u8)) { end = true; break; }
            data = data[(size + 12)..];
        }
        if (header.Width == 0 || !end || (header.ColorType == 3 && palette.Length == 0))
            throw new InvalidDataException("incomplete PNG");
        bool indexed = expectedIndexedSize.HasValue && header.ColorType == 3;
        // Format 10 uses only paletted indices. The original still parses valid PNGs of
        // other color types, and only uploads a paletted image whose texel count fits.
        bool hasTexture = expectedIndexedSize is not { } expected ||
            (indexed && (long)header.Width * header.Height == (long)expected.Width * expected.Height);
        compressed.Position = 0;
        using var input = new ZLibStream(compressed, CompressionMode.Decompress);
        var pixels = hasTexture ? new byte[checked(header.Width * header.Height * (indexed ? 1 : 4))] : [];
        var colors = new Colors(palette, transparency);
        if (header.Interlaced)
        {
            foreach (var pass in Adam7) ReadPass(input, pixels, header, pass, indexed, colors);
        }
        else ReadPass(input, pixels, header, FullImage, indexed, colors);
        if (input.ReadByte() != -1) throw new InvalidDataException("unexpected data after PNG image rows");
        return (header.Width, header.Height, pixels);
    }

    private static uint[] CreateCrcTable()
    {
        const uint polynomial = 0xedb88320u;
        var table = new uint[256];
        for (int value = 0; value < table.Length; value++)
        {
            uint crc = (uint)value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : polynomial);
            table[value] = crc;
        }
        return table;
    }

    private static Header ReadHeader(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 13) throw new InvalidDataException("invalid PNG header length");
        int width = BinaryPrimitives.ReadInt32BigEndian(bytes);
        int height = BinaryPrimitives.ReadInt32BigEndian(bytes[4..]);
        int depth = bytes[8], color = bytes[9];
        bool validDepth = color switch
        {
            0 => depth is 1 or 2 or 4 or 8 or 16,
            3 => depth is 1 or 2 or 4 or 8,
            2 or 4 or 6 => depth is 8 or 16,
            _ => false
        };
        if (width <= 0 || height <= 0 || !validDepth || bytes[10] != 0 || bytes[11] != 0 || bytes[12] > 1)
            throw new InvalidDataException("invalid PNG image format");
        return new(width, height, depth, color, bytes[12] == 1);
    }

    private static void ReadPass(Stream input, byte[] pixels, Header header, Pass pass, bool indexed, Colors colors)
    {
        if (pass.X >= header.Width || pass.Y >= header.Height) return;
        int passWidth = 1 + (header.Width - 1 - pass.X) / pass.StepX;
        int rowBytes = checked((passWidth * header.BitsPerPixel + 7) / 8);
        int filterStride = (header.BitsPerPixel + 7) / 8;
        bool contiguousRgba = header is { Depth: 8, ColorType: 6 } && pass.StepX == 1;
        var row = new byte[rowBytes];
        var previous = new byte[rowBytes];
        for (int y = pass.Y; y < header.Height; y += pass.StepY)
        {
            int filter = input.ReadByte();
            if (filter is < 0 or > 4) throw new InvalidDataException("invalid PNG row filter");
            input.ReadExactly(row);
            if (pixels.Length == 0) continue; // Validate the scanline without allocating an unused full image.
            UndoFilter(row, previous, filterStride, filter);

            int output = y * header.Width + pass.X;
            if (contiguousRgba)
            {
                CopyRgbaRow(row, pixels.AsSpan(output * 4, rowBytes));
            }
            else if (indexed && header.Depth == 8 && pass.StepX == 1)
            {
                row.AsSpan().CopyTo(pixels.AsSpan(output));
            }
            else
            {
                for (int x = 0; x < passWidth; x++, output += pass.StepX)
                {
                    if (indexed) pixels[output] = (byte)Sample(row, x, header.Depth);
                    else WriteColor(row, x * header.Channels, header, colors, pixels.AsSpan(output * 4, 4));
                }
            }
            (previous, row) = (row, previous);
        }
    }

    private static void UndoFilter(byte[] row, byte[] previous, int stride, int filter)
    {
        switch (filter)
        {
            case 1: // Sub
                for (int i = stride; i < row.Length; i++)
                    row[i] = unchecked((byte)(row[i] + row[i - stride]));
                break;
            case 2: // Up
                for (int i = 0; i < row.Length; i++)
                    row[i] = unchecked((byte)(row[i] + previous[i]));
                break;
            case 3: // Average
                for (int i = 0; i < stride; i++)
                    row[i] = unchecked((byte)(row[i] + previous[i] / 2));
                for (int i = stride; i < row.Length; i++)
                    row[i] = unchecked((byte)(row[i] + (row[i - stride] + previous[i]) / 2));
                break;
            case 4: // Paeth
                for (int i = 0; i < stride; i++)
                    row[i] = unchecked((byte)(row[i] + previous[i]));
                for (int i = stride; i < row.Length; i++)
                    row[i] = unchecked((byte)(row[i] + Paeth(row[i - stride], previous[i], previous[i - stride])));
                break;
        }
    }

    private static void CopyRgbaRow(ReadOnlySpan<byte> row, Span<byte> output)
    {
        row.CopyTo(output);
        // Apply the sprite's zero-alpha rule only to the output. PNG predictors need the original RGB.
        uint alphaMask = BitConverter.IsLittleEndian ? 0xff000000u : 0x000000ffu;
        foreach (ref uint pixel in MemoryMarshal.Cast<byte, uint>(output))
            if ((pixel & alphaMask) == 0) pixel = 0;
    }

    private static void WriteColor(ReadOnlySpan<byte> row, int sample, Header header, Colors colors, Span<byte> pixel)
    {
        int depth = header.Depth;
        int first = Sample(row, sample, depth);
        byte alpha = byte.MaxValue;
        switch (header.ColorType)
        {
            case 3:
                int color = first * 3;
                if (color < colors.Palette.Length) colors.Palette.AsSpan(color, 3).CopyTo(pixel);
                if (first < colors.Transparency.Length) alpha = colors.Transparency[first];
                break;
            case 0 or 4:
                pixel[0] = pixel[1] = pixel[2] = ByteSample(first, depth);
                if (header.ColorType == 4) alpha = ByteSample(Sample(row, sample + 1, depth), depth);
                else if (colors.Transparency.Length != 0 &&
                    first == BinaryPrimitives.ReadUInt16BigEndian(colors.Transparency)) alpha = 0;
                break;
            default:
                int green = Sample(row, sample + 1, depth);
                int blue = Sample(row, sample + 2, depth);
                pixel[0] = ByteSample(first, depth);
                pixel[1] = ByteSample(green, depth);
                pixel[2] = ByteSample(blue, depth);
                if (header.ColorType == 6) alpha = ByteSample(Sample(row, sample + 3, depth), depth);
                else if (colors.Transparency.Length != 0 && first == BinaryPrimitives.ReadUInt16BigEndian(colors.Transparency) &&
                    green == BinaryPrimitives.ReadUInt16BigEndian(colors.Transparency.AsSpan(2)) &&
                    blue == BinaryPrimitives.ReadUInt16BigEndian(colors.Transparency.AsSpan(4))) alpha = 0;
                break;
        }
        // Sprite.SetRaw zeroes the RGB channels when alpha is zero to prevent color bleed.
        if (alpha == 0) pixel[..3].Clear();
        pixel[3] = alpha;
    }

    private static int Sample(ReadOnlySpan<byte> row, int index, int depth)
    {
        if (depth == 8) return row[index];
        if (depth == 16) return BinaryPrimitives.ReadUInt16BigEndian(row[(index * 2)..]);
        int bit = index * depth;
        return (row[bit / 8] >> (8 - depth - (bit % 8))) & ((1 << depth) - 1);
    }

    private static byte ByteSample(int sample, int depth) =>
        (byte)(depth >= 8 ? sample >> (depth - 8) : sample * 255 / ((1 << depth) - 1));

    private static int Paeth(int a, int b, int c)
    {
        int p = a + b - c;
        int da = Math.Abs(p - a), db = Math.Abs(p - b), dc = Math.Abs(p - c);
        return da <= db && da <= dc ? a : db <= dc ? b : c;
    }
}
