// Ikemen GO v1.0.0 char.go AfterImage.setup, recAfterImg and recAndCue.
using System;
using System.Collections.Generic;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.States;

internal readonly record struct AfterImageDefinition(int Time, int Length, int TimeGap, int FrameGap,
    FighterPaletteEffect Palette, PaletteEffectRgb PostBright, PaletteEffectRgb Add, CombatVector Multiply,
    AfterImageBlend? Blend, int InvertBlend, bool IgnoreHitPause);

internal readonly record struct AfterImagePose(int Action, int Element, int AnimationSlot, CombatVector Position,
    float SpriteStageScale, int Facing, int Layer, int Priority, AfterImageBlend Blend, bool Visible,
    bool IgnoreSuperPauseDarkening, SpritePaletteMap? PaletteRemap, FighterDrawScale? DrawScale,
    FighterDrawAngles? DrawAngles, SpriteNumber? SpriteRemap, int? ForeignSpriteSlot, FighterDrawScale? SpriteAirOffsetScale,
    FighterSpriteTransform? SpriteTransform, bool FightFxArt, bool DrawUnder);

internal sealed class AfterImageHistory
{
    private readonly AfterImageDefinition definition;
    private AfterImagePose[] poses;
    private readonly FighterPaletteEffect[] palettes;
    private int next, recorded, restGap, time;
    private long elapsed;

    internal AfterImageHistory Copy()
    {
        var copy = (AfterImageHistory)MemberwiseClone();
        copy.poses = (AfterImagePose[])poses.Clone();
        return copy;
    }

    internal AfterImageHistory(AfterImageDefinition definition)
    {
        this.definition = definition;
        time = definition.Time;
        poses = new AfterImagePose[Math.Max(1, definition.Length)];
        palettes = new FighterPaletteEffect[poses.Length];
        palettes[0] = definition.Palette;
        for (int i = 1; i < palettes.Length; i++)
        {
            var last = palettes[i - 1];
            var mul = last.Multiply;
            palettes[i] = last with
            {
                Add = last.Add.Add(definition.Add).Add(i == 1 ? definition.PostBright : default),
                Multiply = new((int)(mul.Red * definition.Multiply.X), (int)(mul.Green * definition.Multiply.Y),
                    (int)(mul.Blue * definition.Multiply.Z)),
            };
        }
    }

    internal bool Active => time != 0 && definition.TimeGap is >= 1 and <= 32767 &&
        definition.FrameGap is >= 1 and <= 32767 &&
        (time < 0 || elapsed < (long)definition.TimeGap * definition.Length + time - 1);

    internal void SetTime(int ticks)
    {
        time = ticks == 1 ? 0 : ticks;
        elapsed = 0;
    }

    internal IReadOnlyList<AfterImageFrame>? Tick(AfterImagePose current, bool activeAction, bool paused, int limit)
    {
        List<AfterImageFrame>? drawn = null;
        int end = Math.Min(recorded, definition.Length);
        var gap = definition.FrameGap;
        int counted = 0;
        for (int back = gap; back <= end && counted < limit; back += gap)
        {
            int index = (next - back + poses.Length) % poses.Length;
            var pose = poses[index];
            if (pose.Priority >= current.Priority)
                poses[index] = pose = pose with { Priority = unchecked(current.Priority - 2) };
            if (time >= 0 && elapsed / definition.TimeGap - back >= (time - 2) / definition.TimeGap + 1)
                continue;
            counted++;
            if (!pose.Visible || pose.Layer is < -1 or > 1) continue;
            int step = back / gap - 1;
            (drawn ??= []).Add(new(pose.Action, pose.Element, pose.AnimationSlot, pose.Position, pose.SpriteStageScale,
                pose.Facing, pose.Layer, unchecked(pose.Priority - step), palettes[step], definition.Blend ?? pose.Blend,
                definition.InvertBlend)
            {
                IgnoreSuperPauseDarkening = pose.IgnoreSuperPauseDarkening,
                DrawUnder = pose.DrawUnder,
                PaletteRemap = pose.PaletteRemap,
                FightFxArt = pose.FightFxArt,
                ForeignSpriteSlot = pose.ForeignSpriteSlot,
                SpriteAirOffsetScale = pose.SpriteAirOffsetScale,
                SpriteRemap = pose.SpriteRemap,
                DrawScale = pose.DrawScale,
                DrawAngles = pose.DrawAngles,
                SpriteTransform = pose.SpriteTransform,
            });
        }

        if (activeAction || paused && definition.IgnoreHitPause)
        {
            if (restGap <= 0)
            {
                poses[next] = current with { Priority = unchecked(current.Priority - 2) };
                next = (next + 1) % poses.Length;
                recorded = Math.Min(recorded + 1, poses.Length);
                restGap = definition.TimeGap;
            }
            restGap--;
            elapsed++;
        }
        return drawn?.AsReadOnly();
    }
}

public sealed partial class FighterStateMachine
{
    private AfterImageHistory? afterImage;
    internal IReadOnlyList<AfterImageFrame>? PresentedAfterImages { get; private set; }

    private void RunAfterImageController(StateController controller)
    {
        var parameters = controller.Parameters;
        if (ResolveControllerTarget(parameters) is not { } target) return;
        if (controller.AfterImage is { } create)
            target.afterImage = new(create(this));
        else if (target.afterImage is { } effect)
        {
            var time = parameters.GetValueOrDefault("time") ?? parameters.GetValueOrDefault("value");
            effect.SetTime(time?.Invoke(this).Integer ?? 0);
        }
    }

    internal void AdvanceAfterImages(CombatVector stagePosition, float spriteStageScale, float stageScale, bool activeAction, int limit)
    {
        if (afterImage is not { Active: true } trail)
        {
            afterImage = null;
            PresentedAfterImages = null;
            return;
        }

        var sample = PresentedAnimation;
        var element = sample?.Element;
        // The trail's own blend wins. Its default uses recorded AIR, independently of the body's Trans.
        var display = sample?.GetVisualPose().Display ?? AirDisplay.Default;
        var kind = display.Blend switch
        {
            AirBlend.Add => AfterImageBlendKind.Add,
            AirBlend.Subtract => AfterImageBlendKind.Subtract,
            AirBlend.SubtractAdd => AfterImageBlendKind.SubtractAdd,
            _ => AfterImageBlendKind.Opaque,
        };
        var current = new AfterImagePose(PausedDrawAction ?? ActionNumber, sample?.ElementIndex ?? 0,
            PresentedFightFx ? 0 : PresentedAnimationOwner.PlayerNumber, stagePosition, spriteStageScale, Facing, SpriteLayer,
            unchecked(SpritePriority + (int)(MatchPosition.Z * LocalScale)),
            new(kind, display.SourceAlpha, display.DestinationAlpha),
            element is { IsBlankSprite: false }, IgnoreSuperPauseDarkening, PresentedFightFx ? null : PresentedSpritePaletteRemap, PresentedDrawScale,
            PresentedDrawAngles, sample?.SpriteRemap,
            PresentedSpriteOwner.PlayerNumber == PlayerNumber ? null : PresentedSpriteOwner.PlayerNumber, PresentedAirOffsetScale,
            SampleSpriteTransform(stageScale, DepthScale), PresentedFightFx, DrawUnder);
        PresentedAfterImages = trail.Tick(current, activeAction, !PausedByController && HitPauseTime > 0, limit);
    }
}
