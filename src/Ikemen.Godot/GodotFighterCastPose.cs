// Ikemen GO v1.0.0 anim.go ShadowList.draw and ReflectionList.draw.
using System;
using Godot;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

internal readonly record struct GodotFighterCastPose(Transform2D Plane, GodotFighterSpriteProjection? Projection)
{
    internal static bool IsActive(FighterFrame fighter, FighterStageCastTransform stage, FighterStageCastTransform authored) =>
        stage != default || authored != default || fighter.SpriteTransform is { XShear: not 0 } or
            { Projection: not FighterSpriteProjection.Orthographic };

    internal static GodotFighterCastPose Build(FighterFrame fighter, GodotFighterCastSprite body, Node2D layer,
        Vector2 anchor, float height, Vector2 castScale, bool shadow, float drawCameraScale,
        FighterStageCastTransform stage, FighterStageCastTransform authored)
    {
        var sprite = fighter.SpriteTransform.GetValueOrDefault();
        bool keep = authored.KeepTransform ?? true;
        var element = body.Sample.GetSpriteElement()!;
        var axis = -body.Offset;
        float scale = (body.Replacement?.StageScale ?? fighter.SpriteStageScale ?? fighter.StageScale) *
            (fighter.DepthProjection?.Scale ?? 1);
        float unflippedY = scale * (fighter.DrawScale?.Y ?? 1);
        float scaleX = scale * (fighter.DrawScale?.X ?? 1) * fighter.Facing * (element.FlipX ? -1 : 1) * castScale.X;
        float scaleY = -unflippedY * (element.FlipY ? -1 : 1) * castScale.Y;
        float direction = Math.Sign(castScale.Y);
        float rx = authored.XShear;
        if (keep) rx = -sprite.XShear + (rx != 0 ? rx : stage.XShear);
        if (castScale.Y > 0) rx = -rx;

        var baseAngles = keep ? fighter.DrawAngles.GetValueOrDefault() : default;
        // Character angles already include the body's AIR angle. A replacement AIR
        // supplies its own angle *after* the controller's keeptransform decision.
        if (keep && body.Replacement is not null)
            baseAngles = baseAngles with { Z = baseAngles.Z - (fighter.Presented?.GetVisualPose().Display.Angle ?? 0) * fighter.Facing };
        var angles = new FighterDrawAngles(
            Angle(baseAngles.Z, authored.Angles.Z, stage.Angles.Z),
            Angle(baseAngles.X, authored.Angles.X, stage.Angles.X, signed: false),
            Angle(baseAngles.Y, authored.Angles.Y, stage.Angles.Y));
        float axisCorrection = rx * axis.Y * unflippedY * (shadow ? direction : castScale.Y * drawCameraScale);
        if (angles.Z != 0)
        {
            rx = -rx;
            axisCorrection = -axisCorrection;
        }

        anchor.X += axisCorrection - height * rx * direction;
        var offset = fighter.SpriteAirOffsetScale ?? new FighterDrawScale(1, 1);
        var pivot = anchor + new Vector2(element.OffsetX * offset.X * scaleX, element.OffsetY * offset.Y * scaleY);
        if (body.Replacement is { } art)
        {
            // ShadowDraw cancels the animation scale for the pivot. Draw retains
            // its initial (SFF or FightFX) scale, but not the element's scale.
            if (!shadow) pivot = anchor + (pivot - anchor) * art.AnimationScale;
            scaleX *= art.AnimationScale * element.Display.Scale.X;
            scaleY *= art.AnimationScale * element.Display.Scale.Y;
            angles = angles with { Z = angles.Z + element.Display.Angle * fighter.Facing };
        }
        float shear = shadow ? rx : rx * drawCameraScale;
        if (angles == default)
        {
            float horizontal = shear * scaleY;
            pivot.X += horizontal * axis.Y;
            return new(new(new(scaleX, 0), new(horizontal, scaleY), pivot), null);
        }

        // ShadowDraw always inverts its Z angle, while reflections do so on positive stage yscale.
        float angleZ = shadow || castScale.Y > 0 ? -angles.Z : angles.Z;
        float angleX = angles.X;
        if (shadow && castScale.Y < 0)
        {
            angleZ = -angleZ;
            angleX = -angleX;
        }
        var rotation = new Basis(Vector3.Right, Mathf.DegToRad(angleX)) *
            new Basis(Vector3.Up, Mathf.DegToRad(angles.Y)) * new Basis(Vector3.Back, Mathf.DegToRad(-angleZ));
        var projection = authored.Projection ?? stage.Projection ?? sprite.Projection;
        float verticalFactor = shadow ? Math.Abs(castScale.Y) : 1;
        float rawY = scaleY / verticalFactor;
        // The original projected shadow applies vs to quad vertices before rotation,
        // as well as to the rotated Y axis. Orthographic shadows use the raw vertices.
        bool projectedShadow = shadow && projection != FighterSpriteProjection.Orthographic;
        float vertexY = projectedShadow ? scaleY : rawY;
        float rotatedY = projectedShadow ? scaleY * verticalFactor : scaleY;
        var x = new Vector2(rotation.X.X * scaleX, rotation.X.Y * scaleX * verticalFactor);
        var y = new Vector2(rotation.Y.X * vertexY, rotation.Y.Y * rotatedY);
        x.X -= shear * x.Y;
        y.X -= shear * y.Y;
        pivot.X += shear * rawY * body.Texture!.GetHeight();
        var plane = new Transform2D(x, y, pivot);
        if (projection == FighterSpriteProjection.Orthographic) return new(plane, null);

        float focal = authored.FocalLength != 0 ? authored.FocalLength : stage.FocalLength;
        if (focal != 0) focal *= fighter.StageScale / fighter.LocalScale;
        else focal = sprite.FocalLength == 0 ? 2048 * fighter.StageScale : sprite.FocalLength;
        if (shadow) focal /= drawCameraScale;
        var settings = new FighterSpriteTransform(default, 0, focal, projection);
        var depth = new Vector2(rotation.X.Z * scaleX, rotation.Y.Z * vertexY);
        return new(plane, GodotFighterSpriteProjection.Build(layer, plane, body.Texture.GetSize(), axis,
            settings, anchor, depth));

        float Angle(float current, float custom, float stageAngle, bool signed = true)
        {
            if (!keep) return custom;
            float addition = custom != 0 ? custom : stageAngle;
            return current + (signed && current < 0 ? -addition : addition);
        }
    }
}
