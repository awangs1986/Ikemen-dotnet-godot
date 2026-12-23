// Ikemen GO v1.0.0 camera.go Camera.Reset/Init, Camera.action (Fighting_View)
// and system.go System.action. See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

internal enum CameraView { Fighting, Follow, Free }

internal readonly record struct CameraTracking(float Left, float Right, float Velocity);

/// <summary>Fighting-view camera with horizontal tracking and shared zoom in game coordinates.</summary>
internal sealed class HorizontalMatchCamera
{
    internal HorizontalMatchCamera Copy()
    {
        var copy = (HorizontalMatchCamera)MemberwiseClone();
        copy.Vertical = Vertical.Copy();
        return copy;
    }

    // A match and its actors read one immutable value. A branch can replace it
    // without editing the definition or leaking writes through a rollback fork.
    internal MatchStage Stage { get; set; }
    private readonly float width;
    private readonly float stageScale;
    private readonly float half;
    private float minLeft;
    private float maxRight;
    private float stageEdgeLeft, stageEdgeRight;
    private float zoomBoundLeft, zoomBoundRight;
    private float insetLeft, insetRight;
    private float tension, speed;
    private bool autoCenter;
    private bool roundCenterToQuarter;
    private float minimumZoom, maximumZoom, zoomInDelayRemaining;
    private bool snap = true;
    // A copied stageCamera resets the tracking extrema for this tick. Preserve
    // System.action's quotient before the first edit, even if more controllers run.
    private float? zoomBeforeStageReset;
    private float scale = 1;
    private float lastTrackedLeft, lastTrackedRight;

    private int BoundLeft => Stage.CameraLeft;
    private int BoundRight => Stage.CameraRight;
    internal float Center { get; private set; }
    internal float? ScriptCenterOverride { get; set; }
    internal CameraView View { get; private set; }
    internal FighterStateMachine? FollowTarget { get; set; }

    internal void SetView(CameraView view, FighterStateMachine caller)
    {
        View = view;
        if (view == CameraView.Follow) FollowTarget = caller;
    }

    internal bool Tracks(FighterStateMachine actor) =>
        View == CameraView.Fighting || View == CameraView.Follow && ReferenceEquals(FollowTarget, actor);
    internal VerticalMatchCamera Vertical { get; private set; }
    // Camera.Init uses the starting zoom until Camera.Update applies the stage base scale.
    internal float Scale { get; private set; }
    internal float NormalizedScale => Scale / BaseScale;
    // Camera.Reset copies the stage camera. Editing scaling.* alone changes
    // actor perspective immediately, not the camera's own base scale.
    internal float BaseScale { get; private set; }
    internal CombatDepth DepthBounds { get; private set; }
    internal bool DepthEnabled => DepthBounds.Top != DepthBounds.Bottom;

    // System.action samples Z limits before any controllers run. Do not
    // resample on Camera.Reset or presentation-only camera updates.
    internal void BeginDepthTick()
    {
        DepthBounds = new(Stage.TopBound * stageScale, Stage.BottomBound * stageScale);
        zoomBeforeStageReset = null;
    }
    internal float HalfWidth => half;
    internal float ZoomEffectMinimumScale { get; private set; }

    internal float BoundZoomEffectX(float zoom, float x) =>
        CameraZoomEffect.Clamp(x, zoomBoundLeft - half + half / zoom, zoomBoundRight + half - half / zoom);
    internal float ViewLeft => Center - half / scale;
    internal float ViewWidth => width / scale;
    internal float ViewRight => ViewLeft + ViewWidth;
    // Tracking uses normalized zoom. Camera.setScreenPos and System.action use physical scale.
    // Camera.setScreenPos applies stage motion to screen coordinates but
    // System.action adds it back for player bounds. Keep tracking independent.
    internal StageBackgroundPoint StageMotion { get; set; }
    internal float OffsetX => StageMotion.X * stageScale * NormalizedScale;
    internal float OffsetY => StageMotion.Y * stageScale * NormalizedScale;
    internal float ScreenLeft => Center - half / Scale;
    internal float PlayerMin { get; private set; }
    internal float PlayerMax { get; private set; }

    internal HorizontalMatchCamera(MatchStage stage, float gameWidth, float displayHeight)
        : this(stage, gameWidth, new VerticalMatchCamera(stage, gameWidth, displayHeight)) { }

    private HorizontalMatchCamera(MatchStage stage, float gameWidth, VerticalMatchCamera vertical)
    {
        Stage = stage;
        Vertical = vertical;
        width = gameWidth;
        half = width / 2;
        stageScale = width / stage.Width;
        BeginDepthTick();
        Center = stage.CameraStart * stageScale;
        Scale = stage.CameraStartZoom;
        ApplyStageBounds(initializing: true);
        scale = NormalizedScale;
        zoomInDelayRemaining = stage.CameraZoomInDelay;
        UpdatePlayerLimits();
    }

    internal HorizontalMatchCamera NextRound() => new(Stage, width, Vertical.NextRound(Stage))
    {
        FollowTarget = FollowTarget,
        // cam.Init runs before stage.reset at a round boundary.
        StageMotion = StageMotion
    };

    internal void ApplyStageBounds(bool initializing = false)
    {
        var stage = Stage;
        // ModifyStageVar copies the stage camera before Reset. Only Init (at
        // round start) seeds the live delay counter and installs startzoom.
        zoomInDelayRemaining = 0;
        // Camera.Reset and Camera.action always use the stage limits. In this
        // path Config.ZoomActive only controls System.action's final X precision.
        minimumZoom = stage.CameraZoomOut;
        maximumZoom = Math.Max(stage.CameraZoomIn, minimumZoom);
        roundCenterToQuarter = !stage.CameraZoomEnabled ||
            (maximumZoom == 1 && minimumZoom == 1 && !stage.CameraAutoZoom);
        if (!initializing) zoomBeforeStageReset ??= PreviousZoom();
        BaseScale = stage.DepthPerspective.TopScale;
        insetLeft = stage.ScreenLeft * stageScale;
        insetRight = stage.ScreenRight * stageScale;
        tension = Math.Max(0, stage.CameraTension * stageScale);
        speed = Math.Clamp(stage.CameraTensionVelocity, 0, 20);
        autoCenter = stage.CameraAutoCenter;
        float limitHalfWidth = stage.CameraAutoZoom ? half : half / minimumZoom;
        minLeft = BoundLeft * stageScale - limitHalfWidth;
        maxRight = BoundRight * stageScale + limitHalfWidth;
        // ModifyStageVar copies the stageCamera AFTER ResetTracking. Its default
        // extrema (and previous tracking values) are zero, not the usual sentinels.
        if (!initializing)
        {
            snap = false;
            lastTrackedLeft = lastTrackedRight = 0;
        }
        float zoomOut = stage.CameraZoomOut;
        float margin = stage.CameraAutoZoom ? 0
            : ((1 - zoomOut) * 100 * zoomOut) * (1 / zoomOut) * (1 / zoomOut) * 1.6f * (width / 320);
        zoomBoundLeft = (BoundLeft - stage.CameraStart) * stageScale - margin;
        zoomBoundRight = (BoundRight - stage.CameraStart) * stageScale + margin;
        float minimumFit = width / (width - zoomBoundLeft + zoomBoundRight);
        if (stage.CameraAutoZoom)
        {
            var settings = stage.VerticalCamera;
            float boundHigh = settings.Follow > 0
                ? Math.Min(0, settings.BoundHigh * stageScale + FightAspect.LogicHeight +
                    FightAspect.AspectCorrection(width, stage) - stage.Height * stageScale)
                : 0;
            if (settings.BoundHigh > 0) boundHigh += settings.BoundHigh * stageScale;
            minimumFit = Math.Max(minimumFit, FightAspect.LogicHeight / (240 - Math.Min(0, boundHigh)));
        }
        ZoomEffectMinimumScale = Math.Max(zoomOut, Math.Min(Math.Max(stage.CameraZoomIn, zoomOut), minimumFit));
        if (stage.CameraAutoZoom)
        {
            minimumZoom = ZoomEffectMinimumScale;
            // The adjusted minimum and high bound are camera-private. StageVar
            // and the next reset still read the unadjusted stage definition.
            int extraHigh = (int)(((1 - minimumZoom) * 100) * (1 / minimumZoom) * 2.2f / stageScale);
            stage = stage with
            {
                CameraZoomOut = minimumZoom,
                VerticalCamera = stage.VerticalCamera with { BoundHigh = stage.VerticalCamera.BoundHigh + extraHigh }
            };
        }
        Vertical.ApplyStage(stage, initializing);
        float halfAtBaseScale = half / BaseScale;
        float start = stage.CameraStart * stageScale;
        stageEdgeLeft = (BoundLeft - stage.CameraStart) * stageScale - margin - halfAtBaseScale + start;
        stageEdgeRight = (BoundRight - stage.CameraStart) * stageScale + margin + halfAtBaseScale + start;
    }

    internal (float Left, float Right) StageEdges(float characterScale) =>
        (stageEdgeLeft / characterScale + insetLeft / characterScale,
            stageEdgeRight / characterScale - insetRight / characterScale);

    private float PreviousZoom() => BaseScale > 0 && Scale > 0 ? NormalizedScale : scale;

    // Even when Camera.action returns early, System.action refreshes the projection
    // using the old pose; do not integrate tracking or consume a pending snap.
    internal void RefreshFrozenProjection()
    {
        scale = zoomBeforeStageReset ?? PreviousZoom();
        zoomBeforeStageReset = null;
        ScriptCenterOverride = null;
        Center = RoundCenter(Center);
        Scale = BaseScale * scale;
        Vertical.RefreshFrozenProjection(scale);
        UpdatePlayerLimits();
    }

    internal void Update(CameraTracking? leftEdge, CameraTracking? rightEdge, float? highest, float? lowest)
    {
        float priorZoom = zoomBeforeStageReset ?? PreviousZoom();
        if (zoomBeforeStageReset.HasValue)
        {
            zoomBeforeStageReset = null;
            if (leftEdge is not { Left: < 0 }) leftEdge = new(0, 0, 0);
            if (rightEdge is not { Right: > 0 }) rightEdge = new(0, 0, 0);
            highest = Math.Min(highest ?? 0, 0);
            lowest = Math.Max(lowest ?? 0, 0);
        }
        if (View != CameraView.Fighting)
        {
            // Camera.action reads the followed character's raw position, without applying its local scale.
            float x = ScriptCenterOverride ?? Center;
            float y = Vertical.ScriptPositionOverride ?? Vertical.Position;
            if (View == CameraView.Follow && FollowTarget is { } target)
            {
                x = target.MatchPosition.X;
                y = target.MatchPosition.Y * (float)Math.Pow(Stage.VerticalCamera.Follow,
                    Math.Min(1, 1 / (float)Math.Pow(Scale, 4)));
            }
            scale = 1;
            Scale = BaseScale;
            snap = false;
            Center = RoundCenter(x);
            ScriptCenterOverride = null;
            Vertical.UpdateScriptView(y, View == CameraView.Free);
            UpdatePlayerLimits();
            return;
        }

        // Fighting_View uses the positions taken at the start of System.action.
        ScriptCenterOverride = null;
        // Char.track uses strict comparison, preserving the first actor's velocity on a tie.
        // Camera.SaveRestoreTracking retains the last extents and zeros their velocities when neither tracks.
        float leftVelocity = 0, rightVelocity = 0;
        if (leftEdge is { } left && rightEdge is { } right)
        {
            (lastTrackedLeft, leftVelocity) = (left.Left, left.Velocity);
            (lastTrackedRight, rightVelocity) = (right.Right, right.Velocity);
        }
        // System.action derives the previous normalized zoom from physical Camera.Scale on
        // every tick, including Camera.Init. Reusing the last quotient can change edge clamps.
        scale = priorZoom;
        float oldLeft = Center - half / scale, oldRight = Center + half / scale;
        float targetLeft = oldLeft, targetRight = oldRight;
        if (autoCenter)
        {
            targetLeft = Math.Min(Math.Max((lastTrackedLeft + lastTrackedRight) / 2 - half / scale, minLeft), maxRight - width / scale);
            targetRight = targetLeft + width / scale;
        }
        if (lastTrackedLeft < targetLeft + tension)
        {
            float delta = targetLeft - Math.Max(lastTrackedLeft - tension, minLeft);
            targetLeft = Math.Max(lastTrackedLeft - tension, minLeft);
            targetRight = Math.Max(oldRight - delta, Math.Min(lastTrackedRight + tension, maxRight));
        }
        else if (lastTrackedRight > targetRight - tension)
        {
            float delta = targetRight - Math.Min(lastTrackedRight + tension, maxRight);
            targetRight = Math.Min(lastTrackedRight + tension, maxRight);
            targetLeft = Math.Min(oldLeft - delta, Math.Max(lastTrackedLeft - tension, minLeft));
        }

        if (width / (targetRight - targetLeft) < minimumZoom)
        {
            float leftPressure = Math.Max(targetLeft + tension - lastTrackedLeft, 0);
            float rightPressure = Math.Max(lastTrackedRight - (targetRight - tension), 0);
            float excess = 2 * ((targetRight - targetLeft) / 2 - half / minimumZoom);
            if (leftPressure > rightPressure)
            {
                float delta = Math.Min(leftPressure - rightPressure, excess);
                targetRight -= delta;
                excess -= delta;
            }
            else if (rightPressure > leftPressure)
            {
                float delta = Math.Min(rightPressure - leftPressure, excess);
                targetLeft += delta;
                excess -= delta;
            }
            targetLeft += excess / 2;
            targetRight -= excess / 2;
            if (lastTrackedLeft - targetLeft < insetLeft)
            {
                float delta = Math.Min(insetLeft - (lastTrackedLeft - targetLeft), targetLeft - minLeft);
                if (targetRight - lastTrackedRight < insetRight)
                    delta -= Math.Min(insetRight - (targetRight - lastTrackedRight), maxRight - targetRight);
                targetLeft -= delta;
                targetRight -= delta;
            }
            else if (targetRight - lastTrackedRight < insetRight)
            {
                float delta = Math.Min(insetRight - (targetRight - lastTrackedRight), maxRight - targetRight);
                targetLeft += delta;
                targetRight += delta;
            }
        }

        float frameZoomLimit = Vertical.TrackAndLimitZoom(highest, lowest, maximumZoom);
        if (width / (targetRight - targetLeft) >= frameZoomLimit)
            zoomInDelayRemaining = Stage.CameraZoomInDelay;
        else if (zoomInDelayRemaining > 0)
            zoomInDelayRemaining--;
        else
        {
            float dl = Math.Max(lastTrackedLeft - tension - targetLeft, 0);
            float dr = Math.Min(lastTrackedRight + tension - targetRight, 0);
            float span = (targetRight + dr) - (targetLeft + dl);
            if (width / span > frameZoomLimit)
            {
                float leftCorrection = dl / (dl - dr) * (span - width / frameZoomLimit);
                float rightCorrection = dr / (dl - dr) * (span - width / frameZoomLimit);
                dl += leftCorrection;
                dr += rightCorrection;
            }
            if (width / ((targetRight + dr) - (targetLeft + dl)) > scale)
            {
                targetLeft += dl;
                targetRight += dr;
            }
            else zoomInDelayRemaining = Stage.CameraZoomInDelay;
        }

        float targetScale = Math.Min(width / (targetRight - targetLeft), frameZoomLimit);
        if (Vertical.UsesTension)
        {
            float clearance = half * (1 / minimumZoom - 1 / targetScale);
            float targetCenter = Math.Min(Math.Max((targetLeft + targetRight) / 2, BoundLeft * stageScale - clearance),
                BoundRight * stageScale + clearance);
            targetLeft = targetCenter - half / targetScale;
            targetRight = targetCenter + half / targetScale;
        }
        float newLeft = snap ? targetLeft : SmoothEdge(oldLeft, targetLeft, leftVelocity, rightVelocity);
        float newRight = snap ? targetRight : SmoothEdge(oldRight, targetRight, leftVelocity, rightVelocity);
        float previousScale = scale;
        scale = Math.Min(width / (newRight - newLeft), maximumZoom);
        ReduceZoomSpeed(ref newLeft, ref newRight, oldLeft, oldRight, previousScale);
        Scale = BaseScale * scale;
        Vertical.Update(previousScale, targetScale, scale, snap);
        snap = false;
        float center = (newLeft + newRight) / 2;
        Center = RoundCenter(center);
        UpdatePlayerLimits();
    }

    // camera.go reduceZoomSpeed: after tension smoothing, distribute the width
    // correction in proportion to each edge's movement, not around the centre.
    private void ReduceZoomSpeed(ref float left, ref float right, float oldLeft, float oldRight, float oldScale)
    {
        float factor = scale > oldScale ? Stage.CameraZoomInSpeed : Stage.CameraZoomOutSpeed;
        if (factor is < 0 or >= 1 || Math.Abs(scale - oldScale) < .0005f) return;
        float movedLeft = Math.Abs(left - oldLeft), movedRight = Math.Abs(right - oldRight);
        if (movedLeft < .00005f && movedRight < .00005f) return;

        float ratio = (oldScale + factor * (scale - oldScale)) / scale;
        float span = right - left;
        float extra = span * (1 / ratio) - span;
        left -= extra * movedLeft / (movedLeft + movedRight);
        right += extra * movedRight / (movedLeft + movedRight);

        // Screen margins first, then stage edges, finally the hard limits.
        float limitLeft = lastTrackedLeft - insetLeft, limitRight = lastTrackedRight + insetRight;
        if (left > limitLeft) { right += limitLeft - left; left = limitLeft; }
        if (right < limitRight) { left += limitRight - right; right = limitRight; }
        if (left < minLeft) { right += minLeft - left; left = minLeft; }
        if (right > maxRight) { left += maxRight - right; right = maxRight; }
        left = Math.Max(minLeft, left);
        right = Math.Min(maxRight, right);
        scale = Math.Max(Math.Min(width / (right - left), maximumZoom), minimumZoom);
    }

    private float RoundCenter(float center) => roundCenterToQuarter
        ? (float)(Math.Ceiling((double)center * 4 - .5) / 4)
        : center;

    private float SmoothEdge(float old, float target, float leftVelocity, float rightVelocity)
    {
        float edge = old;
        float step = width / 3200 * speed;
        for (int i = 0; i < 3; i++)
        {
            edge += (target - edge) * .05f * speed;
            float difference = target - edge;
            if (Math.Abs(difference) <= step) edge = target;
            else edge += difference > 0 ? step : -step;
            if (edge - old > 0 && edge - old < rightVelocity) edge = Math.Min(old + rightVelocity, target);
            else if (edge - old < 0 && edge - old > leftVelocity) edge = Math.Max(old + leftVelocity, target);
        }
        return edge;
    }

    private void UpdatePlayerLimits()
    {
        PlayerMin = ScreenLeft + insetLeft;
        PlayerMax = ScreenLeft + width / Scale - insetRight;
        if (PlayerMin > PlayerMax) PlayerMin = PlayerMax = (PlayerMin + PlayerMax) / 2;
        if (Math.Abs(maxRight - PlayerMax) < .0001f) PlayerMax = maxRight;
        if (Math.Abs(minLeft - PlayerMin) < .0001f) PlayerMin = minLeft;
    }
}
