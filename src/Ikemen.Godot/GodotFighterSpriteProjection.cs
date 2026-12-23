// Ikemen GO v1.0.0 anim.go Animation.Draw and render.go renderSpriteQuad/applyProjection.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Runtime.CompilerServices;
using Godot;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Per-pose geometry shared by the sprite's palette and blend passes.</summary>
internal sealed record GodotFighterSpriteProjection(Rect2 Bounds, Vector3 U, Vector3 V, Vector3 W, float Near, float Far)
{
    internal const string ShaderUniforms = """
        uniform bool projected;
        uniform vec4 projection_bounds;
        uniform vec3 inverse_u;
        uniform vec3 inverse_v;
        uniform vec3 inverse_w;
        uniform vec2 depth_range;
        varying vec2 sprite_world_position;
        """;

    internal const string ShaderVertex = """
        if (projected) VERTEX = mix(projection_bounds.xy, projection_bounds.zw, UV);
        sprite_world_position = VERTEX;
        """;

    internal const string ShaderFragment = """
        vec2 source_uv = UV;
        if (projected) {
            vec3 point = vec3(sprite_world_position, 1.0);
            float inverse_depth = dot(inverse_w, point);
            if (inverse_depth <= 0.0) discard;
            float depth = 1.0 / inverse_depth;
            if (depth < depth_range.x || depth > depth_range.y) discard;
            source_uv = vec2(dot(inverse_u, point), dot(inverse_v, point)) * depth;
            if (any(lessThan(source_uv, vec2(0.0))) ||
                any(greaterThanEqual(source_uv, vec2(1.0)))) discard;
        }
        """;

    internal static void ApplyMaterial(ShaderMaterial material, GodotFighterSpriteProjection? pose)
    {
        material.SetShaderParameter("projected", pose is not null);
        if (pose is not { } projected) return;
        var rect = projected.Bounds;
        material.SetShaderParameter("projection_bounds", new Vector4(rect.Position.X, rect.Position.Y, rect.End.X, rect.End.Y));
        material.SetShaderParameter("inverse_u", projected.U);
        material.SetShaderParameter("inverse_v", projected.V);
        material.SetShaderParameter("inverse_w", projected.W);
        material.SetShaderParameter("depth_range", new Vector2(projected.Near, projected.Far));
    }

    private static readonly ConditionalWeakTable<Sprite2D, GodotFighterSpriteProjection> poses = new();

    internal static GodotFighterSpriteProjection? For(Sprite2D sprite) => poses.TryGetValue(sprite, out var pose) ? pose : null;
    internal static void Clear(Sprite2D sprite) => poses.Remove(sprite);

    internal void SetCullingBounds(CanvasItem sprite)
    {
        // The GPU moves the quad beyond the Sprite2D's ordinary culling rectangle.
        var world = sprite.GetGlobalTransform();
        if (world.Determinant() == 0) return;
        var inverse = world.AffineInverse();
        var local = new Rect2(inverse * Bounds.Position, Vector2.Zero)
            .Expand(inverse * new Vector2(Bounds.End.X, Bounds.Position.Y))
            .Expand(inverse * new Vector2(Bounds.Position.X, Bounds.End.Y))
            .Expand(inverse * Bounds.End);
        RenderingServer.CanvasItemSetCustomRect(sprite.GetCanvasItem(), true, local);
    }

    internal static void Set(Sprite2D sprite, FighterSpriteTransform settings, Vector2 localCenter,
        Basis rotation, Vector2 scale, Vector2 axis)
    {
        if (sprite.Texture is not { } texture || sprite.GetParent() is not Node2D parent) return;
        var depth = new Vector2(rotation.X.Z * scale.X, rotation.Y.Z * scale.Y);
        poses.Add(sprite, Build(parent, sprite.Transform, texture.GetSize(), axis, settings, localCenter, depth));
    }

    internal static GodotFighterSpriteProjection Build(Node2D parent, Transform2D plane, Vector2 size,
        Vector2 axis, FighterSpriteTransform settings, Vector2 localCenter, Vector2 z)
    {
        var toWorld = parent.GlobalTransform;
        var toScreen = parent.GetGlobalTransformWithCanvas();
        var center = settings.Projection == FighterSpriteProjection.Perspective2
            ? localCenter
            : toScreen.AffineInverse() * parent.GetViewportRect().GetCenter();
        float unitsPerPixel = 1 / Math.Abs(toScreen.Y.Y);
        float focal = settings.FocalLength;
        float near = unitsPerPixel, far = 65535 * unitsPerPixel;
        var topLeft = Corner(-axis);
        var topRight = Corner(new(size.X - axis.X, -axis.Y));
        var bottomLeft = Corner(new(-axis.X, size.Y - axis.Y));
        var bottomRight = Corner(size - axis);
        var (u, v, w) = GodotSpriteProjectionMath.InversePlane(topLeft, topRight, bottomLeft);
        float determinant = w.Dot(topLeft);
        var points = GodotSpriteProjectionMath.ClipDepth([topLeft, topRight, bottomRight, bottomLeft], near, far);
        if (!float.IsFinite(determinant) || determinant == 0 || points.Length < 3)
        {
            return new(default, default, default, default, near, far);
        }

        var bounds = new Rect2(points[0], Vector2.Zero);
        foreach (var point in points.AsSpan(1)) bounds = bounds.Expand(point);
        return new(bounds, u / determinant, v / determinant, w / determinant, near, far);

        Vector3 Corner(Vector2 local)
        {
            var p = GodotSpriteProjectionMath.Project(plane * local, center, focal, z.Dot(local));
            // Apply the stage-to-world transform to homogeneous XY without dividing by depth.
            var world = toWorld.X * p.X + toWorld.Y * p.Y + toWorld.Origin * p.Z;
            return new(world.X, world.Y, p.Z);
        }
    }
}
