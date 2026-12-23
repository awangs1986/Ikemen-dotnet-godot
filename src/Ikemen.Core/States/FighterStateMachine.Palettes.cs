using System.Collections.Generic;
using Ikemen.Core.Animation;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    // char.go drawPal uses anim.spr, not SpriteVar's preview of the next AIR
    // element or the hit-pause drawing backup. Latch the resolved sprite key on
    // UpdateSprite; unlike the key, the actor's palette map is read live.
    private SpriteNumber? sampledSprite;

    private void SampleDrawSprite()
    {
        if (Animation is not { } cursor || cursor.Presented.Element is not { Duration: not 0 } element)
            return; // An instantaneous element does not replace the last sprite.
        var original = new SpriteNumber(element.Group, element.Number);
        sampledSprite = spriteRemaps is null ? original
            : SpriteNumberRemaps.Apply(spriteRemaps, cursor.Presented)?.SpriteRemap ?? original;
    }

    internal int ReadDrawPalette(bool group)
    {
        if (sampledSprite is not { } key || key.Group == -1 || key.Number == -1 ||
            program.PaletteArchive is not { } ownArchive) return 0;
        var sprites = animationUsesFightFx ? fightVisuals?.Sprites : spriteOwner.program.PaletteArchive?.Value;
        if (sprites?.Find(unchecked((ushort)key.Group), unchecked((ushort)key.Number)) is not { } sprite)
            return 0;
        int source = PaletteRemap?.Resolve(sprite.PaletteIndex) ?? sprite.PaletteIndex;
        var palette = ownArchive.Value.FindRenderedPaletteKey(source);
        return group ? palette.Group : palette.Number;
    }

    private int? selectedPalette;
    private SpritePaletteMap? spriteArchivePalette;
    internal SpritePaletteMap? PresentedSpritePaletteRemap =>
        PaletteRemap is { Indices.Count: > 0 } applied ? applied :
            PresentedSpriteOwner.spriteArchivePalette ?? PaletteRemap;

    private void SelectBorrowedSpritePalette()
    {
        if (program.PaletteArchive is not { } ownArchive ||
            spriteOwner.program.PaletteArchive is not { } currentArchive ||
            SpriteNumberRemaps.Apply(spriteRemaps, Animation?.Presented)?.GetSpriteElement() is not { IsBlankSprite: false } element ||
            currentArchive.Value.Find(unchecked((ushort)element.Group), unchecked((ushort)element.Number)) is not { IsTrueColor: false } sprite)
            return;
        int index = PaletteRemap?.Resolve(sprite.PaletteIndex) ?? sprite.PaletteIndex;
        spriteArchivePalette = ownArchive.Value.RemapBorrowedBaseSprites(spriteArchivePalette, index);
    }
    internal int RequestedPalette { private get; set; } = 1;
    internal int PaletteNumber => selectedPalette ??= program.PaletteArchive?.Value.SelectPaletteNumber(RequestedPalette) ?? 1;
    internal SpritePaletteMap? PaletteRemap
    {
        get => PaletteOwner.paletteRemap;
        set => PaletteOwner.paletteRemap = value;
    }

    private FighterStateMachine PaletteOwner => ownsPalette || parent is null ? this : parent.PaletteOwner;

    internal void InitializeBattlePalette(int requested)
    {
        RequestedPalette = requested;
        if (RoundsExisted == 0 && program.PaletteArchive is { } palettes)
            PaletteRemap = palettes.Value.InitialBattleRemap(requested);
    }

    // Both ProjVar and ExplodVar read slot zero of the owner's mapping,
    // not the current AIR element's sprite or an inferred default palette.
    private CnsValue ReadEffectDrawPalette(string field, SpritePaletteMap? mapping)
    {
        var palette = mapping is { Indices.Count: > 0 } && program.PaletteArchive is { } archive
            ? archive.Value.FindRenderedPaletteKey(mapping.Indices[0]) : (Group: 0, Number: 0);
        return new(field == "drawpal.group" ? palette.Group : palette.Number);
    }

    private void ApplyPaletteRemap(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target || target.program.PaletteArchive is not { } palettes)
            return;
        int Read(string field, int fallback) => parameters.TryGetValue(field, out var value) ? value(this).Integer : fallback;
        var source = (Read("source", -1), Read("source.number", 0));
        var destination = (Read("dest", -1), Read("dest.number", 0));
        target.PaletteRemap = palettes.Value.RemapPalette(target.PaletteRemap, source, destination);
    }
}
