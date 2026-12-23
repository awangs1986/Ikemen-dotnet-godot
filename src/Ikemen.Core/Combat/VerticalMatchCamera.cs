// Ikemen GO v1.0.0 camera.go Camera.Init, Camera.action (Fighting_View), and Camera.Update.
// See ../THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.Combat;

internal sealed record StageVerticalCameraSettings
{
    internal int Start { get; init; }
    internal int BoundHigh { get; init; }
    internal int BoundLow { get; init; }
    internal float Follow { get; init; } = .2f;
    internal int FloorTension { get; init; }
    internal int TensionHigh { get; init; }
    internal bool TensionEnabled { get; init; }
    internal int TensionLow { get; init; }
    internal float FollowZoomDelta { get; init; }
    internal float BoundHighZoomDelta { get; init; }
    internal float ScrollSpeed { get; init; } = 1;
    internal bool LowestCap { get; init; }
    internal bool AnchorBottom { get; init; }
}

internal sealed class VerticalMatchCamera
{
    private MatchStage stage;
    private StageVerticalCameraSettings settings => stage.VerticalCamera;
    private readonly float width, stageScale, heightScale;
    private float aspectCorrection;
    private float groundOffset, zoomAnchorCorrection;
    private float unbounded, lastHighest, lastLowest;

    internal VerticalMatchCamera(MatchStage stage, float width, float displayHeight, float previousGround = 0)
    {
        this.stage = stage;
        this.width = width;
        stageScale = width / stage.Width;
        heightScale = displayHeight / FightAspect.LogicHeight;
        aspectCorrection = FightAspect.AspectCorrection(width, stage);
        groundOffset = previousGround;
        Position = unbounded = settings.Start * stageScale;
        ScreenPosition = Position - GroundLevel / stage.CameraStartZoom;
    }

    internal float Position { get; private set; }
    internal float ScreenPosition { get; private set; }
    internal float ZoomAnchorCorrection => zoomAnchorCorrection;
    internal float GroundLevel => groundOffset - aspectCorrection - zoomAnchorCorrection;
    internal float? ScriptPositionOverride { get; set; }
    internal float ScriptPosition => (ScriptPositionOverride ?? Position) + aspectCorrection + zoomAnchorCorrection;
    // Negative follow forces tension in the *camera copy* only. StageVar
    // retains the switch and both thresholds even when temporarily disabled.
    internal bool UsesTension => settings.TensionEnabled || settings.Follow < 0;

    internal void ApplyStage(MatchStage current, bool initializing)
    {
        stage = current;
        aspectCorrection = FightAspect.AspectCorrection(width, current);
        zoomAnchorCorrection = 0;
        // ModifyStageVar replaces the embedded stageCamera, not Camera.Pos or ScreenPos.
        if (!initializing) unbounded = lastHighest = lastLowest = 0;
    }

    internal VerticalMatchCamera Copy() => (VerticalMatchCamera)MemberwiseClone();
    internal VerticalMatchCamera NextRound(MatchStage current) =>
        new(current, width, heightScale * FightAspect.LogicHeight, groundOffset);

    internal float TrackAndLimitZoom(float? highest, float? lowest, float maxZoom)
    {
        lastHighest = highest ?? lastHighest;
        lastLowest = lowest ?? lastLowest;
        if (!UsesTension) return maxZoom;
        float lowestActor = lastLowest;
        if (settings.LowestCap)
        {
            lowestActor = Math.Max(lowestActor, settings.BoundHigh * stageScale -
                (FightAspect.LogicHeight - GroundLevel - settings.TensionLow) / stage.CameraZoomOut);
        }
        float upper = lastHighest - settings.TensionHigh * stageScale;
        float lower = lowestActor + settings.TensionLow * stageScale;
        return Math.Min(Math.Max(FightAspect.LogicHeight / (lower - upper), stage.CameraZoomOut), maxZoom);
    }

    internal void Update(float previousScale, float targetScale, float scale, bool snap)
    {
        float newY = Position / previousScale;
        if (UsesTension)
        {
            float target = GroundLevel / targetScale + (lastHighest - settings.TensionHigh * stageScale);
            newY = FollowTension(target, snap);
        }
        else
        {
            float follow = Math.Max(settings.Follow, 0) +
                (targetScale - stage.CameraZoomOut) * Math.Max(settings.FollowZoomDelta, 0);
            float target = (lastHighest + settings.FloorTension * stageScale) * follow;
            newY = FollowHighest(newY, target, follow, snap);
        }

        float change = newY - Position;
        if (Math.Abs(change) >= .00005f && settings.ScrollSpeed is >= 0 and < 1)
            newY = Position + change * settings.ScrollSpeed;
        Position = BoundPosition(newY, scale) * scale;
        UpdateScreenPosition(scale);
    }

    internal void UpdateScriptView(float y, bool freeView)
    {
        Position = y;
        if (freeView) unbounded = y;
        UpdateScreenPosition(1);
    }

    internal void RefreshFrozenProjection(float scale) => UpdateScreenPosition(scale);

    private void UpdateScreenPosition(float scale)
    {
        ScriptPositionOverride = null;
        // Init uses the previous ground. Update installs the current stage ground after tracking.
        groundOffset = stage.GroundLine * stageScale;
        if (settings.AnchorBottom)
        {
            float bottom = FightAspect.LogicHeight + aspectCorrection;
            zoomAnchorCorrection = groundOffset - (bottom - (bottom - groundOffset) * scale);
        }
        ScreenPosition = Position - GroundLevel / (stage.DepthPerspective.TopScale * scale);
    }

    private float FollowTension(float target, bool snap)
    {
        if (snap) return unbounded = target;
        float tolerance = width / 320 * 2.5f;
        for (int pass = 0; pass < 3; pass++)
        {
            unbounded = (unbounded + target) * .5f;
            float difference = target - unbounded;
            if (Math.Abs(difference) < tolerance) return unbounded = target;
            unbounded += difference > tolerance ? tolerance : -tolerance;
        }
        return unbounded;
    }

    private float FollowHighest(float newY, float target, float follow, bool snap)
    {
        if (snap) return unbounded = target;
        float threshold = width / 320 * 5.5f;
        float step = width / 320 * .5f;
        for (int pass = 0; pass < 3; pass++)
        {
            unbounded = unbounded * .85f + target * .15f;
            if (Math.Abs(target - unbounded) * heightScale < 1) unbounded = target;
            if (Math.Abs(newY - unbounded) < threshold) newY = unbounded;
            else if (newY > unbounded)
            {
                newY -= step;
                newY -= (newY - unbounded) * follow / 10;
            }
            else
            {
                newY += step;
                newY += (unbounded - newY) * follow / 10;
            }
        }
        return newY;
    }

    private float BoundPosition(float y, float scale)
    {
        float high = settings.BoundHigh * stageScale;
        float low = Math.Max(settings.BoundHigh, settings.BoundLow) * stageScale;
        if (settings.BoundHighZoomDelta > 0)
        {
            float top = high - GroundLevel / stage.CameraZoomOut;
            high += ((top + GroundLevel / scale) - high - zoomAnchorCorrection / scale) /
                settings.BoundHighZoomDelta;
        }
        return Math.Min(Math.Max(y, high), low);
    }
}
