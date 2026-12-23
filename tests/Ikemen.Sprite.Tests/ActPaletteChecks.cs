using System.Buffers.Binary;
using Ikemen.Core.Sprites;

internal static class ActPaletteChecks
{
    public static void Run()
    {
        var partial = ActPalette.Decode([11, 12, 13, 21, 22, 23, 51, 52]);
        Require(partial.Length == 1024 && partial.AsSpan(0, 1016).IndexOfAnyExcept((byte)0) < 0,
            "Only complete RGB triplets produce colors");
        Require(partial.AsSpan(1016).SequenceEqual(new byte[] { 21, 22, 23, 255, 11, 12, 13, 255 }),
            "Short ACT data begins at index 255 and decodes RGB in reverse order");
        Require(ActPalette.Decode([]).AsSpan().IndexOfAnyExcept((byte)0) < 0, "Empty ACT remains fully transparent");

        byte[] act = new byte[772];
        new byte[] { 12, 34, 56 }.CopyTo(act, 0);
        new byte[] { 29, 32, 38, 90, 80, 70, 1, 2, 3, 4 }.CopyTo(act, 762);
        var colors = ActPalette.Decode(act);
        Require(colors.AsSpan(0, 8).SequenceEqual(new byte[] { 90, 80, 70, 0, 29, 32, 38, 255 }),
            "Index zero keeps RGB and is transparent; footer bytes are outside the ACT colors");

        var archive = IndexedSpriteArchive.Decode(Archive(), "controlled-act.sff");
        var baseSprite = archive.Find(4, 0)!;
        var otherSprite = archive.Find(4, 1)!;
        var oldSlotSprite = archive.Find(4, 2)!;
        Require(archive.SelectablePalettes.SequenceEqual([1, 2]), "Embedded palette keys are selectable");
        Require(HasColors(archive, baseSprite, 2, [76, 77, 78, 255, 91, 92, 93, 255]),
            "Slot two originally maps to a nonsequential physical index");
        Require(HasColors(archive, otherSprite, 2, [66, 67, 68, 255, 81, 82, 83, 255]),
            "The initial second physical palette belongs to an independent sprite");

        Require(!archive.TryApplyCharacterPalette(0, act) && !archive.TryApplyCharacterPalette(ushort.MaxValue + 1, act),
            "Slots outside the one-based SFF identifier range are rejected");
        Require(archive.TryApplyCharacterPalette(2, act), "Apply ACT to an existing logical key");
        Require(HasColors(archive, baseSprite, 2, [29, 32, 38, 255, 12, 34, 56, 255]),
            "Selected slot uses its new ACT palette");
        Require(HasColors(archive, otherSprite, 1, [29, 32, 38, 255, 12, 34, 56, 255]),
            "The preload operation writes physical source slot N minus one");
        Require(HasColors(archive, oldSlotSprite, 2, [76, 77, 78, 255, 91, 92, 93, 255]),
            "An indexed sprite referencing the old physical slot retains that palette");
        Require(archive.Rgba(baseSprite, 2).AsSpan(0, 4).IndexOfAnyExcept((byte)0) < 0 &&
            archive.Rgba(baseSprite, 2, maskIndexZero: false).AsSpan(0, 4).SequenceEqual(new byte[] { 90, 80, 70, 255 }),
            "Masking zero and forcing opaque palette entries respect the current drawing mode");

        Require(archive.TryApplyCharacterPalette(8, [4, 5, 6]), "Sparse ACT slot extends the palette sources");
        Require(archive.SelectablePalettes.SequenceEqual([1, 2, 8]) &&
            HasColors(archive, baseSprite, 8, [0, 0, 0, 0, 4, 5, 6, 255]),
            "Sparse palettes participate in selection without exposing holes");
        Require(archive.TryApplyCharacterPalette(8, [7, 8, 9]) &&
            HasColors(archive, baseSprite, 8, [0, 0, 0, 0, 7, 8, 9, 255]),
            "Reapplying an ACT replaces the same logical key and physical source");
        Console.WriteLine("PASS ACT RGB reversal, partial colors, alpha and SFF palette source/slot override");
    }

    private static bool HasColors(IndexedSpriteArchive archive, IndexedSprite sprite, int slot, ReadOnlySpan<byte> colors) =>
        archive.Rgba(sprite, slot).AsSpan(4).SequenceEqual(colors);

    internal static byte[] Archive()
    {
        const int count = 3, spriteTable = 512, paletteTable = spriteTable + count * 28;
        const int dataStart = paletteTable + count * 16, paletteSize = 1024, pixelData = count * paletteSize;
        var data = new byte[dataStart + pixelData + count * 3];
        "ElecbyteSpr\0"u8.CopyTo(data);
        data[13] = 1;
        data[15] = 2;
        WriteInt(36, spriteTable);
        WriteInt(40, count);
        WriteInt(44, paletteTable);
        WriteInt(48, count);
        WriteInt(52, dataStart);
        for (int i = 0; i < count; i++)
        {
            int entry = spriteTable + i * 28;
            data[entry] = 4;
            data[entry + 2] = (byte)i;
            data[entry + 4] = 3;
            data[entry + 6] = 1;
            data[entry + 15] = 8;
            WriteInt(entry + 16, pixelData + i * 3);
            WriteInt(entry + 20, 3);
            data[entry + 24] = (byte)i;
            new byte[] { 0, 1, 255 }.CopyTo(data, dataStart + pixelData + i * 3);

            int palette = paletteTable + i * 16;
            data[palette] = i == 1 ? (byte)2 : (byte)1;
            data[palette + 2] = i == 2 ? (byte)2 : (byte)1;
            BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(palette + 4), 256);
            WriteInt(palette + 8, i * paletteSize);
            WriteInt(palette + 12, paletteSize);
            byte channel = (byte)(56 + 10 * i);
            new byte[] { channel, (byte)(channel + 1), (byte)(channel + 2), 255 }
                .CopyTo(data, dataStart + i * paletteSize + 4);
            new byte[] { (byte)(channel + 15), (byte)(channel + 16), (byte)(channel + 17), 255 }
                .CopyTo(data, dataStart + (i + 1) * paletteSize - 4);
        }
        return data;

        void WriteInt(int position, int value) => BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(position), value);
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
