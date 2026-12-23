using System;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Draws the authored fight-screen readouts from the current battle frame.</summary>
public sealed class GodotFightReadouts : IDisposable
{
    private readonly FightScreenReadouts definition;
    private readonly GodotScreenpackText text;
    private readonly GodotScreenpackSprite? sprites;
    private readonly Readout[] items;

    public static GodotFightReadouts? Load(Node parent, DesktopStartupPlan startup, FightScreenContent content) =>
        FightScreenReadouts.Load(content) is { } layout ? new(parent, startup, layout) : null;

    public static GodotFightReadouts? LoadMode(Node parent, DesktopStartupPlan startup, FightScreenContent content) =>
        FightScreenReadouts.LoadMode(content) is { } layout ? new(parent, startup, layout) : null;

    private GodotFightReadouts(Node parent, DesktopStartupPlan startup, FightScreenReadouts definition)
    {
        this.definition = definition;
        text = new GodotScreenpackText(startup);
        sprites = definition.Sprites is { } archive ? new GodotScreenpackSprite(archive, definition.Actions) : null;
        items = definition.Items.Select(item => new Readout(parent, item, text, sprites, definition.FilterTrueColor)).ToArray();
    }

    public void Dispose()
    {
        sprites?.Dispose();
        text.Dispose();
    }

    public void Present(CombatFrame frame, Vector2 size)
    {
        if (size.X <= 0 || size.Y <= 0) return;
        var viewport = new FightScreenViewport(definition.LocalSize, size, frame.AllPalette);
        var tint = GodotFightBrightness.OpaqueTint(frame.SuperPauseBrightness ?? 1);
        foreach (var item in items) item.Present(frame, viewport, tint);
    }

    private sealed class Readout
    {
        private readonly FightScreenReadout definition;
        private readonly GodotScreenpackText fonts;
        private readonly GodotFightArt? background, top;
        private readonly bool filterTrueColor;
        private CanvasItemMaterial? bitmapBlend;
        private readonly Control clip = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        private readonly Control canvas = new()
        {
            MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
        };
        private Vector2 anchor;
        private float scale;
        private string value = "";

        internal Readout(Node parent, FightScreenReadout definition, GodotScreenpackText fonts, GodotScreenpackSprite? sprites,
            bool filterTrueColor)
        {
            this.definition = definition;
            this.fonts = fonts;
            this.filterTrueColor = definition.UseFightTextLayout && filterTrueColor;
            if (sprites is not null && definition.Background is not null) background = new(parent, sprites, this.filterTrueColor);
            parent.AddChild(clip);
            clip.AddChild(canvas);
            canvas.Draw += Draw;
            canvas.TreeExiting += () => bitmapBlend?.Dispose();
            if (sprites is not null && definition.Top is not null) top = new(parent, sprites, this.filterTrueColor);
        }

        internal void Present(CombatFrame frame, FightScreenViewport viewport, Color tint)
        {
            if (frame.HideBars && !definition.ShowWhenBarsHidden)
            {
                clip.Hide();
                background?.Hide();
                top?.Hide();
                return;
            }

            var position = viewport.At(new(definition.Position.X, definition.Position.Y));
            background?.Show(definition.Background, viewport, position, viewport.Window(definition.Background?.Window),
                frame.Tick, Vector2.One, tint);
            var style = definition.Style;
            var text = definition.TextAt(frame);
            var area = viewport.Screen.Intersection(viewport.Window(style.Window));
            bool showText = text is not null && !style.Font.IsDisabled && fonts.CanDraw(style);
            clip.Visible = showText && area.HasArea();
            if (clip.Visible)
            {
                GodotFightDrawOrder.PlaceHud(clip, style.Layer);
                clip.Position = area.Position;
                clip.Size = canvas.Size = area.Size;
                canvas.SelfModulate = tint;
                canvas.Material = filterTrueColor && fonts.IsBitmap(style)
                    ? bitmapBlend ??= new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha }
                    : null;
                (value, anchor, scale) = (text!, position - area.Position, viewport.Scale);
                canvas.QueueRedraw();
            }
            if (showText)
                top?.Show(definition.Top, viewport, position, viewport.Window(definition.Top?.Window),
                    frame.Tick, Vector2.One, tint);
            else top?.Hide();
        }

        private void Draw()
        {
            if (definition.UseFightTextLayout)
                fonts.DrawFightName(canvas, definition.Style, value, anchor, scale, filterTrueColor);
            else fonts.Draw(canvas, definition.Style, value, anchor, scale);
        }
    }
}
