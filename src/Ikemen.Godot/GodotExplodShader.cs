using System;
using Godot;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Copies the contents beneath a single Explod before drawing its shader.</summary>
internal sealed class GodotExplodShader : IDisposable
{
    private readonly BackBufferCopy copy = new() { CopyMode = BackBufferCopy.CopyModeEnum.Viewport };
    private readonly CanvasItem source;
    private ShaderMaterial? material;
    private SpriteShaderKind? kind;

    public GodotExplodShader(Node2D group, CanvasItem source, bool behindParent = false)
    {
        this.source = source;
        copy.ShowBehindParent = behindParent;
        group.AddChild(copy);
        group.MoveChild(copy, 0);
    }

    public void Present(SpriteShaderFrame frame, float fightAspect)
    {
        if (material is null || kind != frame.Kind)
        {
            if (material is not null && GodotObject.IsInstanceValid(source) && source.Material == material)
                source.Material = null;
            if (material is not null)
            {
                material.Shader = null;
                material.Dispose();
            }
            using var shader = frame.Kind switch
            {
                SpriteShaderKind.ScreenWobble => new Shader { Code = Wobble },
                _ => throw new ArgumentOutOfRangeException(nameof(frame))
            };
            material = new ShaderMaterial { Shader = shader };
            kind = frame.Kind;
        }

        copy.Show();
        source.Material = material;
        material.SetShaderParameter("fight_time", frame.TimeSeconds);
        material.SetShaderParameter("fight_aspect", fightAspect);
        material.SetShaderParameter("wave_parameters", new Vector3(frame.Parameters.X, frame.Parameters.Y, frame.Parameters.Z));
    }

    public void Hide()
    {
        if (copy.Visible) source.Material = null;
        copy.Hide();
    }

    public void Dispose()
    {
        if (material is not null && GodotObject.IsInstanceValid(source) && source.Material == material)
            source.Material = null;
        if (GodotObject.IsInstanceValid(copy) && !copy.IsQueuedForDeletion()) copy.QueueFree();
        if (material is not null)
        {
            material.Shader = null;
            material.Dispose();
            material = null;
        }
    }

    // Ikemen's OpenGL fragment coordinates start at the bottom of the grabbed frame.
    private const string Wobble = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;

        uniform sampler2D captured_frame : hint_screen_texture, repeat_disable, filter_linear;
        uniform float fight_time;
        uniform float fight_aspect;
        uniform vec3 wave_parameters;

        void fragment() {
            vec2 uv = SCREEN_UV;
            float amplitude = wave_parameters.x == 0.0 ? 0.013 : wave_parameters.x;
            float frequency = wave_parameters.y == 0.0 ? 25.0 : wave_parameters.y;
            float speed = wave_parameters.z == 0.0 ? 16.0 : wave_parameters.z;
            float aspect_ratio = (SCREEN_PIXEL_SIZE.y / SCREEN_PIXEL_SIZE.x) / fight_aspect;
            float phase = (1.0 - uv.y) * frequency + fight_time * speed;
            uv.x += amplitude * sin(phase) / aspect_ratio;
            COLOR = vec4(textureLod(captured_frame, uv, 0.0).rgb, 1.0);
        }
        """;
}
