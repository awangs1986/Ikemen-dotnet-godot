// Ikemen GO v1.0.0: system.go applyFightAspect and camera.go Camera.Reset.
// See ../THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.Combat;

/// <summary>Fight viewport aspect and the stage's vertical displacement in stage coordinates.</summary>
public readonly record struct FightAspect(float Ratio, float StageTop)
{
    internal const float LogicHeight = 240;

    public static FightAspect Resolve((int Width, int Height) configured, float motifAspect, MatchStage stage)
    {
        float aspect = configured switch
        {
            { Width: < 0, Height: < 0 } => stage.Width / (float)stage.Height,
            { Width: > 0, Height: > 0 } => configured.Width / (float)configured.Height,
            _ => motifAspect
        };
        float width = LogicHeight * aspect;
        return new(aspect, AspectCorrection(width, stage) / (width / stage.Width));
    }

    internal static float AspectCorrection(float gameWidth, MatchStage stage)
    {
        const float height = LogicHeight;
        float scale = gameWidth / stage.Width;
        float stageHeight = stage.Height * scale;
        float difference = stageHeight - height;
        if (difference < 0)
            return Math.Min(0, difference + Math.Min(-difference / 2, stage.OverdrawLow * scale));
        if (difference == 0) return 0;

        difference = MathF.Ceiling(stageHeight) - height;
        int cutLow = stage.CutLow == int.MinValue ? (int)(stage.Height - stage.GroundLine - stage.Height * .05f) : stage.CutLow;
        if (stage.CutHigh + (long)cutLow <= 0) return difference;
        float scaledHigh = MathF.Ceiling(stage.CutHigh * scale);
        float scaledLow = MathF.Ceiling(cutLow * scale);
        float stageTop = scaledHigh * difference / (scaledHigh + scaledLow);
        return difference - stageTop <= cutLow ? stageTop : difference - scaledLow;
    }
}
