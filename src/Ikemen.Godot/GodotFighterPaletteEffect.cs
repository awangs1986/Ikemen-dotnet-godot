// Color operation order from Ikemen GO v1.0.0 sprite.frag.glsl.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core.States;
using BlendMode = Godot.CanvasItemMaterial.BlendModeEnum;

namespace Ikemen.Godot;

/// <summary>Presents one fighter's already sampled palette effect without advancing the fight clock.</summary>
public sealed class GodotFighterPaletteEffect : IDisposable
{
    private static readonly string ShaderCode = $$"""
        shader_type canvas_item;
        render_mode unshaded, world_vertex_coords;
        uniform vec3 add_rgb;
        uniform vec3 mul_rgb;
        uniform float color_level;
        uniform float hue_turns;
        uniform bool invert_colors;
        uniform bool premultiplied_source;
        uniform bool straight_alpha_output;
        uniform int premultiplied_blend;
        uniform float coverage_scale = 1.0;
        uniform vec4 color_tint;
        {{GodotFighterSpriteWindow.ShaderUniforms}}
        {{GodotFighterSpriteProjection.ShaderUniforms}}
        varying vec4 tint;

        void vertex() {
            {{GodotFighterSpriteProjection.ShaderVertex}}
            tint = COLOR;
        }

        vec3 rotate_hue(vec3 rgb, float shift) {
            float value = max(rgb.r, max(rgb.g, rgb.b));
            float chroma = value - min(rgb.r, min(rgb.g, rgb.b));
            if (chroma == 0.0) return rgb;
            float sector;
            if (value == rgb.r) sector = (rgb.g - rgb.b) / chroma;
            else if (value == rgb.g) sector = 2.0 + (rgb.b - rgb.r) / chroma;
            else sector = 4.0 + (rgb.r - rgb.g) / chroma;
            float hue = fract(sector / 6.0 + shift);
            vec3 region = abs(fract(hue + vec3(0.0, 2.0 / 3.0, 1.0 / 3.0)) * 6.0 - 3.0);
            return vec3(value - chroma) + chroma * clamp(region - 1.0, 0.0, 1.0);
        }

        void fragment() {
            {{GodotFighterSpriteWindow.ShaderFragment}}
            {{GodotFighterSpriteProjection.ShaderFragment}}
            vec4 pixel = texture(TEXTURE, source_uv);
            vec3 rgb = pixel.rgb;
            if (hue_turns != 0.0) rgb = rotate_hue(rgb, hue_turns);
            // Truecolor input already includes coverage in the premultiplied pass.
            float color_alpha = premultiplied_source ? pixel.a : 1.0;
            if (invert_colors) rgb = vec3(color_alpha) - rgb;
            float gray = (rgb.r + rgb.g + rgb.b) / 3.0;
            rgb = (mix(vec3(gray), rgb, color_level) + add_rgb * color_alpha) * mul_rgb;
            rgb = mix(rgb, color_tint.rgb * color_alpha, color_tint.a);
            // Godot Add/Sub use source alpha even for a premultiplied texture.
            if (straight_alpha_output) rgb /= max(pixel.a, 0.00001);
            COLOR = vec4(rgb, pixel.a) * tint;
            // Indexed blend inversion can amplify coverage beyond 1 before the framebuffer clamps it.
            COLOR.a = clamp(COLOR.a * coverage_scale, 0.0, 1.0);
            if (premultiplied_blend != 0) {
                // Make the fixed-function RGB factors one, as in Ikemen's truecolor path.
                // The desktop output does not composite this pass's intermediate alpha.
                COLOR = vec4(rgb * tint.rgb * tint.a, premultiplied_blend == 2 ? 1.0 : 0.0);
            }
        }
        """;

    private static readonly FighterPaletteEffect Neutral = new(default, new(256, 256, 256), 1, 0, false);
    private readonly CanvasItem sprite;
    internal Rect2? Clip { get; set; }
    internal GodotFighterSpriteProjection? Projection { get; set; }
    private readonly Dictionary<(BlendMode Blend, bool PremultipliedBlend), ShaderMaterial> materials = new();
    private ShaderMaterial? activeMaterial;
    private Material? previousMaterial;
    private (FighterPaletteEffect? Effect, BlendMode Blend, Color Tint, bool Premultiplied, bool Gray,
        float CoverageScale, bool PremultipliedBlend, Rect2? Clip, GodotFighterSpriteProjection? Projection)? presented;

    public GodotFighterPaletteEffect(Sprite2D sprite) : this((CanvasItem)sprite) { }

    internal GodotFighterPaletteEffect(CanvasItem sprite) => this.sprite = sprite;

    // A resized or moving window can change between palette samples. Rebind the same pass,
    // including its alpha format and blend settings, without advancing the effect clock.
    internal void SetScreenClip(Rect2 bounds, BlendMode blend)
    {
        if (Clip == bounds) return;
        Clip = bounds;
        if (presented is { } last)
            Show(last.Effect, last.Blend, last.Tint, last.Premultiplied, last.Gray, last.CoverageScale, last.PremultipliedBlend);
        else Show(null, blend);
    }

    public void Show(FighterPaletteEffect? effect) => Show(effect, BlendMode.Mix);

    public void Show(FighterPaletteEffect? effect, BlendMode blend, Color tint = default) =>
        Show(effect, blend, tint, blend == BlendMode.PremultAlpha, gray: false, coverageScale: 1, premultipliedBlend: false);

    internal void ShowArtPass(FighterPaletteEffect? effect, BlendMode blend, bool premultiplied,
        bool gray = false, float coverageScale = 1, Color tint = default)
    {
        bool premultipliedBlend = premultiplied && blend is BlendMode.Add or BlendMode.Sub && sprite.IsInsideTree()
            && sprite.GetViewport().HasMeta(GodotDesktopFrame.OpaqueOutput);
        Show(effect, blend, tint, premultiplied, gray, coverageScale, premultipliedBlend);
    }

    private void Show(FighterPaletteEffect? effect, BlendMode blend, Color tint, bool premultiplied, bool gray,
        float coverageScale, bool premultipliedBlend)
    {
        var presentation = (effect, blend, tint, premultiplied, gray, coverageScale, premultipliedBlend, Clip, Projection);
        if (presented == presentation) return;
        if (Projection is { } projectedPose) projectedPose.SetCullingBounds(sprite);
        else if (presented?.Projection is not null)
            RenderingServer.CanvasItemSetCustomRect(sprite.GetCanvasItem(), false, default);
        presented = presentation;
        if (!effect.HasValue && !Clip.HasValue && Projection is null)
        {
            RestoreMaterial();
            return;
        }

        var sample = effect ?? Neutral;
        var key = (blend, premultipliedBlend);
        if (!materials.TryGetValue(key, out var material))
        {
            string mode = blend switch
            {
                BlendMode.Add => premultipliedBlend ? "blend_premul_alpha" : "blend_add",
                BlendMode.Sub => "blend_sub",
                BlendMode.PremultAlpha => "blend_premul_alpha",
                _ => "blend_mix",
            };
            using var shader = new Shader { Code = ShaderCode.Replace("render_mode unshaded, world_vertex_coords;", $"render_mode unshaded, world_vertex_coords, {mode};") };
            materials.Add(key, material = new ShaderMaterial { Shader = shader });
        }

        if (sprite.Material != activeMaterial) previousMaterial = sprite.Material;
        activeMaterial = material;
        sprite.Material = material;
        material.SetShaderParameter("add_rgb", Normalize(sample.Add, 255, gray));
        material.SetShaderParameter("mul_rgb", Normalize(sample.Multiply, 256, gray));
        material.SetShaderParameter("color_level", gray ? 0 : sample.Color);
        material.SetShaderParameter("premultiplied_source", premultiplied);
        material.SetShaderParameter("straight_alpha_output", premultiplied && !premultipliedBlend && blend != BlendMode.PremultAlpha);
        material.SetShaderParameter("premultiplied_blend", premultipliedBlend ? (blend == BlendMode.Sub ? 2 : 1) : 0);
        material.SetShaderParameter("coverage_scale", coverageScale);
        material.SetShaderParameter("hue_turns", sample.Hue);
        material.SetShaderParameter("invert_colors", sample.Invert);
        material.SetShaderParameter("color_tint", tint);
        GodotFighterSpriteWindow.ApplyMaterial(material, Clip);
        GodotFighterSpriteProjection.ApplyMaterial(material, Projection);
    }

    internal static FighterPaletteEffect? ForFighterDraw(FighterPaletteEffect? local, FighterPaletteEffect? all,
        bool subtract, int source, int destination)
    {
        int? authoredInversion = local is { InvertBlend: 3 } ? -2 : local?.InvertBlend;
        var effect = FighterPaletteEffect.WithAll(local, all, subtract, source != 0 || destination != 0, authoredInversion);
        if (!subtract || !local.HasValue || effect is not { } sample) return effect;

        // Fighter PalFX enables the original's cross-channel multiplier for Sub transparency.
        var mul = sample.Multiply;
        return sample with { Multiply = new((mul.Green + mul.Blue) / 2,
            (mul.Red + mul.Blue) / 2, (mul.Red + mul.Green) / 2) };
    }

    private static Vector3 Normalize(PaletteEffectRgb rgb, float unit, bool gray)
    {
        var normalized = new Vector3(rgb.Red / unit, rgb.Green / unit, rgb.Blue / unit);
        if (!gray) return normalized;
        float average = (normalized.X + normalized.Y + normalized.Z) / 3;
        return new(average, average, average);
    }

    private void RestoreMaterial()
    {
        if (activeMaterial is not null && GodotObject.IsInstanceValid(sprite) && sprite.Material == activeMaterial)
            sprite.Material = previousMaterial;
        previousMaterial = null;
        activeMaterial = null;
    }

    public void Dispose()
    {
        RestoreMaterial();
        if (presented?.Projection is not null && GodotObject.IsInstanceValid(sprite))
            RenderingServer.CanvasItemSetCustomRect(sprite.GetCanvasItem(), false, default);
        foreach (var material in materials.Values) material.Dispose();
        materials.Clear();
        presented = null;
    }
}
