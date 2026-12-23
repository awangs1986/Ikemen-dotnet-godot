// Ikemen GO v1.0.0 fightscreen.go: PowerBar.step, bgDraw, reset and draw.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

namespace Ikemen.Godot;

/// <summary>Draws each side's power bar using authored fight-screen assets and sampled battle power.</summary>
public sealed class GodotFightPowerBars : IDisposable
{
    private readonly System.Numerics.Vector2 localSize;
    private readonly GodotScreenpackSprite? sprites;
    private readonly GodotScreenpackText fonts;
    private readonly (int Slot, Bar Bar)[] bars;
    private readonly FillHistory[] historyByPlayer = new FillHistory[9];
    private long lastFrame = long.MinValue;
    private int lastTick, lastRound;

    public static GodotFightPowerBars? Load(Node parent, DesktopStartupPlan startup, MatchDefinition match) =>
        Load(parent, startup, new FightScreenContent(startup, match));

    public static GodotFightPowerBars? Load(Node parent, DesktopStartupPlan startup, FightScreenContent content) =>
        FightScreenPowerBars.Load(content) is { } definition ? new(parent, startup, definition) : null;

    private GodotFightPowerBars(Node parent, DesktopStartupPlan startup, FightScreenPowerBars definition)
    {
        localSize = definition.LocalSize;
        sprites = definition.Sprites is { } bank ? new GodotScreenpackSprite(bank, definition.Actions) : null;
        fonts = new GodotScreenpackText(startup);
        bars = definition.Players.Select(player => (player.Slot, new Bar(parent, sprites, fonts, player.Layout))).ToArray();
    }

    public void Dispose()
    {
        sprites?.Dispose();
        fonts.Dispose();
    }

    public void Present(CombatFrame frame, Vector2 size)
    {
        if (frame.Frame != lastFrame || frame.Tick != lastTick || frame.Round.Number != lastRound)
        {
            bool newRound = frame.Round.Number != lastRound;
            foreach (var (slot, bar) in bars)
                if (GodotFightTeamOrder.FighterAt(frame, slot) is { } fighter)
                    bar.Advance(fighter.PowerMeter, frame.FindPlayer(slot)!.PowerMeter, newRound,
                        ref historyByPlayer[fighter.Slot]);
            (lastFrame, lastTick, lastRound) = (frame.Frame, frame.Tick, frame.Round.Number);
        }
        if (size.X <= 0 || size.Y <= 0) return;
        var viewport = new FightScreenViewport(localSize, size, frame.AllPalette);
        var tint = GodotFightBrightness.OpaqueTint(frame.SuperPauseBrightness ?? 1);
        foreach (var (_, bar) in bars) bar.Layout(viewport, tint, frame.HideBars);
    }

    private struct FillHistory
    {
        public float Trailing, Minimum;
    }

    private sealed class Bar
    {
        private readonly Node2D container = new() { Name = "FightPowerBar" };
        private readonly FightPowerBarLayout definition;
        private readonly GodotFightArt? background, background1, background2, mid, front, top;
        private readonly TextElement? counter, value;
        private readonly DrawAge commonAge = new();
        private readonly Dictionary<int, DrawAge> backgroundAges = new(), frontAges = new();
        private readonly Dictionary<int, DrawAge> counterAges = new(), valueAges = new();
        private FighterMeterFrame meter;
        private int backgroundKey, frontKey, counterKey;
        private float fill, trailing;

        public Bar(Node parent, GodotScreenpackSprite? sprites, GodotScreenpackText fonts, FightPowerBarLayout definition)
        {
            this.definition = definition;
            parent.AddChild(container);
            background = CreateArt();
            background1 = CreateArt();
            background2 = CreateArt();
            mid = CreateArt();
            front = CreateArt();
            if (!definition.Counter[0].Style.Font.IsDisabled) counter = new(container, fonts);
            if (!definition.Value[0].Style.Font.IsDisabled) value = new(container, fonts);
            top = CreateArt();

            GodotFightArt? CreateArt() => sprites is null ? null : new(container, sprites);
        }

        public void Advance(FighterMeterFrame sample, FighterMeterFrame backgroundSample, bool newRound,
            ref FillHistory history)
        {
            meter = sample;
            fill = definition.Fill(meter.Points, meter.Maximum);
            history.Trailing -= 1f / 144;
            float difference = fill - history.Minimum;
            history.Minimum = difference < 0 ? history.Minimum + difference / (12 - difference * 144) : fill;
            trailing = history.Trailing = Math.Max(history.Trailing, history.Minimum);

            if (newRound)
            {
                commonAge.ResetAnimation();
                foreach (var age in backgroundAges.Values) age.ResetAnimation();
                foreach (var age in frontAges.Values) age.ResetAnimation();
            }
            commonAge.Step();
            Step(definition.Background, backgroundAges);
            // PowerBar.bgDraw selects from the fixed authored slot even after the fighters exchange HUD positions.
            backgroundKey = FightPowerBarLayout.Select(definition.Background, backgroundSample.Points, backgroundSample.Maximum);
            frontKey = Step(definition.Front, frontAges);
            counterKey = Step(definition.Counter, counterAges);
            Step(definition.Value, valueAges);

            int Step<T>(IReadOnlyDictionary<int, T> variants, Dictionary<int, DrawAge> ages)
            {
                int key = FightPowerBarLayout.Select(variants, meter.Points, meter.Maximum);
                if (!ages.TryGetValue(key, out var age)) ages.Add(key, age = new());
                age.Step();
                return key;
            }
        }

        public void Layout(FightScreenViewport viewport, Color tint, bool hideBars)
        {
            container.Visible = !hideBars && !meter.Hidden;
            if (!container.Visible) return;
            Vector2 position = new(definition.Position.X, definition.Position.Y);
            Vector2 anchor = viewport.At(position);
            StaticArt(background, definition.Background[backgroundKey], backgroundAges.GetValueOrDefault(backgroundKey));
            StaticArt(background1, definition.Background1, commonAge);
            StaticArt(background2, definition.Background2, commonAge);

            Rect2 live = Clip(fill);
            Rect2 lag = Clip(trailing);
            if (!definition.ScaleFill)
            {
                int axis = definition.Vertical.IsActive ? 1 : 0;
                var range = axis == 1 ? definition.Vertical : definition.Horizontal;
                var start = lag.Position;
                var span = lag.Size;
                if (range.Start < range.End) start[axis] += live.Size[axis];
                span[axis] -= Math.Min(span[axis], live.Size[axis]);
                lag = new(start, span);
            }
            mid?.Show(definition.Mid, viewport, anchor, lag, commonAge.Animation, Scale(trailing), tint, commonAge.Palette);
            var frontAge = frontAges[frontKey];
            front?.Show(definition.Front[frontKey], viewport, anchor, live, frontAge.Animation, Scale(fill), tint, frontAge.Palette);

            var label = definition.Counter[counterKey];
            counter?.Show(label, Format(label.Format, "%i", meter.Points / definition.CounterRounding),
                viewport, anchor, tint, counterAges[counterKey].Palette);
            // The fixed release uses the counter's selection key when drawing the value layout.
            if (value is not null && definition.Value.TryGetValue(counterKey, out var valueLabel))
                value.Show(valueLabel, Format(Format(valueLabel.Format, "%d", meter.Points / definition.ValueRounding),
                    "%p", (int)Math.Round((double)fill * 100, MidpointRounding.AwayFromZero)), viewport, anchor, tint,
                    valueAges.GetValueOrDefault(counterKey)?.Palette ?? 0);
            else value?.Hide();

            StaticArt(top, definition.Top, commonAge);

            Rect2 Clip(float fraction) => viewport.FillWindow(position, definition.Horizontal, definition.Vertical,
                definition.ScaleFill ? 1 : fraction);
            Vector2 Scale(float fraction) => !definition.ScaleFill ? Vector2.One
                : definition.Vertical.IsActive ? new(1, fraction) : new(fraction, 1);
            void StaticArt(GodotFightArt? canvas, FightLifeBarArt? art, DrawAge? age) =>
                canvas?.Show(art, viewport, anchor, viewport.Window(art?.Window), age?.Animation ?? 0, Vector2.One, tint,
                    age?.Palette ?? 0);
        }

        private static string Format(string format, string token, int value)
        {
            int at = format.IndexOf(token, StringComparison.Ordinal);
            return at < 0 ? format : format[..at] + value.ToString(CultureInfo.InvariantCulture) + format[(at + token.Length)..];
        }
    }

    private sealed class DrawAge
    {
        public int Animation { get; private set; } = -1;
        public int Palette { get; private set; } = -1;
        public void ResetAnimation() => Animation = -1;
        public void Step()
        {
            Animation++;
            Palette++;
        }
    }

    private sealed class TextElement
    {
        private readonly Control clip = new() { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        private readonly Control canvas = new() { MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest };
        private readonly GodotFighterPaletteEffect palette;
        private ScreenpackTextStyle? style;
        private string text = "";
        private Vector2 position;
        private float scale;

        public TextElement(Node parent, GodotScreenpackText fonts)
        {
            parent.AddChild(clip);
            clip.AddChild(canvas);
            palette = new(canvas);
            canvas.TreeExiting += palette.Dispose;
            canvas.Draw += () =>
            {
                if (style is not null) fonts.Draw(canvas, style, text, position, scale);
            };
        }

        public void Hide() => clip.Hide();

        public void Show(FightPowerText layout, string text, FightScreenViewport viewport, Vector2 anchor, Color tint, int age)
        {
            style = layout.Style;
            var area = viewport.Screen.Intersection(viewport.Window(style.Window));
            clip.Visible = area.HasArea() && !style.Font.IsDisabled;
            if (!clip.Visible) return;
            GodotFightDrawOrder.PlaceHud(clip, style.Layer);
            clip.Position = area.Position;
            clip.Size = area.Size;
            canvas.Size = area.Size;
            canvas.SelfModulate = tint;
            palette.Show(layout.PaletteAt(age));
            (this.text, position, scale) = (text, anchor - area.Position, viewport.Scale);
            canvas.QueueRedraw();
        }
    }
}
