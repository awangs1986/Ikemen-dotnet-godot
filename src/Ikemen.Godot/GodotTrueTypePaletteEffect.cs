// TrueType palette operations from Ikemen GO v1.0.0 src/shaders/font.frag.glsl.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Godot;
using Ikemen.Core.States;

namespace Ikemen.Godot;

/// <summary>Applies a palette to the paint and coverage of a TrueType glyph draw.</summary>
internal sealed class GodotTrueTypePaletteEffect(CanvasItem canvas) : IDisposable
{
    private const string ShaderCode = """
        shader_type canvas_item;
        render_mode unshaded, blend_mix;

        uniform vec3 add_rgb;
        uniform vec3 mul_rgb;
        uniform float color_level;
        uniform float hue_turns;
        uniform bool invert_colors;
        varying vec3 paint;

        void vertex() {
            paint = COLOR.rgb;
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
            // FontFile supplies glyph coverage in COLOR.a along with the authored alpha.
            float alpha = COLOR.a;
            vec3 rgb = paint;
            if (hue_turns != 0.0) rgb = rotate_hue(rgb, hue_turns);
            if (invert_colors) rgb = vec3(alpha) - rgb;
            float gray = (rgb.r + rgb.g + rgb.b) / 3.0;
            rgb = mix(vec3(gray), rgb, color_level);
            COLOR = vec4((rgb + add_rgb * alpha) * mul_rgb, alpha);
        }
        """;

    private ShaderMaterial? material;
    private FighterPaletteEffect? presented;

    internal void Show(FighterPaletteEffect? effect)
    {
        if (effect == presented) return;
        presented = effect;
        if (effect is not { } sample)
        {
            DetachMaterial();
            return;
        }

        if (material is null)
        {
            using var shader = new Shader { Code = ShaderCode };
            material = new ShaderMaterial { Shader = shader };
        }
        material.SetShaderParameter("add_rgb", Normalize(sample.Add, 255));
        material.SetShaderParameter("mul_rgb", Normalize(sample.Multiply, 256));
        material.SetShaderParameter("color_level", sample.Color);
        material.SetShaderParameter("hue_turns", sample.Hue);
        material.SetShaderParameter("invert_colors", sample.Invert);
        canvas.Material = material;
    }

    private static Vector3 Normalize(PaletteEffectRgb rgb, float unit) => new(rgb.Red / unit, rgb.Green / unit, rgb.Blue / unit);

    private void DetachMaterial()
    {
        if (material is not null && GodotObject.IsInstanceValid(canvas) && canvas.Material == material)
            canvas.Material = null;
    }

    public void Dispose()
    {
        DetachMaterial();
        material?.Dispose();
        material = null;
        presented = null;
    }
}
