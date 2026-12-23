using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    private FighterDrawScale drawScale = FighterDrawScale.Identity;
    private FighterDrawAngles drawAngles;
    private bool angleDrawActive;

    internal FighterDrawScale DrawScale => angleDrawActive ? drawScale : FighterDrawScale.Identity;
    internal FighterDrawAngles ScriptDrawAngles => angleDrawActive ? drawAngles : default;
    internal FighterDrawScale? PresentedDrawScale
    {
        get
        {
            var size = AuthoredSize;
            var scale = new FighterDrawScale(size.ScaleX * DrawScale.X, size.ScaleY * DrawScale.Y);
            return scale == FighterDrawScale.Identity ? null : scale;
        }
    }

    internal FighterDrawAngles? PresentedDrawAngles
    {
        get
        {
            var angles = angleDrawActive ? drawAngles : default;
            float airAngle = PresentedAnimation?.GetVisualPose().Display.Angle ?? 0;
            var presented = new FighterDrawAngles((angles.Z + airAngle) * Facing, angles.X, angles.Y * Facing);
            return presented == default ? null : presented;
        }
    }

    private void ResetAngleDraw()
    {
        drawScale = FighterDrawScale.Identity;
        angleDrawActive = false;
    }

    private void ApplyDrawAngleController(string kind, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;

        // The angles persist independently of the flag that enables their presentation each tick.
        var z = parameters.GetValueOrDefault("value");
        var x = parameters.GetValueOrDefault("xangle");
        var y = parameters.GetValueOrDefault("yangle");
        if (kind is "angleset" or "anglemul")
        {
            var values = new FighterDrawAngles(z?.Invoke(this).Single ?? 0, x?.Invoke(this).Single ?? 0,
                y?.Invoke(this).Single ?? 0);
            target.drawAngles = kind == "angleset" ? values : new(target.drawAngles.Z * values.Z,
                target.drawAngles.X * values.X, target.drawAngles.Y * values.Y);
            return;
        }
        if (kind == "angleadd")
        {
            if (z is not null) target.drawAngles = target.drawAngles with { Z = target.drawAngles.Z + z(this).Single };
            if (x is not null) target.drawAngles = target.drawAngles with { X = target.drawAngles.X + x(this).Single };
            if (y is not null) target.drawAngles = target.drawAngles with { Y = target.drawAngles.Y + y(this).Single };
            return;
        }

        if (z is not null) target.drawAngles = target.drawAngles with { Z = z(this).Single };
        if (x is not null) target.drawAngles = target.drawAngles with { X = x(this).Single };
        if (y is not null) target.drawAngles = target.drawAngles with { Y = y(this).Single };
        // AngleDraw compounds scale and activates it after evaluating both axes.
        if (parameters.TryGetValue("scale", out var horizontal))
            target.drawScale = target.drawScale with { X = target.drawScale.X * horizontal(this).Single };
        if (parameters.TryGetValue("scale.y", out var vertical))
            target.drawScale = target.drawScale with { Y = target.drawScale.Y * vertical(this).Single };
        target.angleDrawActive = true;
    }
}
