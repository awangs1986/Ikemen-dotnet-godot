// Ikemen GO v1.0.0 char.go Char.loadPalettes, image.go preloadSff and script.go animSetColorPalette.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using Ikemen.Core.Content;

namespace Ikemen.Core.Sprites;

public sealed partial class IndexedSpriteArchive
{
    private int lastBasePaletteHeader = -1;
    private readonly HashSet<int> combatRemapSources = new();
    private int[]? combatPaletteSlots;
    private PreviewPalettes? previewPalettes;

    /// <summary>Loads an archive with the imported character's external palettes for battle presentation.</summary>
    public static IndexedSpriteArchive LoadCharacter(string root, CharacterPackage package) =>
        WithCharacterPalettes(root, package, Load(root, package));

    internal static IndexedSpriteArchive WithCharacterPalettes(string root, CharacterPackage package, IndexedSpriteArchive rawArchive)
    {
        var files = package.Dependencies.Where(dependency => dependency.Kind == CharacterResourceKind.Palette).ToArray();
        if (files.Length == 0) return rawArchive;
        var archive = new IndexedSpriteArchive(rawArchive);

        if (archive.Version == 1)
        {
            RememberSource(0);
            RememberSource(archive.Find(0, 0)?.PaletteIndex ?? -1);
            RememberSource(archive.Find(9000, 0)?.PaletteIndex ?? -1);
        }
        else if (archive.paletteKeys.TryGetValue((1, 1), out int source))
        {
            RememberSource(source);
            // SFFv2 linked entries share a palette even when their sprite headers refer to different indices.
            for (int i = 0; i < archive.palettes.Count; i++)
                if (source != i && (uint)source < archive.palettes.Count && ReferenceEquals(archive.palettes[i], archive.palettes[source]))
                    RememberSource(i);
        }
        foreach (var file in files)
        {
            int slot = CharacterPaletteFiles.Slot(file.Key);
            if (slot == 0) continue;
            byte[] data = DesktopMotifFile.Read(root, file.Path);
            if (!Convert.ToHexString(SHA256.HashData(data)).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"{file.Path} changed after the character package was imported.");
            var key = (1, slot);
            int target = archive.Version == 2 && archive.paletteKeys.TryGetValue(key, out int embedded)
                && (uint)embedded < archive.palettes.Count ? embedded : archive.palettes.Count;
            var rgba = ActPalette.Decode(data);
            if (target == archive.palettes.Count) archive.palettes.Add(rgba);
            else archive.palettes[target] = rgba;
            archive.paletteKeys[key] = target;
            archive.paletteColorCounts[key] = rgba.Length / 4;
        }
        archive.combatPaletteSlots = archive.EmbeddedPaletteSlots.Order().Distinct().ToArray();
        return archive;

        void RememberSource(int index)
        {
            if ((uint)index < archive.palettes.Count) archive.combatRemapSources.Add(index);
        }
    }

    internal IndexedSpriteArchive CreateCharacterPreview(IEnumerable<(int Slot, byte[] Data)> external)
    {
        var preview = new IndexedSpriteArchive(this);
        foreach (var (slot, data) in external) preview.TryApplyCharacterPalette(slot, data);

        var colorSources = new HashSet<int>();
        if (Version == 1 && palettes.Count > 0)
        {
            for (int i = 0; i < palettes.Count; i++)
                if (palettes[i].AsSpan().SequenceEqual(palettes[0])) colorSources.Add(i);
        }
        else if (lastBasePaletteHeader >= 0)
        {
            colorSources.Add(lastBasePaletteHeader);
        }

        // The original preloaded portrait keeps a private native palette for independently colored sprites.
        // Keep those palette sources separate from the ACT-overwritten source indices in the preview.
        preview.previewPalettes = new(preview.palettes.Count, palettes.Count, colorSources);
        preview.palettes.AddRange(palettes);
        return preview;
    }

    private IndexedSpriteArchive(IndexedSpriteArchive source) : this(source.Source)
    {
        Version = source.Version;
        lastBasePaletteHeader = source.lastBasePaletteHeader;
        sprites = source.sprites; // Sprite definitions and decoded pixels are immutable after loading.
        palettes.AddRange(source.palettes);
        foreach (var (key, index) in source.paletteKeys) paletteKeys.Add(key, index);
        foreach (var (key, size) in source.paletteColorCounts) paletteColorCounts.Add(key, size);
    }

    private int PreviewPaletteFor(IndexedSprite sprite, int slot, PreviewPalettes preview)
    {
        if (preview.NativeCount == 0) return 0;
        int native = (uint)sprite.PaletteIndex < preview.NativeCount ? sprite.PaletteIndex : 0;
        return slot > 0 && preview.ColorSources.Contains(native)
            ? paletteKeys.GetValueOrDefault((1, slot))
            : preview.NativeStart + native;
    }

    private sealed record PreviewPalettes(int NativeStart, int NativeCount, HashSet<int> ColorSources);
}
