using System.Buffers.Binary;
using Ikemen.Core.Sprites;

internal static class SyntheticSffV2Checks
{
    public static void RunRle()
    {
        CheckPixels("RLE8 literals, runs and trailing spill", 2, 4, 2, 8,
            [0x02, 0x43, 0x04, 0x40, 0x7e, 0x80, 0xc0, 0x47, 0x1f],
            [2, 4, 4, 4, 128, 192, 31, 31]);
        CheckPixels("RLE5 explicit colors, packed runs and implicit zero", 3, 4, 3, 5,
            [2, 0x82, 7, 0x22, 0x7f, 0, 0, 1, 0x80, 9],
            [7, 7, 7, 2, 2, 31, 31, 31, 31, 0, 9, 9]);
        CheckPixels("RLE8 reads a final byte repeatedly", 2, 4, 1, 8, [0x41], [65, 65, 65, 65]);
        CheckPixels("RLE5 reads a final byte repeatedly and decodes palette indices regardless of depth", 3,
            7, 1, 32, [1, 0x81],
            [129, 129, 1, 1, 1, 1, 1]);
        CheckPixels("LZ5 carrier is indexed despite a declared depth of 32", 4, 2, 1, 32,
            [0, 0x21, 0x22], [1, 2]);
        CheckPixels("RLE8 empty block", 2, 1, 1, 8, [], []);
        CheckPixels("RLE5 empty block", 3, 1, 1, 5, [], []);

        try
        {
            IndexedSpriteArchive.Decode(BuildArchive(2, 1, 1, 8, [0x40]), "stalled.sff");
            throw new Exception("A terminal RLE8 zero run must terminate with a diagnosis");
        }
        catch (InvalidDataException error) when (error.Message.Contains(
            "stalled.sff: sprite 7,1: RLE8 stream ends with a zero-length run", StringComparison.Ordinal))
        {
            Console.WriteLine("PASS SFF v2 RLE8 and RLE5 synthetic archive checks");
        }
    }

    public static void RunPng()
    {
        // Small indexed PNGs with a green PLTE, paired with the SFF's red palette. Scanlines
        // include odd widths, byte padding, all five filter types, and empty Adam7 passes.
        CheckPng("one-bit rows with byte padding and Up filter", 9, 2,
            "iVBORw0KGgoAAAANSUhEUgAAAAkAAAACAQMAAACwmGSQAAAABlBMVEUAAAAAAQC8fIiOAAAADklEQVR4nGMIbWAKbQAABN8BrYbW//4AAAAASUVORK5CYII=",
            [0, 1, 0, 1, 0, 1, 0, 1, 1, 1, 0, 1, 0, 1, 0, 1, 0, 0]);
        CheckPng("four-bit rows with Sub and Average filters", 3, 2,
            "iVBORw0KGgoAAAANSUhEUgAAAAMAAAACBAMAAABvWnspAAAAMFBMVEUAAAAAAQAAAgAAAwAABAAABQAABgAABwAACAAACQAACgAACwAADAAADQAADgAADwBbb4tOAAAADklEQVR4nGO0FWZ+kAkAA7sBniKmALQAAAAASUVORK5CYII=",
            [3, 13, 5, 15, 14, 1]);
        CheckPng("two-bit rectangular pixel rows from all seven Adam7 passes", 5, 5,
            "iVBORw0KGgoAAAANSUhEUgAAAAUAAAAFAgMAAAGHBv7gAAAADFBMVEUAAAAAAQAAAgAAAwCorjerAAAAHklEQVR4nGNgAAHGBiYGZgWWAhYGFgbGjeeZI18AABg2A+jnRDP8AAAAAElFTkSuQmCC",
            [
                0, 1, 2, 3, 0,
                2, 3, 0, 1, 2,
                0, 1, 2, 3, 0,
                2, 3, 0, 1, 2,
                0, 1, 2, 3, 0
            ]);
        CheckPng("one pixel from the first Adam7 pass", 1, 1,
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABAQMAAAFS3GZcAAAABlBMVEUAAAAAAQC8fIiOAAAACklEQVR4nGNoAAAAggCBd81ytgAAAABJRU5ErkJggg==",
            [1]);
        Console.WriteLine("PASS packed and Adam7 indexed PNGs in SFF v2");
        CheckPng("format 10 nonpaletted PNG preserves empty header sprite", 2, 1,
            "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABCAYAAAD0In+KAAAAEUlEQVR4nGM4kWLUIGcTxQAADpECk8tAdbMAAAAASUVORK5CYII=", []);
        CheckPng("format 10 uses paletted texel count, not geometry", 2, 1,
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAACCAMAAACuX0YVAAAABlBMVEUAAAABAgMPmuDAAAAADElEQVR4nGNgZGAAAAAHAALpEtlMAAAAAElFTkSuQmCC", [1, 0]);
        CheckPng("format 10 wrong texel count keeps empty header sprite", 2, 1,
            "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAMAAAAoyzS7AAAABlBMVEUAAAABAgMPmuDAAAAACklEQVR4nGNgBAAAAwACS/Xd6gAAAABJRU5ErkJggg==", []);
        Console.WriteLine("PASS format 10 PNG fallback validates payload and preserves header sprite");
        CheckPixels("raw indexed exact size", 0, 2, 1, 8, [1, 2], [1, 2]);
        CheckPixels("raw indexed short declared block has no texture", 0, 2, 1, 8, [1], []);
        CheckPixels("raw indexed long declared block has no texture", 0, 2, 1, 8, [1, 2, 3], []);
        Console.WriteLine("PASS raw indexed SFF keeps geometry when declared texel count mismatches");
        var shortRead = BuildArchive(0, 2, 1, 8, [1, 2])[..^1];
        var sprite = IndexedSpriteArchive.Decode(shortRead, "raw-short-read.sff").Find(7, 1)!;
        if ((sprite.Width, sprite.Height, sprite.AxisX, sprite.AxisY) != (2, 1, -2, 3) ||
            !sprite.Indices.Span.SequenceEqual(new byte[] { 0, 0 }))
            throw new Exception("A failed raw indexed read clears the entire block, including its prefix.");
        var shortWrongCount = BuildArchive(0, 2, 1, 8, [1, 2, 3])[..^2];
        if (!IndexedSpriteArchive.Decode(shortWrongCount, "raw-short-wrong-count.sff").Find(7, 1)!.PixelData.IsEmpty)
            throw new Exception("A truncated raw block with a mismatched count must not upload a texture.");
        var oversizedRaw = BuildArchive(0, 4096, 1, 8, [1]);
        BinaryPrimitives.WriteInt32LittleEndian(oversizedRaw.AsSpan(512 + 20), 4096);
        try
        {
            IndexedSpriteArchive.Decode(oversizedRaw, "raw-oversized.sff");
            throw new Exception("A truncated raw block cannot exceed the archive recovery budget.");
        }
        catch (InvalidDataException error) when (error.Message.Contains(
            "raw-oversized.sff: sprite 7,1: truncated raw indexed data exceeds archive recovery budget",
            StringComparison.Ordinal))
        {
            Console.WriteLine("PASS truncated raw indexed SFF recovers bounded zeroed texels");
        }
        byte[] dangling = BuildArchive(0, 17, 9, 8, [1]);
        // Point the only record at a not-yet-loaded slot; leave its own dimensions intact.
        BinaryPrimitives.WriteUInt16LittleEndian(dangling.AsSpan(512 + 12), 2);
        BinaryPrimitives.WriteInt32LittleEndian(dangling.AsSpan(512 + 20), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(dangling.AsSpan(512 + 24), 1);
        var placeholder = IndexedSpriteArchive.Decode(dangling, "forward-link.sff").Find(7, 1)!;
        if ((placeholder.Width, placeholder.Height, placeholder.AxisX, placeholder.AxisY) != (17, 9, -2, 3) ||
            !placeholder.PixelData.IsEmpty || placeholder.PaletteIndex != 0)
            throw new Exception("An unresolved SFF v2 link uses its authored geometry and no texture.");
        Console.WriteLine("PASS unresolved SFF v2 link keeps geometry and clears its palette");
    }

    private static void CheckPng(string name, ushort width, ushort height, string base64, byte[] expected) =>
        CheckPixels(name, 10, width, height, 8, Convert.FromBase64String(base64), expected);

    private static void CheckPixels(string name, byte format, ushort width, ushort height, byte depth,
        byte[] packed, byte[] expected)
    {
        var archive = IndexedSpriteArchive.Decode(BuildArchive(format, width, height, depth, packed), name);
        var sprite = archive.Find(7, 1) ?? throw new Exception($"{name}: missing sprite");
        if ((sprite.Width, sprite.Height, sprite.AxisX, sprite.AxisY) != (width, height, -2, 3) ||
            !sprite.Indices.Span.SequenceEqual(expected))
            throw new Exception($"{name}: dimensions, axes, or pixel indices differ");
        byte[] rgba = archive.Rgba(sprite, 1);
        if (depth > 8)
        {
            if (rgba.Length != checked(expected.Length * 4) || rgba.Any(b => b != 0))
                throw new Exception($"{name}: false global palette for an indexed texture with true-color depth");
            return;
        }
        for (int i = 0; i < expected.Length; i++)
        {
            byte color = expected[i];
            if (rgba[i * 4] != color || rgba[i * 4 + 1] != 0 || rgba[i * 4 + 2] != 0 ||
                rgba[i * 4 + 3] != (color == 0 ? 0 : 255))
                throw new Exception($"{name}: palette application differs at pixel {i}");
        }
    }

    private static byte[] BuildArchive(byte format, ushort width, ushort height, byte depth, byte[] packed)
    {
        const int spriteTable = 512, paletteTable = spriteTable + 28, localData = paletteTable + 16;
        const int paletteSize = 256 * 4;
        int prefixSize = format == 0 ? 0 : 4;
        int blockSize = prefixSize + packed.Length;
        var data = new byte[localData + paletteSize + blockSize];
        "ElecbyteSpr\0"u8.CopyTo(data);
        data[13] = 1;
        data[15] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(36), spriteTable);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(40), 1);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(44), paletteTable);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(48), 1);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(52), localData);
        BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(56), paletteSize + blockSize);

        var sprite = data.AsSpan(spriteTable, 28);
        BinaryPrimitives.WriteUInt16LittleEndian(sprite, 7);
        BinaryPrimitives.WriteUInt16LittleEndian(sprite[2..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(sprite[4..], width);
        BinaryPrimitives.WriteUInt16LittleEndian(sprite[6..], height);
        BinaryPrimitives.WriteInt16LittleEndian(sprite[8..], -2);
        BinaryPrimitives.WriteInt16LittleEndian(sprite[10..], 3);
        sprite[14] = format;
        sprite[15] = depth;
        BinaryPrimitives.WriteInt32LittleEndian(sprite[16..], paletteSize);
        BinaryPrimitives.WriteInt32LittleEndian(sprite[20..], blockSize);

        var palette = data.AsSpan(paletteTable, 16);
        BinaryPrimitives.WriteUInt16LittleEndian(palette, 1);
        BinaryPrimitives.WriteUInt16LittleEndian(palette[2..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(palette[4..], 256);
        BinaryPrimitives.WriteInt32LittleEndian(palette[12..], paletteSize);
        for (int color = 1; color < 256; color++)
        {
            data[localData + color * 4] = (byte)color;
            data[localData + color * 4 + 3] = 255;
        }
        if (prefixSize != 0)
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(localData + paletteSize), width * height);
        packed.CopyTo(data, localData + paletteSize + prefixSize);
        return data;
    }
}
