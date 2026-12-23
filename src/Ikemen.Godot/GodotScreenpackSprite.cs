using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Animation;
using Ikemen.Core.Sprites;

namespace Ikemen.Godot;

/// <summary>Draws Screenpack sprite or AIR artwork with its authored axes, offsets and flips.</summary>
public sealed class GodotScreenpackSprite : IDisposable
{
    private readonly record struct TextureKey(ReadOnlyMemory<byte> Pixels, int Width, int Height,
        int Palette, bool Mask, bool Premultiplied);

    private readonly Lazy<ScreenpackSprites?> assets;
    private readonly Dictionary<TextureKey, ImageTexture> textures = new();
    private readonly bool streamAnimation;
    private ImageTexture? animationTexture;
    private TextureKey animationKey;

    public GodotScreenpackSprite(DesktopStartupPlan startup) : this(new ScreenpackAssets(startup)) { }

    public GodotScreenpackSprite(ScreenpackAssets screenpack) => assets = new(() => Load(screenpack));

    public GodotScreenpackSprite(IndexedSpriteArchive archive, AirActionTable? actions = null) =>
        assets = new(() => new(archive, actions));

    private GodotScreenpackSprite(Lazy<ScreenpackSprites?> assets)
    {
        this.assets = assets;
        streamAnimation = true;
    }

    // One sprite is drawn per redraw. Keep only its current texture for long, high-resolution animations.
    internal GodotScreenpackSprite ForSingleAnimation(Control canvasOwner)
    {
        var stream = new GodotScreenpackSprite(assets);
        canvasOwner.TreeExiting += () => stream.animationTexture?.Dispose();
        return stream;
    }

    public void Dispose()
    {
        foreach (var texture in textures.Values) texture.Dispose();
        textures.Clear();
        animationTexture?.Dispose();
        animationTexture = null;
    }

    internal void Preload() => _ = assets.Value;

    internal bool IsTrueColor(ScreenpackSpriteStyle style, int tick) =>
        assets.Value?.Sample(style, tick)?.Sprite is { IsTrueColor: true };

    internal AirDisplay DisplayAt(ScreenpackSpriteStyle style, int tick) =>
        assets.Value?.Sample(style, tick, airTransform: true)?.Display ?? AirDisplay.Default;

    internal int AnimationLength(int animation) => assets.Value?.AnimationLength(animation) ?? 0;

    internal bool DrawAnimation(CanvasItem canvas, int animation, Vector2 anchor, float coordScale, int tick) =>
        Draw(canvas, new(animation, -1, -1, System.Numerics.Vector2.Zero, System.Numerics.Vector2.One),
            anchor, coordScale, tick, 0, null, airTransform: true);

    /// <summary>
    /// Draws from the canvas draw callback. The caller supplies the origin before the style's offset,
    /// local-unit scale, logical tick and palette slot. A blank frame of an available action is handled.
    /// </summary>
    public bool Draw(CanvasItem canvas, ScreenpackSpriteStyle style, Vector2 anchor, float coordScale,
        int tick = 0, int paletteSlot = 0) => Draw(canvas, style, anchor, coordScale, tick, paletteSlot, null);

    /// <summary>Draws authored AIR art in a motif's local coordinates, centered as a full-screen animation.</summary>
    public bool DrawScreenpackAnimation(CanvasItem canvas, ScreenpackSpriteStyle style, Vector2 viewport,
        System.Numerics.Vector2 localSize, int tick)
    {
        if (viewport.X <= 0 || viewport.Y <= 0) return false;
        var placement = GodotScreenpackViewport.ForAnimation(viewport, localSize);
        return Draw(canvas, style, placement.At(Vector2.Zero), placement.Scale, tick, 0, null, airTransform: true);
    }

    internal bool DrawLayer(GodotScreenpackProjection projection, CanvasItem canvas, ScreenpackSpriteStyle style, Vector2 anchor, float coordScale,
        int tick, int paletteSlot = 0, bool airTransform = false, bool premultiplied = false, bool filterTrueColor = false) =>
        Draw(canvas, style, anchor, coordScale, tick, paletteSlot, projection, airTransform: airTransform,
            premultiplied: premultiplied, filterTrueColor: filterTrueColor);

    internal bool DrawStoryboardLayer(GodotScreenpackProjection projection, CanvasItem canvas, ScreenpackSpriteStyle style,
        Vector2 anchor, float coordScale, int tick, ShaderMaterial flatMaterial) =>
        Draw(canvas, style, anchor, coordScale, tick, 0, projection, storyboardMaterial: flatMaterial);

    internal bool DrawHud(CanvasItem canvas, ScreenpackSpriteStyle style, Vector2 anchor, float coordScale,
        int tick, float shear, float shearAxisScale, int paletteSlot = 0, SpritePaletteMap? paletteRemap = null,
        bool premultiplied = false, bool transformAir = false) =>
        Draw(canvas, style, anchor, coordScale, tick, paletteSlot, null, shear, shearAxisScale,
            airTransform: transformAir, paletteRemap: paletteRemap, premultiplied: premultiplied);

    private bool Draw(CanvasItem canvas, ScreenpackSpriteStyle style, Vector2 anchor, float coordScale,
        int tick, int paletteSlot, GodotScreenpackProjection? projection, float shear = 0, float shearAxisScale = 1, bool airTransform = false,
        SpritePaletteMap? paletteRemap = null, bool premultiplied = false, ShaderMaterial? storyboardMaterial = null,
        bool filterTrueColor = false)
    {
        if (style.Animation < 0 && (style.Group == -1 || style.Number == -1)) return false;
        if (assets.Value is not { } library) return false;
        var result = storyboardMaterial is null ? library.Sample(style, tick, airTransform) : library.SampleStoryboard(style, tick);
        if (result is not { } frame) return false;
        if (frame.Sprite is not { Width: > 0, Height: > 0 } sprite || sprite.PixelData.IsEmpty ||
            frame.Scale.X == 0 || frame.Scale.Y == 0 || coordScale == 0)
            return true;

        var origin = anchor + AsGodot(frame.Offset) * coordScale;
        var scale = AsGodot(frame.Scale) * coordScale;
        bool smooth = filterTrueColor && sprite.IsTrueColor;
        if (filterTrueColor)
            canvas.TextureFilter = smooth ? CanvasItem.TextureFilterEnum.Linear : CanvasItem.TextureFilterEnum.Nearest;
        // Filtering premultiplied RGB keeps transparent edge pixels from darkening the sprite.
        premultiplied |= smooth;
        var texture = Texture(library.Archive, sprite, paletteSlot, style.Mask, paletteRemap, premultiplied);
        var angles = style.Rotation;
        if (storyboardMaterial is not null)
            angles = angles with { Angle = angles.Angle + frame.Display.Angle * style.Facing };
        if (projection is not null && angles.IsRotated)
        {
            projection.Draw(canvas, texture, angles, origin,
                new Vector2(sprite.Width, sprite.Height) * scale, anchor + AsGodot(frame.RotationPivot) * coordScale,
                AsGodot(frame.RotationPivot - style.Offset) * coordScale, premultiplied: premultiplied);
            return true;
        }
        if (smooth) projection?.ApplyFlatPremultipliedMaterial(canvas);
        else projection?.ClearMaterial(canvas);
        if (storyboardMaterial is not null) canvas.Material = storyboardMaterial;
        if (shear != 0)
            // Layout.DrawAnim corrects X using the SFF's vertical axis and unfilled, unflipped Y scale.
            origin.X -= shear * sprite.AxisY * shearAxisScale * coordScale;
        float rotation = airTransform ? Mathf.DegToRad(-frame.Display.Angle) : 0;
        if (rotation == 0 && shear == 0) canvas.DrawSetTransform(origin, scale: scale);
        else
        {
            var pivot = anchor + AsGodot(frame.RotationPivot) * coordScale;
            origin = pivot + (origin - pivot).Rotated(rotation);
            canvas.DrawSetTransformMatrix(new(new Vector2(scale.X, 0).Rotated(rotation),
                new Vector2(shear * scale.Y, scale.Y).Rotated(rotation), origin));
        }
        try
        {
            canvas.DrawTexture(texture, Vector2.Zero);
        }
        finally
        {
            canvas.DrawSetTransformMatrix(Transform2D.Identity);
        }
        return true;
    }

    private static Vector2 AsGodot(System.Numerics.Vector2 vector) => new(vector.X, vector.Y);

    private static ScreenpackSprites? Load(ScreenpackAssets assets)
    {
        try
        {
            return ScreenpackSprites.Load(assets);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
        {
            GD.PushWarning(error.Message);
            return null;
        }
    }

    private ImageTexture Texture(IndexedSpriteArchive archive, IndexedSprite sprite, int paletteSlot, bool mask,
        SpritePaletteMap? paletteRemap, bool premultiplied)
    {
        var key = new TextureKey(sprite.PixelData, sprite.Width, sprite.Height,
            archive.PaletteFor(sprite, paletteSlot, paletteRemap), mask, premultiplied);
        if (streamAnimation)
        {
            if (animationTexture is not null && animationKey == key) return animationTexture;
        }
        else if (textures.TryGetValue(key, out var cached)) return cached;

        using var image = CreateImage(archive, sprite, paletteSlot, mask, paletteRemap, premultiplied);
        if (streamAnimation)
        {
            if (animationTexture is null) animationTexture = ImageTexture.CreateFromImage(image);
            else if (animationKey.Width == key.Width && animationKey.Height == key.Height) animationTexture.Update(image);
            else animationTexture.SetImage(image);
            animationKey = key;
            return animationTexture;
        }

        var texture = ImageTexture.CreateFromImage(image);
        textures.Add(key, texture);
        return texture;
    }

    private static Image CreateImage(IndexedSpriteArchive archive, IndexedSprite sprite, int paletteSlot, bool mask,
        SpritePaletteMap? paletteRemap, bool premultiplied)
    {
        if (sprite.IsTrueColor && mask && !premultiplied)
            return Image.CreateFromData(sprite.Width, sprite.Height, false, Image.Format.Rgba8, sprite.TrueColorRgba.Span);
        byte[] rgba = paletteRemap is null ? archive.Rgba(sprite, paletteSlot, maskIndexZero: mask)
            : archive.Rgba(sprite, paletteSlot, paletteRemap);
        if (premultiplied || sprite.IsTrueColor && !mask)
            PremultiplyAlpha(rgba, forceOpaque: sprite.IsTrueColor && !mask);
        return Image.CreateFromData(sprite.Width, sprite.Height, false, Image.Format.Rgba8, rgba);
    }

    // Go converts embedded PNGs to premultiplied RGBA before uploading to its RGB sampler.
    internal static void PremultiplyAlpha(byte[] rgba, bool forceOpaque = false)
    {
        for (int pixel = 0; pixel < rgba.Length; pixel += 4)
        {
            int alpha = rgba[pixel + 3] * 257;
            rgba[pixel] = (byte)(rgba[pixel] * alpha / 255 >> 8);
            rgba[pixel + 1] = (byte)(rgba[pixel + 1] * alpha / 255 >> 8);
            rgba[pixel + 2] = (byte)(rgba[pixel + 2] * alpha / 255 >> 8);
            if (forceOpaque) rgba[pixel + 3] = 255;
        }
    }
}
