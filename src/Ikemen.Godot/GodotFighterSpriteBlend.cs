// Ikemen GO v1.0.0 render.go renderWithBlending.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using Godot;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.States;
using BlendMode = Godot.CanvasItemMaterial.BlendModeEnum;

namespace Ikemen.Godot;

/// <summary>Applies fighter blend passes to the sprite selected by the fight importer.</summary>
public sealed class GodotFighterSpriteBlend : IDisposable
{
    private static readonly FighterPaletteEffect Neutral = new(default, new(256, 256, 256), 1, 0, false);

    private readonly Sprite2D body;
    private readonly GodotFighterPaletteEffect sourcePalette;
    private Sprite2D? destination;
    private GodotFighterPaletteEffect? destinationPalette;
    private GodotExplodShader? characterShader;
    private GodotSpriteAuxiliaryMix? auxiliaryMix;

    public GodotFighterSpriteBlend(Sprite2D body)
    {
        this.body = body;
        sourcePalette = new(body);
    }

    public void Show(FighterFrame fighter, float brightness, FighterPaletteEffect? all, float fightAspect = 4f / 3)
    {
        sourcePalette.Projection = GodotFighterSpriteProjection.For(body);
        sourcePalette.Clip = GodotFighterSpriteWindow.ScreenRect(body, fighter.SpriteOrigin, fighter.SpriteTransform);
        var display = fighter.DrawTransparency;
        int sourceAlpha = Math.Clamp(GodotFightBrightness.SourceAlpha(display.SourceAlpha,
            fighter.IgnoreSuperPauseDarkening ? 1 : brightness), 0, 255);
        int destinationAlpha = display.NormalizedDestinationAlpha;
        if (fighter.SpriteShader is { } custom && display.Blend == AirBlend.Opaque &&
            !sourcePalette.Clip.HasValue && sourcePalette.Projection is null)
        {
            destination?.Hide();
            sourcePalette.Show(null);
            body.SelfModulate = Colors.White;
            if (custom.AuxiliaryMix is { } mix)
            {
                characterShader?.Hide();
                (auxiliaryMix ??= new(body)).Present(mix);
            }
            else
            {
                auxiliaryMix?.Hide();
                (characterShader ??= new(body, body, behindParent: true)).Present(custom, fightAspect);
            }
            return;
        }
        characterShader?.Hide();
        auxiliaryMix?.Hide();
        bool subtract = display.Blend == AirBlend.Subtract;
        var effect = GodotFighterPaletteEffect.ForFighterDraw(fighter.PaletteEffect, all, subtract,
            sourceAlpha, destinationAlpha);
        if (display.Blend == AirBlend.Opaque) destinationAlpha = 0;

        if (sourceAlpha == 255 && destinationAlpha == 0 && display.Blend is AirBlend.Opaque or AirBlend.Add)
        {
            destination?.Hide();
            sourcePalette.Show(effect);
            body.SelfModulate = Colors.White;
            return;
        }

        var palette = effect ?? Neutral;
        float sourceWeight = sourceAlpha / 255f;
        float destinationWeight = destinationAlpha / 255f;
        if (display.Blend == AirBlend.SubtractAdd)
        {
            var first = palette.Invert ? BlendMode.Add : BlendMode.Sub;
            var second = palette.Invert ? BlendMode.Sub : BlendMode.Add;
            palette = palette with { Invert = false };
            ShowDestination(palette, first, new(1, 1, 1, destinationWeight), gray: true);
            ShowSource(palette, second, new(1, 1, 1, sourceWeight));
            return;
        }

        ShowDestination(null, BlendMode.Mix, new(0, 0, 0, 1 - destinationWeight));
        var pass = SourcePass(palette, sourceAlpha, destinationAlpha, subtract,
            body.Texture is { } texture && SpriteActionImporter.IsTrueColor(texture));
        ShowSource(pass.Effect, pass.Blend, pass.Tint, pass.CoverageScale);
    }

    internal static (FighterPaletteEffect Effect, BlendMode Blend, Color Tint, float CoverageScale) SourcePass(
        FighterPaletteEffect palette, int sourceAlpha, int destinationAlpha, bool subtract, bool trueColor)
    {
        int inversion = palette.InvertBlend;
        bool invert = inversion >= 1 && (subtract || destinationAlpha == 255);
        if (invert && (subtract || sourceAlpha == 255 || inversion >= 2))
        {
            var add = palette.Add;
            palette = palette with { Add = new(-add.Red, -add.Green, -add.Blue), Invert = inversion != 3 && palette.Invert };
        }

        float sourceWeight = sourceAlpha / 255f;
        float coverageScale = 1;
        float rgbWeight = 1;
        if (!subtract && !trueColor && sourceAlpha is > 0 and < 255 && (inversion <= -1 || inversion >= 2))
        {
            float total = sourceWeight + destinationAlpha / 255f;
            var add = palette.Add;
            float addMagnitude = (Math.Abs((float)add.Red) + Math.Abs((float)add.Green) + Math.Abs((float)add.Blue)) / 255;
            float factor = Math.Max(255 * (addMagnitude - total), 512) / 128;
            rgbWeight = sourceWeight;
            coverageScale = total * factor * factor * factor;
            sourceWeight = 1;
        }

        var blend = subtract != invert ? BlendMode.Sub : BlendMode.Add;
        return (palette, blend, new(rgbWeight, rgbWeight, rgbWeight, sourceWeight), coverageScale);
    }

    private void ShowSource(FighterPaletteEffect effect, BlendMode blend, Color tint, float coverageScale = 1)
    {
        // Shadows and reflections still need this pose when the source pass contributes no color.
        body.SelfModulate = tint;
        sourcePalette.ShowArtPass(effect, blend, premultiplied: false, coverageScale: coverageScale);
    }

    private void ShowDestination(FighterPaletteEffect? effect, BlendMode blend, Color tint, bool gray = false)
    {
        if (tint.A <= 0 || body.Texture is null)
        {
            destination?.Hide();
            return;
        }

        if (destination is null)
        {
            destination = new Sprite2D { ShowBehindParent = true };
            body.AddChild(destination);
            destinationPalette = new(destination);
        }
        destination.Texture = body.Texture;
        destination.Offset = body.Offset;
        destination.Centered = body.Centered;
        destination.SelfModulate = tint;
        destinationPalette!.Projection = sourcePalette.Projection;
        destinationPalette.Clip = sourcePalette.Clip;
        destinationPalette.ShowArtPass(effect, blend, premultiplied: false, gray: gray);
        destination.Show();
    }

    public void Dispose()
    {
        characterShader?.Dispose();
        auxiliaryMix?.Dispose();
        destinationPalette?.Dispose();
        sourcePalette.Dispose();
    }
}
