// Ikemen GO v1.0.0 render.go: applyProjection and applyRotation.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using Godot;
using Ikemen.Core;
using RotationMatrix = System.Numerics.Matrix4x4;
using SpatialPoint = System.Numerics.Vector3;

namespace Ikemen.Godot;

/// <summary>Shares the projection shader across the independent sprite canvases in a Screenpack view.</summary>
internal sealed class GodotScreenpackProjection : IDisposable
{
    private const float NearDepth = 1;
    private const string ShaderCode = """
        shader_type canvas_item;
        render_mode unshaded;
        uniform vec3 inverse_u;
        uniform vec3 inverse_v;
        uniform vec3 inverse_w;
        varying vec2 canvas_position;
        varying vec4 tint;

        void vertex() {
            canvas_position = VERTEX;
            tint = COLOR;
        }

        void fragment() {
            vec3 point = vec3(canvas_position, 1.0);
            vec2 uv = vec2(dot(inverse_u, point), dot(inverse_v, point)) / dot(inverse_w, point);
            COLOR = texture(TEXTURE, uv) * tint;
        }
        """;
    private Shader? shader, premultipliedShader;
    private CanvasItemMaterial? flatPremultipliedMaterial;

    internal void Draw(CanvasItem canvas, Texture2D texture, ScreenpackSpriteRotation settings,
        Vector2 origin, Vector2 size, Vector2 pivot, Vector2 frameOffset, Color? tint = null, bool premultiplied = false)
    {
        var viewport = canvas.GetViewportRect();
        var viewCenter = canvas.GetGlobalTransformWithCanvas().AffineInverse() * viewport.GetCenter();
        float focalLength = (settings.FocalLength == 0 ? 2048 : settings.FocalLength) * (viewport.Size.Y / 240);
        var rotation = RotationMatrix.CreateRotationZ(Mathf.DegToRad(settings.Angle))
            * RotationMatrix.CreateRotationY(Mathf.DegToRad(settings.YAngle))
            * RotationMatrix.CreateRotationX(-Mathf.DegToRad(settings.XAngle));
        bool perspective = settings.Projection != ScreenpackProjection.Orthographic && focalLength > 0;
        Vector2 center = settings.Projection == ScreenpackProjection.Perspective2 ? pivot - frameOffset : viewCenter;

        Vector3 upperLeft = Transform(origin);
        Vector3 upperRight = Transform(origin + new Vector2(size.X, 0));
        Vector3 lowerLeft = Transform(origin + new Vector2(0, size.Y));
        Vector3 lowerRight = Transform(origin + size);
        var (inverseU, inverseV, inverseW) = GodotSpriteProjectionMath.InversePlane(upperLeft, upperRight, lowerLeft);
        if (Mathf.IsZeroApprox(upperLeft.Dot(inverseW))) return;

        Vector2[] points = GodotSpriteProjectionMath.ClipDepth([upperLeft, upperRight, lowerRight, lowerLeft], NearDepth);
        if (points.Length < 3) return;
        var projectionShader = premultiplied
            ? premultipliedShader ??= new Shader
            {
                Code = ShaderCode.Replace("render_mode unshaded;", "render_mode unshaded, blend_premul_alpha;",
                    StringComparison.Ordinal)
            }
            : shader ??= new Shader { Code = ShaderCode };
        if (canvas.Material is not ShaderMaterial material || material.Shader != projectionShader)
            canvas.Material = material = new ShaderMaterial { Shader = projectionShader };
        // Inverse planar projection avoids affine texture interpolation along the quad's diagonal.
        material.SetShaderParameter("inverse_u", inverseU);
        material.SetShaderParameter("inverse_v", inverseV);
        material.SetShaderParameter("inverse_w", inverseW);
        canvas.DrawColoredPolygon(points, tint ?? Colors.White, texture: texture);

        Vector3 Transform(Vector2 corner)
        {
            var distance = corner - pivot;
            var rotated = SpatialPoint.Transform(new(distance.X, -distance.Y, 0), rotation);
            var flat = pivot + new Vector2(rotated.X, -rotated.Y);
            if (!perspective) return new(flat.X, flat.Y, 1);
            return GodotSpriteProjectionMath.Project(flat, center, focalLength, rotated.Z);
        }
    }

    internal void ClearMaterial(CanvasItem canvas)
    {
        if (flatPremultipliedMaterial is not null && canvas.Material == flatPremultipliedMaterial ||
            canvas.Material is ShaderMaterial { Shader: { } current } && (current == shader || current == premultipliedShader))
            canvas.Material = null;
    }

    internal void ApplyFlatPremultipliedMaterial(CanvasItem canvas) =>
        canvas.Material = flatPremultipliedMaterial ??= new() { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha };

    public void Dispose()
    {
        shader?.Dispose();
        premultipliedShader?.Dispose();
        flatPremultipliedMaterial?.Dispose();
        shader = premultipliedShader = null;
        flatPremultipliedMaterial = null;
    }

}
