// Ikemen GO v1.0.0 fightscreen.go: FightScreenTime.step and FightScreenTime.draw.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

namespace Ikemen.Godot;

/// <summary>Presents the fight.def countdown and its authored artwork.</summary>
public sealed class GodotFightTime : IDisposable
{
    private readonly FightScreenTime definition;
    private readonly GodotScreenpackText text;
    private readonly GodotScreenpackSprite? sprites;
    private readonly CanvasItem? hud;
    private readonly bool hasBaseFont;
    private readonly GodotFightArt? background, top;
    private readonly Control clip = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
    private readonly Control canvas = new()
    {
        MouseFilter = Control.MouseFilterEnum.Ignore, TextureFilter = CanvasItem.TextureFilterEnum.Nearest
    };
    private readonly Dictionary<int, long> counterSteps = new();
    private int activeThreshold, lastRound, lastTick = -1;
    private long artPaletteTick = -1;
    private (int Time, bool Hidden, Vector2 Size, float Brightness, FighterPaletteEffect? AllPalette)? latest;
    private GodotFighterPaletteEffect? bitmapPalette;
    private GodotTrueTypePaletteEffect? trueTypePalette;
    private ScreenpackTextStyle? style;
    private string value = "";
    private Vector2 anchor;
    private float scale;

    public GodotFightTime(Node parent, DesktopStartupPlan startup, FightScreenTime definition)
    {
        this.definition = definition;
        text = new(startup);
        hud = parent as CanvasItem;
        var baseStyle = definition.Counters[^1].Text;
        hasBaseFont = !baseStyle.Font.IsDisabled && text.CanDraw(baseStyle);
        sprites = definition.Sprites is { } sff ? new GodotScreenpackSprite(sff, definition.Actions) : null;
        if (sprites is not null && definition.Background is not null)
            background = new(parent, sprites, definition.FilterTrueColor);
        parent.AddChild(clip);
        clip.AddChild(canvas);
        canvas.Draw += Draw;
        canvas.TreeExiting += () =>
        {
            bitmapPalette?.Dispose();
            trueTypePalette?.Dispose();
        };
        if (sprites is not null && definition.Top is not null)
            top = new(parent, sprites, definition.FilterTrueColor);
        if (hud is not null) hud.VisibilityChanged += RefreshLayout;
    }

    public void Dispose()
    {
        if (hud is not null) hud.VisibilityChanged -= RefreshLayout;
        sprites?.Dispose();
        text.Dispose();
    }

    /// <summary>Presents confirmed combat frames in order. Re-presenting a frame updates layout without stepping its palette.</summary>
    public void Present(CombatFrame frame, Vector2 size)
    {
        int round = frame.Round.Number;
        int tick = Math.Max(-1, frame.Tick);
        if (lastRound != round || lastTick != tick)
        {
            // Logic advances the previously drawn group, even when the HUD is currently hidden.
            int previousTick = lastRound == round ? lastTick : -1;
            long steps = Math.Max(0L, (long)tick - previousTick);
            counterSteps[activeThreshold] = counterSteps.GetValueOrDefault(activeThreshold) + steps;
            // The AIR animations reset with each round. Their palette effects keep stepping across rounds.
            artPaletteTick += steps;
            (lastRound, lastTick) = (round, tick);
        }
        latest = (frame.Time, frame.HideCountdown || frame.HideBars || frame.HideHud, size,
            frame.SuperPauseBrightness ?? 1, frame.AllPalette);
        RefreshLayout();
    }

    private void RefreshLayout()
    {
        if (latest is not { } frame) return;
        var size = frame.Size;
        if (size.X <= 0 || size.Y <= 0 || frame.Hidden || hud?.IsVisibleInTree() == false)
        {
            clip.Hide();
            background?.Hide();
            top?.Hide();
            return;
        }

        var viewport = new FightScreenViewport(definition.LocalSize, size, frame.AllPalette);
        var position = viewport.At(new(definition.Position.X, definition.Position.Y));
        background?.Show(definition.Background, viewport, position, viewport.Window(definition.Background?.Window),
            lastTick, Vector2.One, Colors.White, artPaletteTick, transformAir: true, airBrightness: frame.Brightness);
        PresentCounter(frame.Time, viewport, position);
        top?.Show(definition.Top, viewport, position, viewport.Window(definition.Top?.Window),
            lastTick, Vector2.One, Colors.White, artPaletteTick, transformAir: true, airBrightness: frame.Brightness);
    }

    private void PresentCounter(int ticks, FightScreenViewport viewport, Vector2 position)
    {
        if (!hasBaseFont)
        {
            clip.Hide();
            return;
        }

        int remaining = definition.Remaining(ticks);
        var counter = definition.Select(remaining);
        activeThreshold = counter.Threshold;
        long paletteTick = counterSteps.GetValueOrDefault(activeThreshold) - 1;
        // Each step samples its current phase before advancing it.
        if (text.IsBitmap(counter.Text))
        {
            canvas.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
            trueTypePalette?.Show(null);
            var bitmap = counter.BitmapStyleAt(paletteTick);
            style = bitmap.Style;
            if (FighterPaletteEffect.WithAll(bitmap.Effect, viewport.AllPalette) is { } effect) (bitmapPalette ??= new(canvas)).Show(effect);
            else bitmapPalette?.Show(null);
        }
        else
        {
            canvas.TextureFilter = CanvasItem.TextureFilterEnum.Linear;
            bitmapPalette?.Show(null);
            var trueType = counter.TrueTypeStyleAt(paletteTick);
            style = trueType.Style;
            if (FighterPaletteEffect.WithAll(trueType.Effect, viewport.AllPalette) is { } effect) (trueTypePalette ??= new(canvas)).Show(effect);
            else trueTypePalette?.Show(null);
        }
        value = remaining < 0 ? "o" : remaining.ToString(CultureInfo.InvariantCulture);
        var area = viewport.Screen.Intersection(viewport.Window(style.Window));
        clip.Visible = area.HasArea() && !style.Font.IsDisabled;
        clip.Position = area.Position;
        clip.Size = area.Size;
        canvas.Size = area.Size;
        GodotFightDrawOrder.PlaceHud(clip, style.Layer);
        anchor = position - area.Position;
        scale = viewport.Scale;
        canvas.QueueRedraw();
    }

    private void Draw()
    {
        if (style is not null) text.Draw(canvas, style, value, anchor, scale);
    }
}
