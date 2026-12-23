using System;
using Godot;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;

namespace Ikemen.Godot;

/// <summary>Executes the restricted original sprite fragment over an unprojected fighter quad.</summary>
internal sealed class GodotSpriteAuxiliaryMix : IDisposable
{
    private readonly Sprite2D body;
    private readonly ShaderMaterial material;
    private IndexedSprite? sprite;
    private ImageTexture? texture;

    internal GodotSpriteAuxiliaryMix(Sprite2D body)
    {
        this.body = body;
        using var shader = new Shader { Code = Code };
        material = new ShaderMaterial { Shader = shader };
    }

    internal void Present(SpriteAuxiliaryMixFrame frame)
    {
        if (!ReferenceEquals(sprite, frame.StaticTexture))
        {
            sprite = frame.StaticTexture;
            // Native uploads indexed SFF pixels as GL_RED, without resolving the
            // palette. The authored fragment samples RGB from that texture directly.
            using var pixels = Image.CreateFromData(sprite.Width, sprite.Height, false,
                Image.Format.R8, sprite.Indices.ToArray());
            var loaded = ImageTexture.CreateFromImage(pixels);
            material.SetShaderParameter("tex1", loaded);
            texture?.Dispose();
            texture = loaded;
        }

        material.SetShaderParameter("constant_rgb", new Vector3(frame.Constant.X, frame.Constant.Y, frame.Constant.Z));
        material.SetShaderParameter("mix_weight", frame.Weight);
        body.Material = material;
    }

    internal void Hide()
    {
        if (GodotObject.IsInstanceValid(body) && body.Material == material) body.Material = null;
    }

    public void Dispose()
    {
        Hide();
        material.Shader = null;
        material.Dispose();
        texture?.Dispose();
        texture = null;
    }

    private const string Code = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        uniform sampler2D tex1 : filter_nearest, repeat_disable;
        uniform vec3 constant_rgb;
        uniform float mix_weight;
        void fragment() {
            COLOR = vec4(mix(constant_rgb, texture(tex1, UV).rgb, clamp(mix_weight, 0.0, 1.0)), 1.0);
        }
        """;
}
