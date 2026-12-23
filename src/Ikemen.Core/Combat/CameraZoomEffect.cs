// Ikemen GO v1.0.0 system.go ZoomEffect and bytecode.go zoom.Run.
using System;

namespace Ikemen.Core.Combat;

/// <summary>Camera passed to the draw paths, in stage coordinates.</summary>
public readonly record struct CombatDrawCamera(float X, float Y, float Scale, float BaseScale = 1)
{
    public float WorldScale => Scale * BaseScale;
}

internal sealed class CameraZoomEffect
{
    private const float SnapThreshold = .001f;
    private bool active;
    private float scale = 1;
    private CombatVector position;
    private bool cameraBound = true;
    private bool stageBound = true;

    internal int Time { get; private set; }
    internal float Lag { get; private set; }
    internal float EndLag { get; private set; }
    internal float CurrentScale { get; private set; } = 1;
    internal CombatVector CurrentPosition { get; private set; }

    internal CameraZoomEffect Copy() => (CameraZoomEffect)MemberwiseClone();

    internal void SetCameraBound(bool value) => cameraBound = value;
    internal void SetStageBound(bool value) => stageBound = value;

    internal void Start(CombatVector target, float targetScale, float lag, float endLag, int time)
    {
        position = target;
        scale = targetScale;
        Lag = lag;
        EndLag = endLag;
        Time = time;
        active = true;
    }

    internal void Clear()
    {
        active = false;
        Time = 0;
        position = CurrentPosition = default;
        scale = CurrentScale = 1;
        Lag = EndLag = 0;
        cameraBound = stageBound = true;
    }

    internal void Advance()
    {
        if (!active) return;
        bool holding = Time > 0;
        var target = holding ? position : default;
        float targetScale = holding ? scale : 1;
        float lag = holding ? Lag : EndLag;
        if (holding) Time--;

        if (lag < 1)
        {
            CurrentPosition = new(Approach(CurrentPosition.X, target.X, lag),
                Approach(CurrentPosition.Y, target.Y, lag), 0);
            CurrentScale = Approach(CurrentScale, targetScale, lag);
        }

        if (Time <= 0 && Math.Abs(CurrentPosition.X) < SnapThreshold &&
            Math.Abs(CurrentPosition.Y) < SnapThreshold && Math.Abs(CurrentScale - 1) < SnapThreshold)
            Clear();
    }

    internal CombatDrawCamera? Capture(HorizontalMatchCamera camera, float stageScale)
    {
        if (!active) return null;

        float scale = camera.NormalizedScale;
        float finalScale = CurrentScale * scale;
        float drawScale = finalScale / camera.BaseScale;
        float x = camera.Center + CurrentPosition.X / scale;
        if (stageBound)
        {
            drawScale = Math.Max(camera.ZoomEffectMinimumScale, drawScale);
            if (cameraBound)
            {
                float half = camera.HalfWidth;
                float limit = half / scale - half / finalScale;
                x = Clamp(x, camera.Center - limit, camera.Center + limit);
            }
            x = camera.BoundZoomEffectX(drawScale, x);
        }

        float y = camera.Vertical.Position + CurrentPosition.Y / scale;
        return new(x / stageScale, y / stageScale, drawScale, camera.BaseScale);
    }

    // The source returns the lower bound first when a zoom-out reverses the interval.
    internal static float Clamp(float value, float lower, float upper) =>
        value < lower ? lower : value > upper ? upper : value;

    private static float Approach(float current, float target, float lag) =>
        lag == 0 || Math.Abs(current - target) < SnapThreshold
            ? target
            : current + (target - current) * (1 - lag);
}
