using System.Buffers.Binary;
using Ikemen.Core.Sprites;

internal static class TrueColorSpriteChecks
{
    private const string RgbWithTransparentKey =
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAABnRSTlMARgBQAFpeFzwiAAAAFklEQVR4nGPkEpGzsbFh+stgs/M4AwAT0QOty7YKsQAAAABJRU5ErkJggg==";
    private const string InterlacedRgba =
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAYAAAEFsT2yAAAAG0lEQVR4nGP41cTVwBBlI8fAaBOQ4sDAwLAfADOFBKsIWtr1AAAAAElFTkSuQmCC";
    private const string RgbaAllScanlineFilters =
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAAFCAYAAABvsz2cAAAAOElEQVR4nAEtANL/ANYGVQACyEP/AQ+M84FZpxZ/Aj+UZIBZBO3/A+zOehbZEd/YBBE8EeqgpsNpnHoTkSLnO40AAAAASUVORK5CYII=";
    private const string SixteenBitRgba =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABEAYAAABPhRjKAAAAEUlEQVR4nGMQMgmrmLXn3gcADakEOVMAyboAAAAASUVORK5CYII=";
    private const string PackedGrayscale =
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABAQAAAADcWUInAAAAAnRSTlMAAHaTzTgAAAAKSURBVHicY3AAAABCAEEpN/TvAAAAAElFTkSuQmCC";
    private const string IndexedWithPngTransparency =
        "iVBORw0KGgoAAAANSUhEUgAAAAIAAAABAQMAAADO7O3JAAAABlBMVEUMIjhOWnuhvGg+AAAAAnRSTlMqeEcm+B4AAAAKSURBVHicY3AAAABCAEEpN/TvAAAAAElFTkSuQmCC";

    public static void Run()
    {
        CheckRawColor();
        CheckColor(11, 24, 2, 2, RgbWithTransparentKey,
            [10, 20, 30, 255, 0, 0, 0, 0, 7, 20, 90, 255, 255, 23, 90, 255]);
        CheckColor(12, 32, 2, 2, InterlacedRgba,
            [250, 130, 10, 128, 0, 0, 0, 0, 60, 80, 100, 64, 60, 80, 100, 255]);
        // Each row uses a different PNG filter. Transparent source RGB still predicts later rows.
        CheckColor(12, 32, 2, 5, RgbaAllScanlineFilters,
            [0, 0, 0, 0, 2, 200, 67, 255, 15, 140, 243, 129, 0, 0, 0, 0,
             78, 32, 87, 1, 193, 55, 246, 255, 19, 222, 165, 22, 67, 155, 172, 98,
             0, 0, 0, 0, 227, 192, 121, 203]);
        CheckColor(12, 32, 1, 1, SixteenBitRgba, [18, 86, 154, 222]);
        CheckColor(11, 24, 2, 1, PackedGrayscale, [0, 0, 0, 0, 255, 255, 255, 255]);
        // Formats 11/12 expand colors even if their embedded PNG has a palette.
        CheckColor(12, 32, 2, 1, IndexedWithPngTransparency, [12, 34, 56, 42, 78, 90, 123, 120]);

        var indexed = IndexedSpriteArchive.Decode(Archive(10, 8, 2, 1,
            Convert.FromBase64String(IndexedWithPngTransparency)), "synthetic-indexed.sff");
        var sprite = indexed.Find(7, 1)!;
        Require(!sprite.IsTrueColor && sprite.Indices.Span.SequenceEqual(new byte[] { 0, 1 }), "indexed PNG path");
        Require(indexed.Rgba(sprite, 1).SequenceEqual(new byte[] { 0, 0, 0, 0, 75, 85, 95, 123 }),
            "existing index-zero behavior, applying the SFF palette independently of the PNG palette");
        Require(indexed.Rgba(sprite, 1, maskIndexZero: false).SequenceEqual(new byte[] { 14, 22, 31, 255, 75, 85, 95, 255 }),
            "disabling the indexed background mask forces opaque alpha at every palette index");

        byte[] corrupted = Convert.FromBase64String(InterlacedRgba);
        corrupted[^1] ^= 1;
        try
        {
            IndexedSpriteArchive.Decode(Archive(12, 32, 2, 2, corrupted), "corrupt-color.sff");
            throw new Exception("Expected bad PNG chunk CRC to fail");
        }
        catch (InvalidDataException error)
        {
            Require(error.Message.Contains("corrupt-color.sff: sprite 7,1: invalid PNG chunk CRC", StringComparison.Ordinal),
                "bad PNG reports the asset and sprite");
        }
        Console.WriteLine("PASS SFF v2 raw and PNG true color, shared links, and indexed background mask");
    }

    private static void CheckRawColor()
    {
        // An odd-width image with two tightly packed RGB rows and surplus bytes after the last texel.
        byte[] rgb = [12, 34, 56, 78, 90, 123, 45, 67, 89, 255, 1, 2, 9, 8, 7, 21, 43, 65, 33, 44];
        byte[] rgba = [12, 34, 56, 255, 78, 90, 123, 255, 45, 67, 89, 255,
                       255, 1, 2, 255, 9, 8, 7, 255, 21, 43, 65, 255];
        CheckColorSprites(IndexedSpriteArchive.Decode(Archive(0, 24, 3, 2, rgb), "synthetic-rgb.sff"), 3, 2, rgba);
        CheckColorSprites(IndexedSpriteArchive.Decode(Archive(0, 32, 2, 1,
            [12, 34, 56, 42, 78, 90, 123, 0], translated: true), "synthetic-rgba.sff"), 2, 1, [12, 34, 56, 42, 0, 0, 0, 0]);

        CheckColorSprites(IndexedSpriteArchive.Decode(Archive(0, 32, 2, 1,
            [12, 34, 56, 42, 78, 90, 123]), "short-rgba.sff"), 2, 1, [12, 34, 56, 42, 0, 0, 0, 0]);

        byte[] rgbPair = Archive(0, 24, 2, 1, [12, 34, 56, 78, 90, 123]);
        // The file ends before the declared block does, so the original read returns a zeroed block.
        CheckColorSprites(IndexedSpriteArchive.Decode(rgbPair[..^1], "truncated-rgb.sff"),
            2, 1, [0, 0, 0, 255, 0, 0, 0, 255]);
        // A complete declared block with five bytes leaves one complete texel. The next byte
        // in the file sits outside the block and cannot supply the trailing texel's blue channel.
        const int sourcePayloadSizeOffset = 512 + 20;
        BinaryPrimitives.WriteInt32LittleEndian(rgbPair.AsSpan(sourcePayloadSizeOffset), 5);
        CheckColorSprites(IndexedSpriteArchive.Decode(rgbPair, "short-rgb.sff"),
            2, 1, [12, 34, 56, 255, 0, 0, 0, 0]);
    }

    private static void CheckColor(byte format, byte depth, ushort width, ushort height, string png, byte[] rgba)
    {
        // True-color PNGs define the texture dimensions themselves, including for a linked entry.
        var archive = IndexedSpriteArchive.Decode(Archive(format, depth, 9, 5, Convert.FromBase64String(png)), "synthetic-color.sff");
        CheckColorSprites(archive, width, height, rgba);
    }

    private static void CheckColorSprites(IndexedSpriteArchive archive, ushort width, ushort height, byte[] rgba)
    {
        var source = archive.Find(7, 1)!;
        var link = archive.Find(7, 2)!;
        Require(source.IsTrueColor && source.Indices.IsEmpty && (source.Width, source.Height) == (width, height), "dimensions and true-color layout");
        Require(link.IsTrueColor && link.PixelData.Equals(source.PixelData) && (link.Width, link.Height) == (width, height),
            "linked entry uses the same pixels and target dimensions");
        Require((source.AxisX, source.AxisY, link.AxisX, link.AxisY) == (-2, 3, 4, -5), "linked entry keeps its own axis");
        Require(archive.Rgba(source, 1).SequenceEqual(rgba) && archive.Rgba(link, 5).SequenceEqual(rgba),
            "source and link decode straight RGBA with no palette remapping");
    }

    private static byte[] Archive(byte format, byte depth, ushort width, ushort height, byte[] pixels, bool translated = false)
    {
        const int spriteTable = 512, stride = 28, paletteTable = spriteTable + 2 * stride;
        const int localData = paletteTable + 16, paletteSize = 8;
        int prefixSize = format == 0 ? 0 : 4;
        int blockSize = pixels.Length + prefixSize;
        var bytes = new byte[localData + paletteSize + blockSize];
        "ElecbyteSpr\0"u8.CopyTo(bytes);
        bytes[13] = 1;
        bytes[15] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(36), spriteTable);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(40), 2);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(44), paletteTable);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(48), 1);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(52), localData);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(56), translated ? paletteSize : paletteSize + blockSize);
        if (translated)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(60), localData + paletteSize);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(64), blockSize);
        }

        var source = bytes.AsSpan(spriteTable, stride);
        source[0] = 7;
        source[2] = 1;
        BinaryPrimitives.WriteUInt16LittleEndian(source[4..], width);
        BinaryPrimitives.WriteUInt16LittleEndian(source[6..], height);
        BinaryPrimitives.WriteInt16LittleEndian(source[8..], -2);
        BinaryPrimitives.WriteInt16LittleEndian(source[10..], 3);
        source[14] = format;
        source[15] = depth;
        BinaryPrimitives.WriteInt32LittleEndian(source[16..], translated ? 0 : paletteSize);
        BinaryPrimitives.WriteInt32LittleEndian(source[20..], blockSize);
        source[26] = translated ? (byte)1 : (byte)0;
        var link = bytes.AsSpan(spriteTable + stride, stride);
        link[0] = 7;
        link[2] = 2;
        BinaryPrimitives.WriteInt16LittleEndian(link[8..], 4);
        BinaryPrimitives.WriteInt16LittleEndian(link[10..], -5);

        var palette = bytes.AsSpan(paletteTable, 16);
        palette[0] = palette[2] = 1;
        palette[4] = 2;
        BinaryPrimitives.WriteInt32LittleEndian(palette[12..], paletteSize);
        new byte[] { 14, 22, 31, 54, 75, 85, 95, 123 }.CopyTo(bytes, localData);
        if (prefixSize != 0)
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(localData + paletteSize), width * height);
        pixels.CopyTo(bytes, localData + paletteSize + prefixSize);
        return bytes;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
