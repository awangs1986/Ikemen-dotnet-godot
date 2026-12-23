// Ikemen GO v1.0.0 anim.go ShadowList.draw and Animation.ShadowDraw.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Composes fighter and effect shadow masks over the stage background.</summary>
public sealed class GodotFightShadows : IDisposable
{
    private readonly StageShadow settings;
    private readonly SpriteActionImporter importer;
    private readonly bool filterTrueColor;
    private readonly Node2D layer;
    private readonly List<Cast> pending = new();
    private readonly List<Shadow> sprites = new();
    private Shader? mix, add, subtract;
    private bool disposed;

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        foreach (var shadow in sprites) shadow.Dispose();
        sprites.Clear();
        if (GodotObject.IsInstanceValid(layer) && !layer.IsQueuedForDeletion()) layer.QueueFree();
        mix?.Dispose();
        mix = null;
        add?.Dispose();
        add = null;
        subtract?.Dispose();
        subtract = null;
    }

    public GodotFightShadows(Node2D parent, StageShadow settings, bool filterTrueColor = false,
        SpriteActionImporter? importer = null)
    {
        this.settings = settings;
        this.importer = importer ?? new();
        this.filterTrueColor = filterTrueColor;
        layer = new Node2D
        {
            Name = "FightShadows",
            ZIndex = GodotFightDrawOrder.ShadowsAndReflections,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        parent.AddChild(layer);
    }

    public void Queue(FighterFrame fighter, Sprite2D body, float drawCameraScale = 1)
    {
        if (fighter.HideShadow || importer.ResolveCast(fighter, body, fighter.ShadowStyle?.Artwork) is not { } source)
            return;
        var texture = source.Texture;

        var authored = fighter.ShadowStyle?.Transform ?? default;
        var stage = settings.Transform with { XShear = settings.ShearX };
        var castScale = new Vector2(authored.ScaleX == 0 ? settings.ScaleX : authored.ScaleX,
            authored.ScaleY == 0 ? settings.ScaleY : authored.ScaleY);
        var origin = fighter.SpriteOrigin;
        float height = origin.Y - fighter.ShadowGround;
        float offset = fighter.ShadowOffset + fighter.ShadowDepthOffset * (castScale.Y + 1);
        int priority = fighter.DepthProjection?.Priority ?? fighter.SpritePriority;
        if (source.Replacement is not null || GodotFighterCastPose.IsActive(fighter, stage with { XShear = 0 }, authored))
        {
            if (castScale.X == 0 || castScale.Y == 0) return;
            var paint = settings.Paint(-1, 255 - fighter.DrawTransparency.DestinationAlpha, height, fighter.ShadowStyle);
            if (paint == default) return;
            float y = origin.Y + height * (settings.YDelta - 1);
            var anchor = new Vector2(origin.X + settings.OffsetX + (fighter.ShadowStyle?.OffsetX ?? 0),
                -y * castScale.Y + settings.OffsetY + offset + (fighter.ShadowStyle?.OffsetY ?? 0));
            var cast = GodotFighterCastPose.Build(fighter, source, layer, anchor, height, castScale,
                shadow: true, drawCameraScale, stage, authored);
            pending.Add(new(texture, cast.Plane, source.Offset, paint.Color, paint.Intensity, priority, pending.Count,
                filterTrueColor && SpriteActionImporter.IsTrueColor(texture), cast.Projection,
                GodotFighterSpriteWindow.CastRect(layer, settings.Window, fighter.ShadowStyle, castScale.Y)));
            return;
        }
        Queue(texture, body.Transform, body.Offset, new(origin.X, origin.Y), height, offset,
            color: -1, alpha: 255 - fighter.DrawTransparency.DestinationAlpha, priority,
            linear: filterTrueColor && SpriteActionImporter.IsTrueColor(texture), style: fighter.ShadowStyle);
    }

    internal void QueueEffect(Texture2D texture, Transform2D pose, Vector2 offset, Vector2 origin,
        int color, int alpha, int priority, bool trueColor, float ground = 0) =>
        Queue(texture, pose, offset, origin, origin.Y - ground, (settings.ScaleY + 1) * ground,
            color, alpha, priority, filterTrueColor && trueColor);

    private void Queue(Texture2D texture, Transform2D pose, Vector2 offset, Vector2 origin, float height,
        float verticalOffset, int color, int alpha, int priority, bool linear, FighterStageEffectStyle? style = null)
    {
        if (settings.ScaleX == 0 || settings.ScaleY == 0) return;
        var paint = settings.Paint(color, alpha, height, style);
        if (paint == default) return;

        float y = origin.Y + height * (settings.YDelta - 1);
        var anchor = new Vector2(origin.X + settings.OffsetX + height * settings.ShearX + (style?.OffsetX ?? 0),
            -y * settings.ScaleY + settings.OffsetY + verticalOffset + (style?.OffsetY ?? 0));
        var airOffset = (pose.Origin - origin) * new Vector2(settings.ScaleX, -settings.ScaleY);
        var shadow = new Transform2D(new(pose.X.X * settings.ScaleX, 0),
            new(pose.Y.Y * settings.ShearX, -pose.Y.Y * settings.ScaleY), anchor + airOffset);
        pending.Add(new(texture, shadow, offset, paint.Color, paint.Intensity, priority, pending.Count, linear,
            Clip: GodotFighterSpriteWindow.CastRect(layer, settings.Window, style, settings.ScaleY)));
    }

    /// <summary>Draws this frame's queued masks in the original ShadowList order.</summary>
    public void Present()
    {
        int index = 0;
        foreach (var cast in pending.OrderBy(cast => cast.Priority).ThenByDescending(cast => cast.Order))
        {
            if (index == sprites.Count) sprites.Add(new(layer, mix ??= MaskShader("blend_mix"),
                add ??= MaskShader("blend_add"), subtract ??= MaskShader("blend_sub")));
            sprites[index++].Present(cast);
        }
        for (; index < sprites.Count; index++) sprites[index].Hide();
        pending.Clear();
    }

    private static Shader MaskShader(string blend) => new()
    {
        Code = $$"""
            shader_type canvas_item;
            render_mode unshaded, world_vertex_coords, {{blend}};
            {{GodotFighterSpriteProjection.ShaderUniforms}}
            {{GodotFighterSpriteWindow.ShaderUniforms}}
            void vertex() {
                {{GodotFighterSpriteProjection.ShaderVertex}}
            }
            uniform vec4 paint;
            void fragment() {
                {{GodotFighterSpriteWindow.ShaderFragment}}
                {{GodotFighterSpriteProjection.ShaderFragment}}
                COLOR = vec4(paint.rgb, paint.a * texture(TEXTURE, source_uv).a);
            }
            """
    };

    private readonly record struct Cast(Texture2D Texture, Transform2D Transform, Vector2 Offset,
        int Color, int Intensity, int Priority, int Order, bool Linear, GodotFighterSpriteProjection? Projection = null,
        Rect2? Clip = null);

    private sealed class Shadow
    {
        private readonly Node2D node = new();
        private readonly Sprite2D destination, source, difference;
        private ShaderMaterial? destinationMaterial, sourceMaterial, differenceMaterial;
        private bool disposed;

        internal Shadow(Node2D parent, Shader mix, Shader add, Shader subtract)
        {
            parent.AddChild(node);
            (destination, destinationMaterial) = AddPass(mix);
            (source, sourceMaterial) = AddPass(add);
            (difference, differenceMaterial) = AddPass(subtract);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            DetachAndDispose(destination, ref destinationMaterial);
            DetachAndDispose(source, ref sourceMaterial);
            DetachAndDispose(difference, ref differenceMaterial);
        }

        private static void DetachAndDispose(Sprite2D sprite, ref ShaderMaterial? material)
        {
            if (GodotObject.IsInstanceValid(sprite)) sprite.Material = null;
            var owned = material;
            material = null;
            if (owned is null) return;
            owned.Shader = null;
            owned.Dispose();
        }

        private (Sprite2D Sprite, ShaderMaterial Material) AddPass(Shader shader)
        {
            var material = new ShaderMaterial { Shader = shader };
            var sprite = new Sprite2D { Centered = false, Material = material };
            node.AddChild(sprite);
            return (sprite, material);
        }

        internal void Present(Cast cast)
        {
            node.Transform = cast.Transform;
            node.TextureFilter = cast.Linear ? CanvasItem.TextureFilterEnum.Linear : CanvasItem.TextureFilterEnum.Nearest;
            node.Show();
            var tint = Color.Color8((byte)(cast.Color >> 16), (byte)(cast.Color >> 8), (byte)cast.Color);
            float opacity = cast.Intensity / 255f;
            // The original attenuates the destination and adds the tint in separate AddAlpha passes.
            Paint(destination, cast, new Color(0, 0, 0, opacity), cast.Intensity > 0);
            Paint(source, cast, tint with { A = opacity }, cast.Intensity > 0 && cast.Color != 0);
            Paint(difference, cast, tint, cast.Color != 0);
        }

        private static void Paint(Sprite2D sprite, Cast cast, Color tint, bool visible)
        {
            sprite.Visible = visible;
            if (!visible) return;
            sprite.Texture = cast.Texture;
            sprite.Offset = cast.Offset;
            var material = (ShaderMaterial)sprite.Material;
            GodotFighterSpriteProjection.ApplyMaterial(material, cast.Projection);
            GodotFighterSpriteWindow.ApplyMaterial(material, cast.Clip);
            if (cast.Projection is { } projection) projection.SetCullingBounds(sprite);
            else RenderingServer.CanvasItemSetCustomRect(sprite.GetCanvasItem(), false, default);
            material.SetShaderParameter("paint", new Vector4(tint.R, tint.G, tint.B, tint.A));
        }

        internal void Hide() => node.Hide();
    }
}
