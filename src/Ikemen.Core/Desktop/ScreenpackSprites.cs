// Ikemen GO v1.0.0 iniutils.go SetAnim and anim.go Animation.Draw.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Ikemen.Core.Animation;
using Ikemen.Core.Sprites;

namespace Ikemen.Core;

/// <summary>The sprite, top-left origin offset and signed scale of a sampled Screenpack frame.</summary>
public readonly record struct ScreenpackSpriteFrame(IndexedSprite? Sprite, Vector2 Offset, Vector2 Scale)
{
    public Vector2 RotationPivot { get; init; }
    public AirDisplay Display { get; init; } = AirDisplay.Default;
}

/// <summary>Resolves motif or portrait art and samples its AIR actions against a caller-owned clock.</summary>
public sealed class ScreenpackSprites(IndexedSpriteArchive archive, AirActionTable? actions = null)
{
    private readonly Dictionary<int, ActionTimeline> timelines = new();
    public IndexedSpriteArchive Archive { get; } = archive;

    /// <summary>Reads the effective motif SFF and its embedded AIR actions, including motif-relative ZIP assets.</summary>
    public static ScreenpackSprites? Load(DesktopStartupPlan startup) => Load(new ScreenpackAssets(startup));

    public static ScreenpackSprites? Load(ScreenpackAssets assets)
    {
        var startup = assets.Startup;
        string reference = "system.sff";
        ApplySection("Files");
        if (startup.Language.Length != 0) ApplySection($"{startup.Language}.Files");
        if (string.IsNullOrWhiteSpace(reference)) return null;

        var archive = assets.ReadSpriteArchive(reference);
        var actions = AirActionTable.Read(startup.MotifPath, DesktopMotifFile.Read(startup.ContentRoot, startup.MotifPath));
        return new(archive, actions);

        void ApplySection(string section)
        {
            foreach (var (key, value) in startup.Motif.SectionEntries(section))
                if (key.Equals("spr", StringComparison.OrdinalIgnoreCase)) reference = value;
        }
    }

    /// <summary>Returns the length of one AIR playback, with a held frame counted as one tick.</summary>
    public int AnimationLength(int animation) => actions?.Find(animation)?.CreateCursor().PlaybackLength ?? 0;

    /// <summary>
    /// Tick zero samples the first presented frame. A missing action uses the configured stand-in sprite.
    /// A resolved action can have a frame with no sprite. Null means the style has no available art.
    /// </summary>
    public ScreenpackSpriteFrame? Sample(ScreenpackSpriteStyle style, int tick, bool airTransform = false) =>
        Sample(style, tick, airTransform, phantomPixel: false);

    /// <summary>Samples extended AIR geometry and the extra pixel offset on storyboard H/V flips.</summary>
    public ScreenpackSpriteFrame? SampleStoryboard(ScreenpackSpriteStyle style, int tick) =>
        Sample(style, tick, airTransform: true, phantomPixel: true);

    private ScreenpackSpriteFrame? Sample(ScreenpackSpriteStyle style, int tick, bool airTransform, bool phantomPixel)
    {
        AirElement? element = null;
        var display = AirDisplay.Default;
        var offset = Vector2.Zero;
        if (actions?.Find(style.Animation) is { } action && style.Animation >= 0)
        {
            if (!timelines.TryGetValue(style.Animation, out var timeline))
            {
                timeline = new(action);
                timelines.Add(style.Animation, timeline);
            }
            var sample = timeline.Sample(Math.Max(tick, 0));
            element = sample.Element;
            if (element is null || element.Duration == 0) return default(ScreenpackSpriteFrame);
            offset = new(element.OffsetX, element.OffsetY);
            if (airTransform)
            {
                display = element.Display;
                var nextIndex = sample.ElementIndex + 1;
                var next = action.Elements[nextIndex < action.Elements.Count ? nextIndex : action.LoopStart];
                if (element.Duration > 0 && sample.ElementTime > 0)
                {
                    float ratio = (float)sample.ElementTime / element.Duration;
                    if (next.InterpolateInto.HasFlag(AirInterpolation.Offset))
                        offset = Vector2.Lerp(offset, new(next.OffsetX, next.OffsetY), ratio);
                    if (next.InterpolateInto.HasFlag(AirInterpolation.Scale))
                        display = display with { Scale = Vector2.Lerp(display.Scale, next.Display.Scale, ratio) };
                    if (next.InterpolateInto.HasFlag(AirInterpolation.Angle))
                        display = display with { Angle = display.Angle + (next.Display.Angle - display.Angle) * ratio };
                    if (next.InterpolateInto.HasFlag(AirInterpolation.Blend))
                        display = display with
                        {
                            Blend = display.Blend == AirBlend.Opaque ? next.Display.Blend : display.Blend,
                            SourceAlpha = InterpolateAlpha(display.SourceAlpha, next.Display.SourceAlpha, ratio),
                            DestinationAlpha = InterpolateAlpha(display.DestinationAlpha, next.Display.DestinationAlpha, ratio)
                        };
                }
                // Storyboards enable this after loading their AIR table. Apply it after
                // offset interpolation and before multiplying by the signed base scale.
                if (phantomPixel)
                    offset -= new Vector2(element.FlipX ? 1 : 0, element.FlipY ? 1 : 0);
            }
        }

        int group = unchecked((ushort)(element?.Group ?? style.Group));
        int number = unchecked((ushort)(element?.Number ?? style.Number));
        var sprite = number == ushort.MaxValue ? null : Archive.Find(group, number);
        if (sprite is null) return element is null ? null : default(ScreenpackSpriteFrame);

        // Ikemen applies Facing to the authored X scale before the AIR flip multiplies it.
        Vector2 scale = style.Scale;
        if (style.Facing is -1 or 1) scale.X = Math.Abs(scale.X) * style.Facing;
        if (element?.FlipX == true) scale.X = -scale.X;
        if (element?.FlipY == true) scale.Y = -scale.Y;
        var axes = new Vector2(sprite.AxisX, sprite.AxisY);
        var pivot = style.Offset + offset * scale;
        if (!airTransform)
            return new ScreenpackSpriteFrame(sprite, style.Offset + (offset - axes) * scale, scale) { RotationPivot = pivot };
        var displayedScale = scale * display.Scale;
        return new ScreenpackSpriteFrame(sprite, pivot - axes * displayedScale, displayedScale)
        {
            RotationPivot = pivot,
            Display = display
        };

        static int InterpolateAlpha(int start, int end, float ratio) => (int)(start + (end - start) * ratio);
    }

    private sealed class ActionTimeline
    {
        private readonly AirAction action;
        private readonly bool regularLoop;
        private readonly int heldFrom;
        private AirCursor cursor;
        private int sampledTick = -1;

        public ActionTimeline(AirAction action)
        {
            this.action = action;
            cursor = action.CreateCursor();
            regularLoop = action.TotalTime > 0 && action.LoopTime > 0 &&
                action.Elements.All(element => element.Duration >= 0);
            heldFrom = FindHoldTick(action);
        }

        public AirFrameSample Sample(int tick)
        {
            if (heldFrom >= 0) tick = Math.Min(tick, heldFrom);
            if (regularLoop && tick >= action.TotalTime)
                tick = action.TotalTime - action.LoopTime + (tick - action.TotalTime) % action.LoopTime;

            if (tick < sampledTick)
            {
                cursor = action.CreateCursor();
                sampledTick = -1;
            }
            while (sampledTick < tick)
            {
                cursor.Advance();
                sampledTick++;
            }
            return cursor.Presented;
        }

        private static int FindHoldTick(AirAction action)
        {
            if (action.Elements.Count == 0 || action.Elements[^1].Duration != -1) return -1;
            int hold = 0;
            for (int i = 0; i < action.Elements.Count - 1; i++)
            {
                int duration = action.Elements[i].Duration;
                if (duration <= 0 || duration > int.MaxValue - hold) return -1;
                hold += duration;
            }
            return hold;
        }
    }
}
