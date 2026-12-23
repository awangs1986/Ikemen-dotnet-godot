// Ikemen GO v1.0.0 fightscreen.go: LifeBar.step, LifeBar.draw, calcBarFillRect and FightScreen.setScale.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Presents the selected fight-screen bars. Repainting or resizing does not advance their clocks.</summary>
public sealed class GodotFightLifeBars : IDisposable
{
    private readonly System.Numerics.Vector2 localSize;
    private readonly GodotScreenpackSprite sprites;
    private readonly MeterGroup life;
    private readonly MeterGroup? guard, stun;
    private long shownFrame = long.MinValue;
    private int shownTick, round;

    public bool HasLifeBarArtwork { get; }

    public GodotFightLifeBars(Node parent, FightScreenLifeBars definition)
    {
        localSize = definition.LocalSize;
        HasLifeBarArtwork = definition.HasLifeBarArtwork;
        sprites = new GodotScreenpackSprite(definition.Sprites, definition.Actions);
        life = new(parent, sprites, definition.Players, points: false);
        if (definition.Guard is { } guardLayout)
            guard = new(parent, sprites, guardLayout.Players, points: true);
        if (definition.Stun is { } stunLayout)
            stun = new(parent, sprites, stunLayout.Players, points: true);
    }

    public void Dispose() => sprites.Dispose();

    public void Present(CombatFrame frame, Vector2 viewportSize)
    {
        if (viewportSize.X <= 0 || viewportSize.Y <= 0) return;
        if (frame.Frame != shownFrame || frame.Tick != shownTick || frame.Round.Number != round)
        {
            bool roundChanged = round != frame.Round.Number;
            life.Advance(frame, roundChanged, Life);
            guard?.Advance(frame, roundChanged, fighter => fighter.GuardMeter);
            stun?.Advance(frame, roundChanged, fighter => fighter.StunMeter);
            (shownFrame, shownTick, round) = (frame.Frame, frame.Tick, frame.Round.Number);
        }

        var viewport = new FightScreenViewport(localSize, viewportSize, frame.AllPalette);
        var tint = GodotFightBrightness.OpaqueTint(frame.SuperPauseBrightness ?? 1);
        life.Layout(viewport, tint, frame.HideBars);
        guard?.Layout(viewport, tint, frame.HideBars);
        stun?.Layout(viewport, tint, frame.HideBars);

        static FighterMeterFrame? Life(FighterFrame fighter) => new(fighter.Life, fighter.MaximumLife, fighter.HideLifeBar);
    }

    private sealed class MeterGroup(Node parent, GodotScreenpackSprite sprites,
        IReadOnlyList<(int Slot, FightLifeBarLayout Layout)> players, bool points)
    {
        private readonly (int Slot, Meter Meter)[] meters = players
            .Select(player => (player.Slot, new Meter(parent, sprites, player.Layout, points))).ToArray();
        private readonly FillHistory[] historyByPlayer = new FillHistory[9];

        public void Advance(CombatFrame frame, bool roundChanged, Func<FighterFrame, FighterMeterFrame?> read)
        {
            foreach (var (slot, meter) in meters)
            {
                var fighter = GodotFightTeamOrder.FighterAt(frame, slot);
                meter.Advance(fighter is null ? null : read(fighter), roundChanged, fighter?.ReceivingHitForHud == true,
                    ref historyByPlayer[fighter?.Slot ?? slot]);
            }
        }

        public void Layout(FightScreenViewport viewport, Color tint, bool hideBars)
        {
            foreach (var (_, meter) in meters) meter.Layout(viewport, tint, hideBars);
        }
    }

    // The theme's animation advances by HUD position. The fill history follows the fighter during Tag.
    private struct FillHistory
    {
        public float Front, Trailing, TrailingMinimum, PreviousLife;
        public int DelayRemaining;
        public bool LifeInitialized;
    }

    private sealed class Meter
    {
        private readonly Node2D container = new();
        private readonly FightLifeBarLayout style;
        private readonly bool points;
        private readonly GodotFightArt[] background;
        private readonly GodotFightArt front;
        private readonly GodotFightArt? top, mid, warning;
        private readonly Dictionary<FightLifeBarFront, int> frontTicks = new();
        private FightLifeBarFront? selected;
        private float fraction, frontFill, trailingFill;
        private int tick = -1, trailPaletteTick = -1;
        private bool visible, wasReceivingHit;

        public Meter(Node parent, GodotScreenpackSprite sprites, FightLifeBarLayout style, bool points)
        {
            this.style = style;
            this.points = points;
            parent.AddChild(container);
            background = new GodotFightArt[style.Background.Count];
            for (int index = 0; index < background.Length; index++) background[index] = new(container, sprites);
            if (style.Mid is not null) mid = new(container, sprites);
            front = new(container, sprites);
            if (style.Warning is not null) warning = new(container, sprites);
            if (style.Top is not null) top = new(container, sprites);
        }

        public void Advance(FighterMeterFrame? sample, bool roundChanged, bool receivingHit, ref FillHistory history)
        {
            visible = sample is { Hidden: false };
            if (sample is not { } meter) return;
            if (roundChanged)
            {
                frontTicks.Clear();
                tick = -1;
            }
            tick++;
            fraction = Math.Clamp(meter.Points / (float)Math.Max(1, meter.Maximum), 0, 1);
            if (style.InvertFill) fraction = 1 - fraction;
            if (points)
            {
                history.Front = fraction;
                history.Trailing -= 1f / 144;
                float difference = fraction - history.TrailingMinimum;
                history.TrailingMinimum = difference < 0
                    ? history.TrailingMinimum + difference / (12 - difference * 144) : fraction;
                history.Trailing = Math.Max(history.Trailing, history.TrailingMinimum);
            }
            else
            {
                history.Front = history.Front > fraction ? history.Front + (fraction - history.Front) / 2 : fraction;
                if (mid is not null) AdvanceLifeTrail(receivingHit, ref history);
            }
            (frontFill, trailingFill) = (history.Front, history.Trailing);
            selected = style.SelectFront(fraction);
            frontTicks[selected] = frontTicks.GetValueOrDefault(selected, -1) + 1;
        }

        private void AdvanceLifeTrail(bool receivingHit, ref FillHistory history)
        {
            trailPaletteTick++;
            if (!history.LifeInitialized)
            {
                history.Trailing = history.TrailingMinimum = history.PreviousLife = 1;
                history.LifeInitialized = true;
            }

            var timing = style.Trail;
            bool frozen = timing.FreezeDuringHit && receivingHit;
            if (frozen ? history.DelayRemaining < timing.Delay : receivingHit && !wasReceivingHit)
            {
                history.DelayRemaining = timing.Delay;
                history.Trailing = history.TrailingMinimum = history.PreviousLife;
            }
            wasReceivingHit = receivingHit;

            // A frozen trail keeps the pre-hit life until the reaction and authored delay have elapsed.
            if (!frozen)
            {
                if (history.DelayRemaining > 0) history.DelayRemaining--;
                float difference = fraction - history.TrailingMinimum;
                history.TrailingMinimum = history.DelayRemaining <= 0 && difference < 0
                    ? Math.Max(fraction, history.TrailingMinimum + difference * (1 / (12 - difference * 144)) * timing.Multiplier)
                    : fraction;
                if (history.DelayRemaining <= 0 && history.Trailing > history.TrailingMinimum)
                    history.Trailing += (history.TrailingMinimum - history.Trailing) / timing.Steps;
                history.PreviousLife = fraction;
            }

            float minimum = Math.Max(history.TrailingMinimum, fraction);
            if (history.Trailing < minimum) history.Trailing += (minimum - history.Trailing) / 2;
        }

        public void Layout(FightScreenViewport viewport, Color tint, bool hideBars)
        {
            container.Visible = visible && !hideBars;
            if (!container.Visible) return;
            var position = new Vector2(style.Position.X, style.Position.Y);
            Vector2 anchor = viewport.At(position);
            for (int index = 0; index < background.Length; index++)
                StaticArt(background[index], style.Background[index]);
            if (top is not null && style.Top is { } cap) StaticArt(top, cap);

            var range = FillWindow(frontFill);
            if (mid is not null && style.Mid is { } lag)
            {
                var trailing = FillWindow(trailingFill);
                if (!style.ScaleFill) trailing = TrailingWindow(trailing, range);
                mid.Show(lag, viewport, anchor, trailing, tick, FillScale(trailingFill), tint,
                    paletteTick: points ? null : trailPaletteTick);
            }
            int frontTick = selected is null ? 0 : frontTicks[selected];
            front.Show(selected?.Art, viewport, anchor, range, frontTick, FillScale(frontFill), tint);
            if (warning is not null)
            {
                var limits = style.WarningRange;
                StaticArt(warning, fraction <= limits.Start / 100f && fraction >= limits.End / 100f ? style.Warning : null);
            }

            Rect2 FillWindow(float fill) => viewport.FillWindow(position, style.Horizontal, style.Vertical, style.ScaleFill ? 1 : fill);
            Vector2 FillScale(float fill) => !style.ScaleFill ? Vector2.One : style.Vertical.IsActive ? new(1, fill) : new(fill, 1);

            void StaticArt(GodotFightArt canvas, FightLifeBarArt? art) =>
                canvas.Show(art, viewport, anchor, viewport.Window(art?.Window), tick, Vector2.One, tint);
        }

        private Rect2 TrailingWindow(Rect2 trailing, Rect2 filled)
        {
            bool vertical = style.Vertical.IsActive;
            var range = vertical ? style.Vertical : style.Horizontal;
            int axis = vertical ? 1 : 0;
            Vector2 start = trailing.Position, size = trailing.Size;
            if (range.Start < range.End) start[axis] += filled.Size[axis];
            size[axis] -= Math.Min(size[axis], filled.Size[axis]);
            return new(start, size);
        }
    }

}
