// Ikemen GO v1.0.0 anim.go ReflectionList.draw and render.go renderWithBlending.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

namespace Ikemen.Godot;

/// <summary>Draws the fighters' current poses on the authored stage reflection layer.</summary>
public sealed class GodotFightReflection : IDisposable
{
    private readonly StageReflection settings;
    private readonly SpriteActionImporter importer;
    private readonly Node2D layer;
    private readonly List<Reflection> reflections = new();
    private readonly List<EffectCast> pending = new();

    private readonly record struct EffectCast(Texture2D Texture, Transform2D Pose, Vector2 Offset, Vector2 Origin,
        FighterTransparency Display, float Ground, int Priority, bool TrueColor, float Brightness);

    internal void QueueEffect(Texture2D texture, Transform2D pose, Vector2 offset, Vector2 origin,
        FighterTransparency display, float ground, int priority, bool trueColor, float brightness)
    {
        if (settings.Intensity == 0 || settings.ScaleX == 0 || settings.ScaleY == 0) return;
        pending.Add(new(texture, pose, offset, origin, display, ground, priority, trueColor, brightness));
    }

    public GodotFightReflection(Node2D fightLayer, StageReflection settings, SpriteActionImporter? importer = null)
    {
        this.settings = settings;
        this.importer = importer ?? new();
        layer = new Node2D
        {
            ZIndex = settings.Layer < 0 ? GodotFightDrawOrder.StageBehindBackSprites : GodotFightDrawOrder.ShadowsAndReflections
        };
        fightLayer.AddChild(layer);
    }

    public void Present(FighterFrame player1, Sprite2D body1, FighterFrame player2, Sprite2D body2) =>
        Present(player1, body1, player2, body2, 1);

    public void Present(FighterFrame player1, Sprite2D body1, FighterFrame player2, Sprite2D body2, float brightness) =>
        Present([(player1, body1), (player2, body2)], brightness);

    public void Present(IReadOnlyList<(FighterFrame Fighter, Sprite2D Body)> fighters, float brightness) =>
        Present(fighters, brightness, hidden: false);

    public void Present(IEnumerable<(FighterFrame Fighter, Sprite2D Body)> fighters, float brightness, bool hidden, FighterPaletteEffect? all = null, float drawCameraScale = 1)
    {
        int index = 0;
        // The original registers projectiles before fighters, then draws equal
        // priorities in reverse registration order: fighter first, projectile last.
        if (!hidden)
            foreach (var item in fighters.Reverse().OrderByDescending(art => art.Fighter.RunOrder)
                         .Where(art => !art.Fighter.HideShadow && (art.Fighter.ReflectionStyle?.Intensity ?? settings.Intensity) != 0)
                         .Select(art => (Priority: art.Fighter.DepthProjection?.Priority ?? art.Fighter.SpritePriority, Fighter: (FighterFrame?)art.Fighter,
                             Body: (Sprite2D?)art.Body, Effect: (EffectCast?)null))
                         .Concat(pending.AsEnumerable().Reverse().Select(cast =>
                             (Priority: cast.Priority, Fighter: (FighterFrame?)null, Body: (Sprite2D?)null, Effect: (EffectCast?)cast)))
                         .OrderBy(item => item.Priority))
            {
                if (index == reflections.Count) reflections.Add(new(layer));
                var view = reflections[index++];
                if (item.Effect is { } cast) view.Show(cast, settings, all);
                else view.Show(item.Fighter!, item.Body!, settings, brightness, all, drawCameraScale, importer);
            }
        for (; index < reflections.Count; index++) reflections[index].Node.Hide();
        pending.Clear();
    }

    public void Dispose()
    {
        foreach (var reflection in reflections) reflection.Dispose();
        if (GodotObject.IsInstanceValid(layer) && !layer.IsQueuedForDeletion()) layer.QueueFree();
    }

    private sealed class Reflection : IDisposable
    {
        private static readonly FighterPaletteEffect Neutral = new(default, new(256, 256, 256), 1, 0, false);
        private readonly Sprite2D destination = new(), source = new();
        private readonly GodotFighterPaletteEffect palette, destinationPalette;
        public Node2D Node { get; } = new() { TextureFilter = CanvasItem.TextureFilterEnum.Nearest };

        public Reflection(Node2D layer)
        {
            layer.AddChild(Node);
            Node.AddChild(destination);
            Node.AddChild(source);
            palette = new(source);
            destinationPalette = new(destination);
        }

        public void Show(FighterFrame fighter, Sprite2D body, StageReflection settings, float brightness,
            FighterPaletteEffect? all, float drawCameraScale, SpriteActionImporter importer)
        {
            if (importer.ResolveCast(fighter, body, fighter.ReflectionStyle?.Artwork) is not { } castSprite)
            {
                Node.Hide();
                return;
            }

            var foot = new Vector2(fighter.Position.X * fighter.StageScale + fighter.SpriteOffset.X + fighter.HitShakeDrawOffsetX,
                fighter.Position.Y * fighter.StageScale + fighter.SpriteOffset.Y);
            int intensity = fighter.ReflectionStyle?.Intensity ?? settings.Intensity;
            var texture = castSprite.Texture;
            var blend = castSprite.Replacement is not null && fighter.Transparency is not { Blend: not null }
                ? settings.Blend(castSprite.Sample.GetSpriteElement()!, foot.Y, intensity)
                : settings.Blend(fighter.DrawTransparency, foot.Y, intensity);
            if (blend.Source == 0 && blend.Destination == 255)
            {
                Node.Hide();
                return;
            }

            Vector2 scale = new(settings.ScaleX, -settings.ScaleY);
            var offset = new Vector2(fighter.ReflectionStyle?.OffsetX ?? 0, fighter.ReflectionStyle?.OffsetY ?? 0);
            Vector2 mirror = new(foot.X + settings.OffsetX + offset.X,
                foot.Y * settings.YDelta * scale.Y + settings.OffsetY + fighter.ShadowOffset + offset.Y);
            var pose = body.Transform;
            Node.Transform = new(pose.X * scale, pose.Y * scale, mirror + (pose.Origin - foot) * scale);
            var authored = fighter.ReflectionStyle?.Transform ?? default;
            var layer = (Node2D)Node.GetParent();
            float castY = authored.ScaleY == 0 ? settings.ScaleY : authored.ScaleY;
            GodotFighterSpriteProjection? projected = null;
            if (castSprite.Replacement is not null || GodotFighterCastPose.IsActive(fighter, settings.Transform, authored))
            {
                var castScale = new Vector2(authored.ScaleX == 0 ? settings.ScaleX : authored.ScaleX, castY);
                if (castScale.X == 0 || castScale.Y == 0)
                {
                    Node.Hide();
                    return;
                }
                var origin = fighter.SpriteOrigin;
                float height = origin.Y - fighter.ShadowGround;
                float y = origin.Y + height * (settings.YDelta - 1);
                var anchor = new Vector2(origin.X + settings.OffsetX,
                    -y * castScale.Y + settings.OffsetY + fighter.ShadowOffset + fighter.ShadowDepthOffset * (castScale.Y + 1));
                var cast = GodotFighterCastPose.Build(fighter, castSprite, layer, anchor + offset, height, castScale,
                    shadow: false, drawCameraScale, settings.Transform, authored);
                Node.Transform = cast.Plane;
                projected = cast.Projection;
            }
            Paint(texture, castSprite.Offset, castSprite.Replacement is null && body.Centered, blend, projected,
                fighter.PaletteEffect, all, brightness,
                fighter.ReflectionStyle?.Color ?? settings.Color, intensity, SpriteActionImporter.IsTrueColor(texture),
                GodotFighterSpriteWindow.CastRect(layer, settings.Window, fighter.ReflectionStyle, castY));
        }

        public void Show(EffectCast cast, StageReflection settings, FighterPaletteEffect? all)
        {
            var blend = settings.Blend(cast.Display, cast.Origin.Y, settings.Intensity);
            if (blend.Source == 0 && blend.Destination == 255)
            {
                Node.Hide();
                return;
            }
            Vector2 scale = new(settings.ScaleX, -settings.ScaleY);
            // The origin stored by the projectile is relative to its own Z ground.
            Vector2 mirror = new(cast.Origin.X + settings.OffsetX,
                cast.Origin.Y * settings.YDelta * scale.Y + settings.OffsetY + cast.Ground);
            Node.Transform = new(cast.Pose.X * scale, cast.Pose.Y * scale,
                mirror + (cast.Pose.Origin - cast.Origin) * scale);
            Paint(cast.Texture, cast.Offset, centered: false, blend, null, null, all, cast.Brightness,
                settings.Color, settings.Intensity, cast.TrueColor,
                GodotFighterSpriteWindow.CastRect((Node2D)Node.GetParent(), settings.Window, null, settings.ScaleY));
        }

        private void Paint(Texture2D texture, Vector2 offset, bool centered, StageReflectionBlend blend,
            GodotFighterSpriteProjection? projected, FighterPaletteEffect? local, FighterPaletteEffect? all,
            float brightness, int color, int intensity, bool trueColor, Rect2? clip)
        {
            palette.Clip = destinationPalette.Clip = clip;
            palette.Projection = destinationPalette.Projection = projected;
            Node.Show();

            destination.Visible = blend.Destination < 255;
            if (destination.Visible)
            {
                BindSprite(destination, texture, offset, centered);
                destination.Modulate = new(0, 0, 0, (255 - blend.Destination) / 255f);
                destinationPalette.Show(null);
            }
            int sourceAlpha = GodotFightBrightness.SourceAlpha(blend.Source, brightness);
            source.Visible = sourceAlpha > 0;
            if (source.Visible)
            {
                BindSprite(source, texture, offset, centered);
                Color tint = color == 0 ? default : Color.Color8((byte)color,
                    (byte)(color >> 8), (byte)(color >> 16), (byte)intensity);
                var effect = GodotFighterPaletteEffect.ForFighterDraw(local, all, blend.Subtract,
                    sourceAlpha, blend.Destination) ?? Neutral;
                var pass = GodotFighterSpriteBlend.SourcePass(effect, sourceAlpha, blend.Destination,
                    blend.Subtract, trueColor);
                source.SelfModulate = pass.Tint;
                palette.ShowArtPass(pass.Effect, pass.Blend, premultiplied: false,
                    coverageScale: pass.CoverageScale, tint: tint);
            }
        }

        private static void BindSprite(Sprite2D target, Texture2D texture, Vector2 offset, bool centered)
        {
            target.Texture = texture;
            target.Centered = centered;
            target.Offset = offset;
        }

        public void Dispose()
        {
            palette.Dispose();
            destinationPalette.Dispose();
        }
    }
}
