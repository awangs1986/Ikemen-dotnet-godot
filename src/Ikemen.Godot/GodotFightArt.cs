using System;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Animation;
using Ikemen.Core.States;
using Ikemen.Core.Sprites;
using BlendMode = Godot.CanvasItemMaterial.BlendModeEnum;

namespace Ikemen.Godot;

internal sealed class GodotFightArt
{
    private readonly Control clip = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Control canvas = new()
    {
        MouseFilter = Control.MouseFilterEnum.Ignore,
        TextureFilter = CanvasItem.TextureFilterEnum.Nearest
    };
    private static readonly FighterPaletteEffect NeutralPalette = new(default, new(256, 256, 256), 1, 0, false);
    private GodotScreenpackSprite sprites;
    private readonly bool filterTrueColor;
    private GodotFighterPaletteEffect? palette, destinationPalette;
    private Control? destinationCanvas;
    private ScreenpackSpriteStyle? style;
    private Vector2 anchor;
    private float scale, shear, shearAxisScale;
    private int tick, paletteSlot;
    private SpritePaletteMap? paletteRemap;
    private bool premultiplied, transformAir, trueColor;

    internal GodotFightArt(Node host, GodotScreenpackSprite sprites, bool filterTrueColor = false)
    {
        this.sprites = sprites;
        this.filterTrueColor = filterTrueColor;
        host.AddChild(clip);
        clip.AddChild(canvas);
        canvas.Draw += () => Draw(canvas, premultiplied);
        canvas.TreeExiting += () =>
        {
            palette?.Dispose();
            destinationPalette?.Dispose();
        };
    }

    internal void Hide() => clip.Hide();

    internal void SetSpriteSource(GodotScreenpackSprite source) => sprites = source;

    internal void Show(FightLifeBarArt? art, FightScreenViewport viewport, Vector2 position, Rect2 window,
        int animationTick, Vector2 fill, Color tint, long? paletteTick = null, bool transformAir = false, float airBrightness = 1)
    {
        if (art is null || fill.X <= 0 || fill.Y <= 0)
        {
            Hide();
            return;
        }
        if (!Layout(art.Layer, viewport.Screen.Intersection(window), tint)) return;

        style = art.Sprite with { Scale = art.Sprite.Scale * new System.Numerics.Vector2(fill.X, fill.Y) };
        (anchor, scale, tick) = (position - clip.Position, viewport.Scale, animationTick);
        // Animation.Draw applies the fight.def scale to the X displacement per scaled Y unit.
        shear = -art.XShear * viewport.LayoutScale;
        shearAxisScale = art.ShearAxisScale;
        (paletteSlot, paletteRemap) = (0, null);
        this.transformAir = transformAir;
        var display = transformAir ? sprites.DisplayAt(style, tick) : AirDisplay.Default;
        int invertBlend = art.PaletteBlendInversion;
        var effect = art.PaletteAt(paletteTick ?? animationTick);
        if (viewport.AllPalette is { } all)
        {
            var local = effect.HasValue ? effect.Value with { InvertBlend = invertBlend } : effect;
            effect = FighterPaletteEffect.WithAll(local, all, display.Blend == AirBlend.Subtract,
                display.Blend != AirBlend.Opaque, invertBlend == 3 ? -2 : invertBlend);
            invertBlend = effect?.InvertBlend ?? 0;
        }
        trueColor = (transformAir || filterTrueColor) && sprites.IsTrueColor(style, tick);
        int sourceAlpha = Math.Clamp(GodotFightBrightness.SourceAlpha(display.SourceAlpha, airBrightness), 0, 255);
        int destinationAlpha = display.SourceAlpha + display.DestinationAlpha == 256
            ? 255 - display.SourceAlpha : display.DestinationAlpha;
        if (display.Blend == AirBlend.Opaque) destinationAlpha = 0;
        if (sourceAlpha == 255 && destinationAlpha == 0 && display.Blend is AirBlend.Opaque or AirBlend.Add)
        {
            destinationCanvas?.Hide();
            SetAppearance(effect);
            canvas.Show();
            canvas.SelfModulate = tint;
            canvas.QueueRedraw();
            return;
        }

        PresentBlend(display.Blend, sourceAlpha, destinationAlpha, effect ?? NeutralPalette,
            effect.HasValue ? invertBlend : 0, tint);
    }

    private void PresentBlend(AirBlend blend, int sourceAlpha, int destinationAlpha,
        FighterPaletteEffect effect, int invertBlend, Color tint)
    {
        float source = sourceAlpha / 255f;
        float destination = destinationAlpha / 255f;
        if (blend == AirBlend.SubtractAdd)
        {
            // SubAdd draws grayscale coverage first, then the normal palette, swapping the signs for invertall.
            var firstBlend = effect.Invert ? BlendMode.Add : BlendMode.Sub;
            var secondBlend = effect.Invert ? BlendMode.Sub : BlendMode.Add;
            var color = effect with { Invert = false };
            ShowDestination(color, firstBlend, new(tint.R, tint.G, tint.B, tint.A * destination), gray: true);
            ShowSource(color, secondBlend, new(tint.R, tint.G, tint.B, tint.A * source));
            return;
        }

        // A partial destination weight scales only the covered pixels, before applying source color.
        ShowDestination(null, BlendMode.Mix, new(0, 0, 0, 1 - destination));
        if (sourceAlpha == 0)
        {
            canvas.Hide();
            return;
        }
        bool subtract = blend == AirBlend.Subtract;
        bool invert = invertBlend >= 1 && (subtract || destinationAlpha == 255);
        if (invert && (subtract || sourceAlpha == 255 || invertBlend >= 2))
        {
            var add = effect.Add;
            effect = effect with { Add = new(-add.Red, -add.Green, -add.Blue), Invert = invertBlend != 3 && effect.Invert };
        }
        float rgbWeight = 1;
        float coverageScale = 1;
        if (!subtract && !trueColor && (invertBlend <= -1 || invertBlend >= 2) && sourceAlpha < 255)
        {
            // Ikemen separately scales indexed source RGB and alpha in these blend inversion modes.
            float total = source + destination;
            var add = effect.Add;
            float addMagnitude = (Math.Abs((float)add.Red) + Math.Abs((float)add.Green) + Math.Abs((float)add.Blue)) / 255;
            float factor = Math.Max(255 * (addMagnitude - total), 512) / 128;
            rgbWeight = source;
            coverageScale = total * factor * factor * factor;
            source = 1;
        }
        ShowSource(effect, subtract != invert ? BlendMode.Sub : BlendMode.Add,
            new(tint.R * rgbWeight, tint.G * rgbWeight, tint.B * rgbWeight, tint.A * source), coverageScale);
    }

    private void ShowSource(FighterPaletteEffect effect, BlendMode blend, Color tint, float coverageScale = 1)
    {
        canvas.Visible = tint.A > 0;
        if (!canvas.Visible) return;
        SetAppearance(effect, blend, coverageScale);
        canvas.SelfModulate = tint;
        canvas.QueueRedraw();
    }

    private void ShowDestination(FighterPaletteEffect? effect, BlendMode blend, Color tint, bool gray = false)
    {
        if (tint.A <= 0)
        {
            destinationCanvas?.Hide();
            return;
        }

        if (destinationCanvas is null)
        {
            var pass = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
            clip.AddChild(pass);
            clip.MoveChild(pass, 0);
            // The destination always samples truecolor coverage independently of the source pass.
            pass.Draw += () => Draw(pass, trueColor);
            destinationCanvas = pass;
            destinationPalette = new(pass);
            pass.TreeExiting += destinationPalette.Dispose;
        }
        destinationCanvas.Size = clip.Size;
        destinationCanvas.TextureFilter = TextureFilter;
        destinationPalette!.ShowArtPass(effect, blend, trueColor, gray);
        destinationCanvas.SelfModulate = tint;
        destinationCanvas.Show();
        destinationCanvas.QueueRedraw();
    }

    internal void ShowPortrait(FightLifeBarArt art, FightScreenViewport viewport, Vector2 position, float portraitScale,
        int selectedPalette, SpritePaletteMap? remap, FighterPaletteEffect? effect, Color tint)
    {
        if (!Layout(art.Layer, viewport.Screen.Intersection(viewport.Window(art.Window)), tint)) return;

        // Portrait scale changes the sprite dimensions without moving the Fight DEF position or offset.
        style = art.Sprite with { Scale = art.Sprite.Scale * portraitScale };
        (anchor, scale, tick) = (position - clip.Position, viewport.Scale, 0);
        shear = -art.XShear;
        shearAxisScale = art.ShearAxisScale * portraitScale;
        (paletteSlot, paletteRemap) = (selectedPalette, remap);
        transformAir = false;
        trueColor = filterTrueColor && sprites.IsTrueColor(style, tick);
        destinationCanvas?.Hide();
        canvas.Show();
        SetAppearance(FighterPaletteEffect.WithAll(effect, viewport.AllPalette));
        canvas.QueueRedraw();
    }

    private bool Layout(int layer, Rect2 area, Color tint)
    {
        clip.Visible = area.HasArea();
        if (!clip.Visible) return false;
        GodotFightDrawOrder.PlaceHud(clip, layer);
        clip.Position = area.Position;
        clip.Size = area.Size;
        canvas.Size = area.Size;
        canvas.SelfModulate = tint;
        return true;
    }

    private CanvasItem.TextureFilterEnum TextureFilter => filterTrueColor && trueColor
        ? CanvasItem.TextureFilterEnum.Linear : CanvasItem.TextureFilterEnum.Nearest;

    private void SetAppearance(FighterPaletteEffect? effect, BlendMode blend = BlendMode.Mix, float coverageScale = 1)
    {
        premultiplied = trueColor && (blend != BlendMode.Mix || filterTrueColor);
        canvas.TextureFilter = TextureFilter;
        if (premultiplied && blend == BlendMode.Mix) blend = BlendMode.PremultAlpha;
        if (effect is not null || blend != BlendMode.Mix)
            (palette ??= new(canvas)).ShowArtPass(effect ?? NeutralPalette, blend, premultiplied, coverageScale: coverageScale);
        else palette?.Show(null);
    }

    private void Draw(CanvasItem pass, bool premultiply)
    {
        if (style is not null) sprites.DrawHud(pass, style, anchor, scale, tick, shear, shearAxisScale,
            paletteSlot, paletteRemap, premultiply, transformAir);
    }
}
