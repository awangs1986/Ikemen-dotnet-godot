// Ikemen GO v1.0.0 char.go remapPal and forceRemapPal. See ../THIRD-PARTY-NOTICES.txt.
using System.Linq;

namespace Ikemen.Core.Sprites;

public sealed partial class IndexedSpriteArchive
{
    internal int SelectPaletteNumber(int requested) => EmbeddedPaletteSlots.Contains(requested)
        ? requested : EmbeddedPaletteSlots.DefaultIfEmpty(1).Min();

    internal (int Group, int Number) FindRenderedPaletteKey(int index)
    {
        foreach (var (key, slot) in paletteKeys)
            if (slot == index) return key;
        return default;
    }

    internal SpritePaletteMap InitialBattleRemap(int requested)
    {
        // System.resetRound automatically remaps SFFv1. SFFv2 starts with the
        // authored palette and can change it through the character's state controllers.
        return Version == 1
            ? RemapPalette(SpritePaletteMap.Native, (1, 1), (1, SelectPaletteNumber(requested))) ?? SpritePaletteMap.Native
            : SpritePaletteMap.Native;
    }

    // stage.go BT_RemapPal writes one physical SFF index. Character palette
    // overrides (ACT slots, depth checks, duplicates and wildcard) do not apply.
    internal SpritePaletteMap? RemapStagePalette(SpritePaletteMap? current, (int Group, int Number) source,
        (int Group, int Number) destination)
    {
        if (source.Group < 0 || source.Number < 0 || destination.Number < 0) return current;
        int from = FindSpritePalette(source);
        if (from < 0) return current;
        int to = destination.Group < 0 ? from : FindSpritePalette(destination);
        var initial = current ?? SpritePaletteMap.Native;
        if (to < 0 || initial.Resolve(from) == to) return current;

        // Resolve only the source. Looking the destination up in the current
        // mapping would accidentally chain independent remaps.
        var indices = Enumerable.Range(0, palettes.Count).Select(initial.Resolve).ToArray();
        indices[from] = to;
        return new(indices);
    }

    internal SpritePaletteMap? RemapPalette(SpritePaletteMap? current, (int Group, int Number) source,
        (int Group, int Number) destination)
    {
        if (source.Group == -1 && destination.Group == -1) return BuildNativeRemap();
        if (destination.Group == -1) destination = source;
        int target = FindSpritePalette(destination);
        if (target < 0) return current;

        int depth = palettes[target].Length;
        if (source.Group == -1)
        {
            var forced = Enumerable.Range(0, palettes.Count).Select(index =>
                palettes[index].Length == depth ? target : index).ToArray();
            return new(forced);
        }

        int original = FindSpritePalette(source);
        if (original < 0 || palettes[original].Length != depth) return current;

        var initial = current ?? BuildNativeRemap();
        var indices = Enumerable.Range(0, palettes.Count).Select(initial.Resolve).ToArray();
        indices[original] = target;
        if (duplicatePaletteIndices.TryGetValue(original, out var duplicates))
            foreach (int duplicate in duplicates) indices[duplicate] = target;
        if (Version == 1 && source is (1, 1))
        {
            MapSprite(Find(0, 0));
            MapSprite(Find(9000, 0));
        }
        return new(indices);

        void MapSprite(IndexedSprite? sprite)
        {
            if (sprite is not null && (uint)sprite.PaletteIndex < indices.Length)
                indices[sprite.PaletteIndex] = target;
        }
    }

    internal SpritePaletteMap? RemapBorrowedBaseSprites(SpritePaletteMap? current, int drawnPalette)
    {
        // A foreign animation binds the sprite owner's palette list. Map its
        // base character and portrait sprites to the owner’s currently drawn palette.
        if (!paletteKeys.ContainsValue(drawnPalette) || (uint)drawnPalette >= palettes.Count) return current;
        var initial = current ?? BuildNativeRemap();
        var indices = Enumerable.Range(0, palettes.Count).Select(initial.Resolve).ToArray();
        RemapBaseSprite(0);
        RemapBaseSprite(9000);
        return new(indices);

        void RemapBaseSprite(int group)
        {
            if (Find(group, 0) is { IsTrueColor: false } sprite && (uint)sprite.PaletteIndex < indices.Length)
                indices[sprite.PaletteIndex] = drawnPalette;
        }
    }

    private SpritePaletteMap BuildNativeRemap()
    {
        // SFFv1 keeps its physical base palette. With no ACT for slot 1 the
        // first successful ACT is nevertheless the base lookup's default.
        if (Version == 1 && combatPaletteSlots is { Length: > 0 } slots && slots[0] != 1)
            return new([paletteKeys[(1, slots[0])]]);
        return SpritePaletteMap.Native;
    }

    private int FindSpritePalette((int Group, int Number) key)
    {
        if (key.Group < 0 || key.Number < 0) return -1;
        var normalized = (unchecked((ushort)key.Group), unchecked((ushort)key.Number));
        if (FindPalette(normalized.Item1, normalized.Item2) is { Index: var index }) return index;
        return Version == 1 && normalized is (1, 1) && combatPaletteSlots is { Length: > 0 } ? 0 : -1;
    }
}
