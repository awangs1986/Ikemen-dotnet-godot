// Ikemen GO v1.0.0 render.go renderWithBlending, using the recorded pose and trail palette.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core.Combat;
using Ikemen.Core.States;
using Ikemen.Core.Sprites;
using BlendMode = Godot.CanvasItemMaterial.BlendModeEnum;

namespace Ikemen.Godot;

/// <summary>Displays the combat clock's previously sampled fighter sprites.</summary>
public sealed class GodotAfterImagePresentation(Node2D canvas, Action<Sprite2D, int, AfterImageFrame, float> drawPose) : IDisposable
{
    public GodotAfterImagePresentation(Node2D canvas, Action<Sprite2D, int, AfterImageFrame> drawPose)
        : this(canvas, (sprite, slot, pose, _) => drawPose(sprite, slot, pose))
    { }

    public GodotAfterImagePresentation(Node2D canvas, Func<int, int, int, SpritePaletteMap?, SpriteFrames> loadAnimation)
        : this(canvas, (sprite, slot, pose) => SpriteActionImporter.Present(sprite,
            loadAnimation(pose.ForeignSpriteSlot ?? slot, pose.AnimationSlot, pose.Action, pose.PaletteRemap), pose.Element,
            new(pose.Position.X, pose.Position.Y), pose.Facing, pose.SpriteStageScale))
    { }

    public GodotAfterImagePresentation(Node2D canvas, Func<int, int, int, SpriteFrames> loadAnimation)
        : this(canvas, (slot, animationSlot, action, _) => loadAnimation(slot, animationSlot, action))
    { }

    private readonly List<Ghost> ghosts = new();
    private readonly List<DrawCue> drawCues = new();
    private bool restoreHelperOrder;

    public void Present(FighterFrame first, Sprite2D firstBody, FighterFrame second, Sprite2D secondBody) =>
        Present(first, firstBody, second, secondBody, 1);

    public void Present(FighterFrame first, Sprite2D firstBody, FighterFrame second, Sprite2D secondBody,
        float brightness) => Present([(first, firstBody), (second, secondBody)], brightness);

    public void Present(IReadOnlyList<(FighterFrame Fighter, Sprite2D Body)> fighters, float brightness,
        FighterPaletteEffect? all = null, float drawCameraScale = 1) =>
        Present(fighters, [], brightness, all, drawCameraScale);

    public void Present(IReadOnlyList<(FighterFrame Fighter, Sprite2D Body)> fighters,
        IReadOnlyList<(FighterFrame Fighter, Sprite2D Body)> helpers, float brightness,
        FighterPaletteEffect? all = null, float drawCameraScale = 1)
    {
        // CaptureHelpers supplies creation order. Restore it after a helper has participated in
        // the under pass: ordinary helpers keep their original tie order behind the root cues.
        if (restoreHelperOrder)
        {
            foreach (var (_, body) in helpers) canvas.MoveChild(body, -1);
            restoreHelperOrder = false;
        }
        int used = 0;
        drawCues.Clear();
        // The original queues each fighter's trail before its body and draws later cues first at equal priority.
        foreach (var (fighter, body) in fighters.OrderByDescending(art => art.Fighter.RunOrder))
            Show(fighter, body, helper: false);
        foreach (var (fighter, body) in helpers)
            Show(fighter, body, helper: true);
        for (int i = used; i < ghosts.Count; i++) ghosts[i].Node.Hide();

        drawCues.Sort(static (a, b) =>
        {
            int layerOrder = a.Layer.CompareTo(b.Layer);
            if (layerOrder != 0) return layerOrder;
            if (a.Under != b.Under) return a.Under ? -1 : 1;
            int priorityOrder = a.Priority.CompareTo(b.Priority);
            if (priorityOrder != 0) return priorityOrder;
            if (a.Under && a.RunOrder != b.RunOrder) return b.RunOrder.CompareTo(a.RunOrder);
            return a.Order.CompareTo(b.Order);
        });
        for (int i = 0; i < drawCues.Count; i++)
        {
            var node = drawCues[i].Node;
            if (node.GetIndex() != i) canvas.MoveChild(node, i);
        }

        void Show(FighterFrame fighter, Sprite2D body, bool helper)
        {
            // Only layer zero uses the extra pass (anim.go DrawList.draw). Do not change
            // ordinary helper placement or let the current body's flag move an older pose.
            bool under = fighter.SpriteLayer == 0 && fighter.DrawUnder;
            if (!helper || under)
            {
                int priority = under && fighter.DepthProjection is { } depth ? depth.Priority : fighter.SpritePriority;
                drawCues.Add(new(body, fighter.SpriteLayer, priority, drawCues.Count, under, fighter.RunOrder));
                if (helper) restoreHelperOrder = true;
            }
            if (fighter.AfterImages is not { } images) return;
            for (int i = images.Count - 1; i >= 0; i--)
            {
                var image = images[i];
                bool poseUnder = image.Layer == 0 && image.DrawUnder;
                if (helper && !poseUnder) continue;
                if (used == ghosts.Count) ghosts.Add(new(canvas));
                var ghost = ghosts[used++];
                drawCues.Add(new(ghost.Node, image.Layer, image.Priority, drawCues.Count, poseUnder, fighter.RunOrder));
                ghost.Present(image, fighter.Slot, drawPose,
                    image.IgnoreSuperPauseDarkening ? 1 : brightness, all, drawCameraScale);
            }
        }
    }

    private readonly record struct DrawCue(Node2D Node, int Layer, int Priority, int Order, bool Under, int RunOrder);

    public void Dispose()
    {
        foreach (var ghost in ghosts) ghost.Dispose();
        ghosts.Clear();
        drawCues.Clear();
    }

    private sealed class Ghost : IDisposable
    {
        internal Node2D Node { get; } = new();
        private readonly Sprite2D attenuation = new(), sprite = new();
        private readonly GodotFighterPaletteEffect palette, maskPalette;

        internal Ghost(Node2D canvas)
        {
            canvas.AddChild(Node);
            Node.AddChild(attenuation);
            Node.AddChild(sprite);
            palette = new(sprite);
            maskPalette = new(attenuation);
        }

        internal void Present(AfterImageFrame image, int slot, Action<Sprite2D, int, AfterImageFrame, float> drawPose,
            float brightness, FighterPaletteEffect? all, float drawCameraScale)
        {
            drawPose(sprite, slot, image, drawCameraScale);
            palette.Projection = maskPalette.Projection = GodotFighterSpriteProjection.For(sprite);
            palette.Clip = maskPalette.Clip = GodotFighterSpriteWindow.ScreenRect(sprite, image.Position, image.SpriteTransform);
            Node.ZIndex = GodotFightDrawOrder.FighterSprite(image.Layer, image.Priority, image.DrawUnder);
            Node.Show();
            attenuation.Hide();

            var mode = image.Blend.Kind;
            var effect = FighterPaletteEffect.WithAll(image.Palette with { InvertBlend = image.InvertBlend }, all,
                mode == AfterImageBlendKind.Subtract, mode != AfterImageBlendKind.Opaque,
                image.InvertBlend == 3 ? -2 : image.InvertBlend) ?? image.Palette;
            int blendInversion = all.HasValue ? effect.InvertBlend : image.InvertBlend;
            int source = GodotFightBrightness.SourceAlpha(image.Blend.SourceAlpha, brightness);
            sprite.Visible = sprite.Texture is not null && source > 0;
            int destination = mode == AfterImageBlendKind.Opaque ? 0 : image.Blend.DestinationAlpha;
            sprite.Modulate = new(1, 1, 1, source / 255f);

            if (mode == AfterImageBlendKind.SubtractAdd)
            {
                // SubAdd uses a grayscale contribution followed by the original colored contribution.
                var gray = effect with { Color = 0, Invert = false, Add = Average(effect.Add), Multiply = Average(effect.Multiply) };
                if (destination > 0)
                    ShowMask(effect.Invert ? BlendMode.Add : BlendMode.Sub, gray, new(1, 1, 1, destination / 255f));
                palette.Show(effect with { Invert = false }, effect.Invert ? BlendMode.Sub : BlendMode.Add);
                return;
            }

            if (source == 255 && destination == 0 && mode != AfterImageBlendKind.Subtract)
            {
                palette.Show(effect);
                return;
            }

            if (destination < 255)
                ShowMask(BlendMode.Mix, null, new(0, 0, 0, (255 - destination) / 255f));

            bool subtractMode = mode == AfterImageBlendKind.Subtract;
            if (subtractMode)
            {
                var m = effect.Multiply;
                effect = effect with { Multiply = new((m.Green + m.Blue) / 2, (m.Red + m.Blue) / 2, (m.Red + m.Green) / 2) };
            }
            bool invertBlend = blendInversion >= 1;
            bool invertAdd = invertBlend && (subtractMode || destination == 255 && (source == 255 || blendInversion >= 2));
            if (invertAdd)
            {
                var add = effect.Add;
                effect = effect with { Add = new(-add.Red, -add.Green, -add.Blue), Invert = blendInversion != 3 && effect.Invert };
            }
            bool subtract = subtractMode ? !invertBlend : invertBlend && destination == 255;
            palette.Show(effect, subtract ? BlendMode.Sub : BlendMode.Add);
        }

        private void ShowMask(BlendMode blend, FighterPaletteEffect? effect, Color modulate)
        {
            attenuation.Texture = sprite.Texture;
            attenuation.Centered = sprite.Centered;
            attenuation.Offset = sprite.Offset;
            attenuation.Transform = sprite.Transform;
            attenuation.TextureFilter = sprite.TextureFilter;
            attenuation.Modulate = modulate;
            maskPalette.Show(effect, blend);
            attenuation.Visible = attenuation.Texture is not null;
        }

        private static PaletteEffectRgb Average(PaletteEffectRgb rgb)
        {
            int average = (int)(((long)rgb.Red + rgb.Green + rgb.Blue) / 3);
            return new(average, average, average);
        }

        public void Dispose()
        {
            palette.Dispose();
            maskPalette.Dispose();
            if (GodotObject.IsInstanceValid(Node) && !Node.IsQueuedForDeletion())
            {
                Node.Hide();
                Node.QueueFree();
            }
        }
    }
}
