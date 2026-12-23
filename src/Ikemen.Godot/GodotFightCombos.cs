using System;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Draws the authored combo counter, caption and animation from the current fight-screen sample.</summary>
public sealed class GodotFightCombos : IDisposable
{
    private readonly FightScreenCombos definition;
    private readonly GodotScreenpackText fonts;
    private readonly GodotScreenpackSprite? sprites;
    private readonly Side first, second;

    public GodotFightCombos(Node parent, DesktopStartupPlan startup, FightScreenCombos definition)
    {
        this.definition = definition;
        fonts = new GodotScreenpackText(startup);
        sprites = definition.Sprites is { } archive ? new GodotScreenpackSprite(archive, definition.Actions) : null;
        first = new(parent, definition.First, fonts, sprites, definition.FilterTrueColor, 1);
        second = new(parent, definition.Second, fonts, sprites, definition.FilterTrueColor, -1);
    }

    public void Dispose()
    {
        sprites?.Dispose();
        fonts.Dispose();
    }

    public void Present(CombatFrame frame, Vector2 size, bool postMatch)
    {
        if (size.X <= 0 || size.Y <= 0) return;
        var viewport = new FightScreenViewport(definition.LocalSize, size, frame.AllPalette);
        var tint = GodotFightBrightness.OpaqueTint(frame.SuperPauseBrightness ?? 1);
        first.Present(postMatch ? null : frame.Combos.First, viewport, frame.Tick, tint);
        second.Present(postMatch ? null : frame.Combos.Second, viewport, frame.Tick, tint);
    }

    private sealed class Side
    {
        private readonly FightComboLayout layout;
        private readonly GodotScreenpackText fonts;
        private readonly GodotFightArt? background, top;
        private readonly Caption text, counter;
        private readonly int direction;
        private (int Hits, int Damage, float Percentage)? lastValues;
        private string count = "", message = "";

        internal Side(Node parent, FightComboLayout layout, GodotScreenpackText fonts, GodotScreenpackSprite? sprites,
            bool filterTrueColor, int direction)
        {
            this.layout = layout;
            this.fonts = fonts;
            this.direction = direction;
            // Resolve the authored fonts before the first hit, when the fight screen is loaded.
            foreach (var entry in layout.Counters.Concat(layout.Captions))
                fonts.CanDraw(entry.Style);
            if (sprites is not null && layout.Background is not null) background = new(parent, sprites, filterTrueColor);
            text = new(parent, fonts, filterTrueColor);
            counter = new(parent, fonts, filterTrueColor);
            if (sprites is not null && layout.Top is not null) top = new(parent, sprites, filterTrueColor);
        }

        internal void Present(FightComboFrame? sampled, FightScreenViewport viewport, int tick, Color tint)
        {
            if (sampled is not { } frame)
            {
                background?.Hide();
                text.Hide();
                counter.Hide();
                top?.Hide();
                return;
            }

            var number = layout.Counters.First(candidate => frame.Hits >= candidate.Threshold);
            var caption = layout.Captions.First(candidate => frame.Hits >= candidate.Threshold);
            var numberStyle = number.StyleAt(frame.TextAge);
            var captionStyle = caption.StyleAt(frame.TextAge);
            var values = (frame.Hits, frame.Damage, frame.Percentage);
            if (lastValues != values)
            {
                count = number.Format(frame, layout.DecimalPlaces, layout.Separator);
                message = caption.Format(frame, layout.DecimalPlaces, layout.Separator);
                lastValues = values;
            }
            float slide = layout.Slides ? direction * frame.Slide : 0;
            var anchor = viewport.At(new(layout.Position.X + slide, layout.Position.Y));
            float counterShift = 0;
            if (layout.AutoAlign)
            {
                counterShift = direction == 1
                    ? fonts.Measure(numberStyle, count, viewport.Scale) ?? 0
                    : fonts.Measure(captionStyle, message, viewport.Scale) ?? 0;
                if (direction == 1) anchor.X += counterShift;
            }
            background?.Show(layout.Background, viewport, anchor, viewport.Window(layout.Background?.Window),
                tick, Vector2.One, tint);
            text.Present(captionStyle, message, anchor, frame.TextShake, viewport, tint);
            counter.Present(numberStyle, count, anchor - new Vector2(counterShift, 0), frame.CounterShake, viewport, tint);
            top?.Show(layout.Top, viewport, anchor, viewport.Window(layout.Top?.Window),
                tick, Vector2.One, tint);
        }
    }

    private sealed class Caption
    {
        private readonly GodotScreenpackText fonts;
        private readonly bool filterTrueColor;
        private readonly Control clip = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        private readonly Control canvas = new() { MouseFilter = Control.MouseFilterEnum.Ignore };
        private CanvasItemMaterial? bitmapBlend;
        private ScreenpackTextStyle? style;
        private Vector2 anchor;
        private float scale;
        private string value = "";

        internal Caption(Node parent, GodotScreenpackText fonts, bool filterTrueColor)
        {
            this.fonts = fonts;
            this.filterTrueColor = filterTrueColor;
            parent.AddChild(clip);
            clip.Hide();
            clip.AddChild(canvas);
            canvas.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
            canvas.Draw += Draw;
            canvas.TreeExiting += () => bitmapBlend?.Dispose();
        }

        internal void Hide() => clip.Hide();

        internal void Present(ScreenpackTextStyle layout, string message, Vector2 position, ComboShakeFrame shake,
            FightScreenViewport viewport, Color tint)
        {
            var area = viewport.Screen.Intersection(viewport.Window(layout.Window));
            clip.Visible = area.HasArea() && !layout.Font.IsDisabled && fonts.CanDraw(layout);
            if (!clip.Visible) return;
            clip.Position = area.Position;
            clip.Size = canvas.Size = area.Size;
            GodotFightDrawOrder.PlaceHud(clip, layout.Layer);
            canvas.SelfModulate = tint;
            canvas.Material = filterTrueColor && fonts.IsBitmap(layout)
                ? bitmapBlend ??= new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha }
                : null;
            var offset = new Vector2(shake.Offset.X, shake.Offset.Y) * viewport.Scale;
            (style, value, anchor, scale) = (layout, message, position + offset - area.Position, viewport.Scale * shake.Scale);
            canvas.QueueRedraw();
        }

        private void Draw()
        {
            if (style is not null) fonts.DrawFightName(canvas, style, value, anchor, scale, filterTrueColor);
        }
    }
}
