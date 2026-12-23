// Ikemen GO v1.0.0 image.go readActPalette and Sff.loadActPalettes.
// See THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.Sprites;

public static class ActPalette
{
    private const int ColorCount = 256;
    private const int BytesPerColor = 3;

    /// <summary>Decodes complete ACT RGB triplets into 256 indexed RGBA colors.</summary>
    /// <remarks>Ikemen reads the first 768 bytes and starts filling at index 255. Unwritten colors are transparent.</remarks>
    public static byte[] Decode(ReadOnlySpan<byte> data)
    {
        var rgba = new byte[ColorCount * 4];
        int count = Math.Min(ColorCount, data.Length / BytesPerColor);
        for (int i = 0; i < count; i++)
        {
            int index = ColorCount - 1 - i;
            int dest = index * 4;
            data.Slice(i * BytesPerColor, BytesPerColor).CopyTo(rgba.AsSpan(dest));
            if (index != 0) rgba[dest + 3] = byte.MaxValue;
        }
        return rgba;
    }
}

public sealed partial class IndexedSpriteArchive
{
    /// <summary>Attaches an external character ACT using the Screenpack preload palette mapping.</summary>
    /// <remarks>
    /// Call before creating cached textures. The caller resolves the ACT path and applies the configured slot limit.
    /// Like the original preload path, slot N replaces physical source N minus one and maps the selectable key (1, N).
    /// </remarks>
    public bool TryApplyCharacterPalette(int slot, ReadOnlySpan<byte> data)
    {
        if (slot is < 1 or > ushort.MaxValue) return false;
        int target = slot - 1;
        var rgba = ActPalette.Decode(data);
        while (palettes.Count <= target) palettes.Add(Array.Empty<byte>());
        palettes[target] = rgba;
        paletteKeys[(1, slot)] = target;
        paletteColorCounts[(1, slot)] = rgba.Length / 4;
        return true;
    }
}
