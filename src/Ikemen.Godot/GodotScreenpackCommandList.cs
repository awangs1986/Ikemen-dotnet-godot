using System;
using System.IO;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Sprites;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>Draws a paused fighter's authored Command List above the battle.</summary>
public sealed class GodotScreenpackCommandList
{
    private readonly Control surface;
    private readonly ScreenpackCommandList layout;
    private readonly CommandListNavigation navigation;
    private readonly GodotScreenpackText text;
    private readonly GodotScreenpackSprite motifSprites;
    private readonly IndexedSpriteArchive? glyphArchive;
    private readonly GodotScreenpackSprite? glyphSprites;
    private readonly Action redraw;
    private readonly float fontHeight, rowHeight;
    private int upTick = -1, downTick = -1;
    private bool disposed;

    internal GodotScreenpackCommandList(Control surface, ScreenpackCommandList layout, CommandListNavigation navigation,
        ScreenpackAssets assets, GodotScreenpackText text, GodotScreenpackSprite motifSprites)
    {
        this.surface = surface;
        this.layout = layout;
        this.navigation = navigation;
        this.text = text;
        this.motifSprites = motifSprites;
        var style = layout.Body.Style;
        fontHeight = text.FontHeight(style) * style.Scale.Y;
        rowHeight = MathF.Floor(text.LineHeight(style) * style.Scale.Y + layout.TextSpacing.Y + .5f);
        try
        {
            if (assets.Resolve(layout.GlyphArchive) is { } path)
            {
                glyphArchive = assets.ReadResolvedSpriteArchive(path);
                glyphSprites = new(glyphArchive);
            }
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException)
        {
            GD.PushWarning(error.Message);
        }
        surface.TreeExiting += () =>
        {
            if (disposed) return;
            disposed = true;
            glyphSprites?.Dispose();
        };

        var window = style.Window;
        if (fontHeight > 0 && layout.WindowMargins != MotifVector.Zero)
            window = new(0, (int)Math.Max(0, style.Offset.Y - layout.WindowMargins.X), (int)(style.Offset.X + layout.Width),
                (int)(style.Offset.Y + (layout.VisibleRows - 1) * rowHeight + layout.WindowMargins.Y + Math.Max(0, layout.GlyphOffset.Y)));

        GodotScreenpackMenuFooter.AttachOverlay(surface, layout.Overlay, "CommandListOverlay");
        redraw = GodotScreenpackMenuFooter.AttachText(surface, layout.Title, text, "CommandListTitle",
            () => layout.FighterTitle(navigation.Name)) ?? (() => { });
        var glyphLayer = GodotScreenpackCanvas.Add(surface, surface, window, style.LocalSize, layout.GlyphLayer,
            (canvas, clipOffset) => DrawRows(canvas, clipOffset, glyphs: true));
        var textLayer = GodotScreenpackCanvas.Add(surface, surface, window, style.LocalSize, style.Layer,
            (canvas, clipOffset) => DrawRows(canvas, clipOffset, glyphs: false));
        var up = Arrow(layout.Up, () => navigation.CanScrollUp ? upTick : -1);
        var down = Arrow(layout.Down, () => navigation.CanScrollDown ? downTick : -1);
        redraw += glyphLayer.QueueRedraw + (Action)textLayer.QueueRedraw + up.QueueRedraw + down.QueueRedraw;
        Advance();
    }

    internal Control Surface => surface;

    public void Advance()
    {
        if (navigation.CanScrollUp) upTick++;
        if (navigation.CanScrollDown) downTick++;
        redraw();
    }

    private Control Arrow(ScreenpackMenuArrow arrow, Func<int> tick) => GodotScreenpackCanvas.Add(surface, surface,
        arrow.Window, arrow.LocalSize, arrow.Layer, (canvas, clipOffset) =>
        {
            int frame = tick();
            if (frame < 0 || surface.Size.X <= 0 || surface.Size.Y <= 0) return;
            var view = GodotScreenpackViewport.ForAnimation(surface.Size, arrow.LocalSize);
            motifSprites.Draw(canvas, arrow.Sprite, view.At(ToGodot(layout.Position)) - clipOffset, view.Scale, frame);
        });

    private void DrawRows(Control canvas, Vector2 clipOffset, bool glyphs)
    {
        if (surface.Size.X <= 0 || surface.Size.Y <= 0) return;
        var style = layout.Body.Style;
        var viewport = new GodotScreenpackViewport(surface.Size, style.LocalSize);
        var glyphViewport = GodotScreenpackViewport.ForAnimation(surface.Size, layout.GlyphLocalSize);
        int first = navigation.FirstRow;
        int last = (int)Math.Min(navigation.Rows.Count, (long)first + layout.VisibleRows + 2);
        for (int row = first; row < last; row++)
        {
            int lastAlignment = 1;
            float length = 0;
            float y = (row - first) * rowHeight;
            foreach (var run in navigation.Rows[row])
            {
                if (run.Alignment != lastAlignment) length = 0;
                lastAlignment = run.Alignment;
                float column = run.Alignment switch { 0 => layout.Width * .5f, -1 => layout.Width, _ => 0 };
                bool isGlyph = run.Glyph.HasValue;
                float width = 0;
                if (run.Glyph is { } glyph && glyphArchive?.Find(glyph.Group, glyph.Number) is { Height: > 0 } sprite)
                {
                    var scale = layout.GlyphScale * (fontHeight / sprite.Height);
                    float x = style.Offset.X + layout.GlyphOffset.X + column + length;
                    if (run.Alignment == -1) x -= sprite.Width * scale.X;
                    if (glyphs)
                    {
                        var position = new Vector2(MathF.Floor(x), style.Offset.Y + layout.GlyphOffset.Y + y);
                        glyphSprites!.Draw(canvas, new(-1, glyph.Group, glyph.Number, MotifVector.Zero, scale),
                            glyphViewport.At(position) - clipOffset, glyphViewport.Scale);
                    }
                    width = sprite.Width * scale.X + layout.GlyphSpacing;
                }
                else if (!isGlyph)
                {
                    int alignment = run.Alignment == 0 && length != 0 ? 1 : run.Alignment;
                    var font = style.Font with { Alignment = alignment };
                    if (run.Color is { } color) font = font with { Red = color.Red, Green = color.Green, Blue = color.Blue };
                    if (!glyphs)
                        text.Draw(canvas, style with { Font = font }, run.Text,
                            viewport.At(new Vector2(column + length, y)) - clipOffset, viewport.Scale);
                    width = (text.Measure(style, run.Text, 1) ?? 0) + layout.TextSpacing.X;
                }

                length += run.Alignment switch { -1 => -width, 0 when !isGlyph && length == 0 => width / 2, _ => width };
            }
        }
    }

    private static Vector2 ToGodot(MotifVector value) => new(value.X, value.Y);
}
