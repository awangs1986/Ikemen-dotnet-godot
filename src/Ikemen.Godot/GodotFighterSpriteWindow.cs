// Ikemen GO v1.0.0 anim.go DrawList.draw. See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using Godot;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

internal static class GodotFighterSpriteWindow
{
    internal const string ShaderUniforms = """
        uniform bool clip_enabled;
        uniform vec4 clip_bounds;
        """;

    internal const string ShaderFragment = """
        if (clip_enabled && (any(lessThan(FRAGCOORD.xy, clip_bounds.xy)) ||
            any(greaterThanEqual(FRAGCOORD.xy, clip_bounds.zw)))) discard;
        """;

    internal static void ApplyMaterial(ShaderMaterial material, Rect2? clip)
    {
        material.SetShaderParameter("clip_enabled", clip.HasValue);
        if (clip is { } bounds)
            material.SetShaderParameter("clip_bounds", new Vector4(bounds.Position.X, bounds.Position.Y, bounds.End.X, bounds.End.Y));
    }

    // anim.go ShadowList / ReflectionList: the fighter window replaces the
    // stage window. Both are stage anchored, never relative to the body or cast.
    internal static Rect2? CastRect(CanvasItem layer, FighterSpriteWindow stage, FighterStageEffectStyle? style, float scaleY)
    {
        var bounds = style?.Window ?? default;
        if (bounds == default) bounds = stage;
        if (bounds == default) return null;
        int direction = -Math.Sign(scaleY);
        return ScreenRect(layer, Vector2.Zero, new(bounds.Left, bounds.Top * direction, bounds.Right, bounds.Bottom * direction));
    }

    internal static Rect2? ScreenRect(Sprite2D sprite, CombatVector origin, FighterSpriteTransform? transform)
    {
        if (transform is not { Window: var window } || window == default ||
            sprite.GetParent() is not CanvasItem parent)
            return null;

        return ScreenRect(parent, new(origin.X, origin.Y), window);
    }

    internal static Rect2 ScreenRect(CanvasItem parent, Vector2 origin, FighterSpriteWindow window)
    {
        // The clip is axis-aligned after the camera transform and independent of AIR offsets,
        // AngleDraw scaling, the sprite's texture axis and the sprite transform itself.
        var camera = parent.GetGlobalTransformWithCanvas();
        var a = camera * new Vector2(origin.X + window.Left, origin.Y + window.Top);
        var b = camera * new Vector2(origin.X + window.Right, origin.Y + window.Bottom);
        float width = Math.Abs((window.Right - window.Left) * camera.X.X);
        float height = Math.Abs((window.Bottom - window.Top) * camera.Y.Y);
        return new((int)Math.Min(a.X, b.X), (int)Math.Min(a.Y, b.Y), (int)width, (int)height);
    }
}
