// Ported from Ikemen GO v1.0.0 src/image.go: loadSff, ReadPalette and Sprite.read.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Ikemen.Core.Content;

namespace Ikemen.Core.Sprites;

public sealed record IndexedSprite(int Group, int Number, int AxisX, int AxisY, int Width, int Height,
    int PaletteIndex, ReadOnlyMemory<byte> Indices)
{
    /// <summary>Straight RGBA8 pixels for a true-color sprite, independent of the character palette.</summary>
    public ReadOnlyMemory<byte> TrueColorRgba { get; init; }
    public bool IsTrueColor => !TrueColorRgba.IsEmpty;
    internal int ColorDepth { get; init; }

    /// <summary>The decoded pixels, shared by linked entries. Use Rgba to obtain display colors.</summary>
    public ReadOnlyMemory<byte> PixelData => IsTrueColor ? TrueColorRgba : Indices;
}

public sealed partial class IndexedSpriteArchive
{
    private readonly Dictionary<(int, int), IndexedSprite> sprites = new();
    private readonly List<byte[]> palettes = new();
    private readonly Dictionary<(int, int), int> paletteKeys = new();
    private readonly Dictionary<(int, int), int> paletteColorCounts = new();
    private readonly Dictionary<int, List<int>> duplicatePaletteIndices = new();
    internal int Version { get; private set; }
    internal int PaletteCount => palettes.Count;
    public string Source { get; }
    public IReadOnlyCollection<IndexedSprite> Sprites => sprites.Values;
    internal IEnumerable<int> EmbeddedPaletteSlots => paletteKeys.Keys.Where(k => k is (1, > 0)).Select(k => k.Item2);
    public IEnumerable<int> SelectablePalettes => combatPaletteSlots is { } combatSlots
        ? combatSlots : paletteKeys.Keys.Where(k => k.Item1 == 1).Select(k => k.Item2).Append(1).Distinct().Order();

    private IndexedSpriteArchive(string source) => Source = source;

    internal static bool IsVersion201(ReadOnlySpan<byte> data) =>
        data.Length >= 16 && data[..12].SequenceEqual("ElecbyteSpr\0"u8) && data[15] == 2 && data[13] == 1;

    public static IndexedSpriteArchive Load(string root, CharacterPackage package)
    {
        var resource = package.Dependencies.FirstOrDefault(d => d.Kind == CharacterResourceKind.Sprites)
            ?? throw new InvalidDataException($"{package.Definition}: no SFF reference");
        byte[] bytes = CharacterFileSearch.ReadContent(root, resource.Path);
        if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(resource.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"{resource.Path} changed after the character package was imported.");
        return Decode(bytes, resource.Path, selected: null, character: true);
    }

    public static IndexedSpriteArchive Decode(byte[] data, string source) => Decode(data, source, selected: null);

    internal static IndexedSpriteArchive Decode(byte[] data, string source, IReadOnlySet<(int, int)>? selected,
        bool character = false)
    {
        var archive = new IndexedSpriteArchive(source);
        try
        {
            if (!Block(data, 0, 12).SequenceEqual("ElecbyteSpr\0"u8)) throw new InvalidDataException("invalid SFF signature");
            archive.Version = Block(data, 12, 4)[3];
            switch (archive.Version)
            {
                case 1: archive.ReadV1(data, selected, character); break;
                case 2: archive.ReadV2(data, selected); break;
                default: throw new InvalidDataException($"unsupported SFF version {data[15]}");
            }
        }
        catch (Exception error) when (error is InvalidDataException or IOException or OverflowException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException($"{source}: {error.Message}", error);
        }
        return archive;
    }

    public IndexedSprite? Find(int group, int number) =>
        group == ushort.MaxValue ? null : sprites.GetValueOrDefault((group, number));

    public int PaletteFor(IndexedSprite sprite, int slot, SpritePaletteMap? remap)
    {
        if (remap is null) return PaletteFor(sprite, slot);
        if (sprite.IsTrueColor) return 0;
        int source = (uint)sprite.PaletteIndex < palettes.Count ? sprite.PaletteIndex : 0;
        return remap.Resolve(source);
    }

    public int PaletteFor(IndexedSprite sprite, int slot)
    {
        if (sprite.IsTrueColor) return 0;
        if (previewPalettes is { } preview) return PreviewPaletteFor(sprite, slot, preview);
        int index = sprite.PaletteIndex >= palettes.Count ? 0 : sprite.PaletteIndex;
        if (combatPaletteSlots is { Length: > 0 } combatSlots)
        {
            if (!combatRemapSources.Contains(index)) return index;
            int selected = Array.BinarySearch(combatSlots, slot) >= 0 ? slot : combatSlots[0];
            int target = paletteKeys[(1, selected)];
            return palettes[index].Length == palettes[target].Length ? target : index;
        }
        // A caller selecting palette zero draws the authored palette, even if the SFF contains a (1,0) key.
        if (index == 0 && slot > 0) index = paletteKeys.GetValueOrDefault((1, slot));
        return index >= 0 && index < palettes.Count ? index : 0;
    }

    internal (int Index, int Colors)? FindPalette(int group, int number) =>
        paletteKeys.TryGetValue((group, number), out int index) && index < palettes.Count
            ? (index, paletteColorCounts.GetValueOrDefault((group, number))) : null;

    public byte[] Rgba(IndexedSprite sprite, int paletteSlot) => Rgba(sprite, paletteSlot, maskIndexZero: true);

    /// <summary>Decode display colors. Indexed backgrounds with mask disabled use an opaque palette.</summary>
    public byte[] Rgba(IndexedSprite sprite, int paletteSlot, bool maskIndexZero) =>
        Rgba(sprite, paletteSlot, maskIndexZero, null);

    public byte[] Rgba(IndexedSprite sprite, int paletteSlot, bool maskIndexZero, SpritePaletteMap? remap) =>
        DecodePalette(sprite, PaletteFor(sprite, paletteSlot, remap), maskIndexZero, opaque: !maskIndexZero);

    public byte[] Rgba(IndexedSprite sprite, int paletteSlot, SpritePaletteMap? remap) =>
        DecodePalette(sprite, PaletteFor(sprite, paletteSlot, remap), hideIndexZero: true, opaque: false);

    internal byte[] DecodeFontGlyph(IndexedSprite sprite, int paletteIndex) =>
        DecodePalette(sprite, paletteIndex, hideIndexZero: false, opaque: false);

    private byte[] DecodePalette(IndexedSprite sprite, int paletteIndex, bool hideIndexZero, bool opaque)
    {
        if (sprite.IsTrueColor) return sprite.TrueColorRgba.ToArray();
        // When a compressed indexed texture reports a true-color depth, Ikemen
        // retains the index payload but supplies no global palette for that sprite.
        if (sprite.ColorDepth > 8) return new byte[checked(sprite.Indices.Length * 4)];
        var palette = (uint)paletteIndex < palettes.Count ? palettes[paletteIndex] : Array.Empty<byte>();
        return DecodeIndexedColors(sprite.Indices.Span, palette, hideIndexZero, opaque);
    }

    internal static byte[] DecodeIndexedColors(ReadOnlySpan<byte> pixels, ReadOnlySpan<byte> palette,
        bool hideIndexZero = false, bool opaque = false)
    {
        var colors = new byte[checked(pixels.Length * 4)];
        for (int i = 0; i < pixels.Length; i++)
        {
            int color = pixels[i] * 4;
            if (hideIndexZero && pixels[i] == 0) continue;
            if (color < palette.Length)
                palette.Slice(color, 4).CopyTo(colors.AsSpan(i * 4));
            if (opaque) colors[i * 4 + 3] = byte.MaxValue;
        }
        return colors;
    }

    private static ReadOnlySpan<byte> Block(byte[] data, int start, int length)
    {
        if ((uint)start > data.Length || (uint)length > data.Length - start)
            throw new InvalidDataException($"incomplete SFF data at offset {start} (length {length})");
        return data.AsSpan(start, length);
    }

    private static int U16(byte[] data, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(Block(data, offset, 2));
    private static int I16(byte[] data, int offset) => BinaryPrimitives.ReadInt16LittleEndian(Block(data, offset, 2));
    private static int U32(byte[] data, int offset) => checked((int)BinaryPrimitives.ReadUInt32LittleEndian(Block(data, offset, 4)));

    private static bool[] SelectSpriteRecords(int count, IReadOnlySet<(int, int)> selected,
        Func<int, ((int, int) Key, int Link)> describe)
    {
        var remaining = new HashSet<(int, int)>(selected);
        var needed = new bool[count];
        var links = new int[count];
        for (int index = 0; index < count; index++)
        {
            var (key, link) = describe(index);
            // The archive exposes the first declaration of each group and image number.
            needed[index] = remaining.Remove(key);
            links[index] = link;
        }
        // Linked records copy pixels from an earlier record, which can itself be linked.
        for (int index = count - 1; index >= 0; index--)
            if (needed[index] && links[index] >= 0 && links[index] < index)
                needed[links[index]] = true;
        return needed;
    }

    private void ReadV1(byte[] data, IReadOnlySet<(int, int)>? selected, bool character)
    {
        int count = U32(data, 20), header = U32(data, 24);
        if (selected is not null && count > data.Length / 32)
            throw new InvalidDataException("incomplete SFF v1 sprite headers");
        int scan = header;
        var needed = selected is null ? null : SelectSpriteRecords(count, selected, _ =>
        {
            Block(data, scan, 32);
            var key = (U16(data, scan + 12), U16(data, scan + 14));
            int link = U32(data, scan + 4) == 0 ? U16(data, scan + 16) : -1;
            scan = U32(data, scan);
            return (key, link);
        });
        var order = new List<IndexedSprite>();
        IndexedSprite? previous = null;
        for (int i = 0; i < count; i++)
        {
            Block(data, header, 32);
            int next = U32(data, header), size = U32(data, header + 4);
            int group = U16(data, header + 12), number = U16(data, header + 14);
            int x = I16(data, header + 8), y = I16(data, header + 10);
            IndexedSprite sprite;
            try
            {
                if (size == 0)
                {
                    int index = U16(data, header + 16);
                    var linked = index < i ? order[index] : null;
                    sprite = new(group, number, x, y, linked?.Width ?? 0, linked?.Height ?? 0,
                        linked?.PaletteIndex ?? 0, linked?.Indices ?? ReadOnlyMemory<byte>.Empty);
                }
                else
                {
                    int pcx = checked(header + 32), start = checked(pcx + 128);
                    Block(data, pcx, 128);
                    if (data[pcx + 3] != 8) throw new InvalidDataException("expected an 8-bit PCX");
                    int width = U16(data, pcx + 8) - U16(data, pcx + 4) + 1;
                    int height = U16(data, pcx + 10) - U16(data, pcx + 6) + 1;
                    int end = next > pcx ? next : checked(pcx + size);
                    Block(data, pcx, end - pcx);
                    // Stage, motif and font archives always delimit regular PCX data
                    // by the palette marker. Only the first decoded character sprite
                    // (and key 0,0) retains the original legacy layout.
                    bool legacyCharacterSprite = character && (previous is null || (group == 0 && number == 0));
                    bool shared = data[header + 18] != 0 && previous is not null;
                    int endPixels = end, paletteStart = end - 768;
                    if (!legacyCharacterSprite && !shared)
                    {
                        int marker = end - 769;
                        for (int k = marker; k >= start; k--)
                            if (data[k] == 12) { marker = k; break; }
                        endPixels = marker;
                        paletteStart = marker + 1;
                    }
                    int pal = shared ? previous!.PaletteIndex : palettes.Count;
                    if (!shared)
                    {
                        var triplets = Block(data, paletteStart, 768);
                        var rgba = new byte[1024];
                        for (int k = 0; k < 256; k++)
                        {
                            triplets.Slice(k * 3, 3).CopyTo(rgba.AsSpan(k * 4));
                            rgba[k * 4 + 3] = (byte)(k == 0 ? 0 : 255);
                        }
                        palettes.Add(rgba);
                    }
                    // Unselected records still establish palettes inherited by later sprites.
                    var pixels = needed is null || needed[i]
                        ? DecodePcx(Block(data, start, Math.Max(0, endPixels - start)),
                            width, height, data[pcx + 2] == 1 ? U16(data, pcx + 66) : 0)
                        : ReadOnlyMemory<byte>.Empty;
                    sprite = new(group, number, x, y, width, height, pal, pixels);
                    previous = sprite;
                }
            }
            catch (Exception error) when (error is InvalidDataException or IOException or OverflowException)
            {
                throw new InvalidDataException($"sprite {group},{number}: {error.Message}", error);
            }
            order.Add(sprite);
            if (selected is null || needed![i] && selected.Contains((group, number)))
                sprites.TryAdd((group, number), sprite);
            header = next;
        }
    }

    internal static byte[] DecodePcx(ReadOnlySpan<byte> input, int width, int height, int stride)
    {
        int size = checked(width * height);
        if (width <= 0 || height <= 0) throw new InvalidDataException("invalid PCX dimensions");
        if (input.IsEmpty) return Array.Empty<byte>();
        if (stride <= 0) return input.Length == size ? input.ToArray() : Array.Empty<byte>();
        var result = new byte[size];
        int src = 0, dst = 0, column = 0;
        while (dst < size)
        {
            if (src == input.Length - 1 && input[src] == 0xc0)
                throw new InvalidDataException("PCX run cannot supply another pixel");
            byte value = (byte)NextByte(input, ref src);
            int run = 1;
            if (value >= 0xc0)
            {
                run = value & 63;
                value = (byte)NextByte(input, ref src);
            }
            for (int k = 0; k < run; k++)
            {
                if (column < width && dst < size) result[dst++] = value;
                if (++column == stride) { column = 0; break; }
            }
        }
        return result;
    }
}
