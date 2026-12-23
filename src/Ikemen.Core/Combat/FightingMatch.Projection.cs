// Ikemen GO v1.0.0 char.go Char.cueDraw and system.go System.drawposXYfromZ.
// See ../THIRD-PARTY-NOTICES.txt.
namespace Ikemen.Core.Combat;

/// <summary>Sprite origin in stage units, dimensionless depth scale, and draw priority.</summary>
public readonly record struct FighterDepthProjection(float X, float Y, float Scale, int Priority);

public sealed partial class FightingMatch
{
    // char.go Explod.cueDraw: project the sampled position around this
    // tick's camera. A screen-space effect never inherits stage perspective.
    private ExplodFrame SampleExplodDrawFrame(ExplodFrame frame)
    {
        bool project = !frame.InScreenSpace && camera.DepthEnabled;
        if (!project && frame.Position.Z == 0) return frame;
        float localScale = frame.StageScale * stageScale;
        float z = frame.Position.Z * localScale;
        int offset = (int)z;
        FighterDepthProjection? depth = null;
        if (project)
        {
            float scale = Stage.DepthPerspective.ScaleAt(frame.Position.Z, localScale);
            var position = Stage.DepthPerspective.Project(
                new(frame.Position.X * localScale, frame.Position.Y * localScale, z), camera.Center, scale);
            depth = new(position.X / stageScale, position.Y / stageScale, scale, unchecked(frame.Priority + offset));
        }
        return frame with
        {
            DepthPriorityOffset = offset, DepthProjection = depth,
            ShadowGround = z * Stage.DepthPerspective.DepthToScreen / stageScale
        };
    }

    /// <summary>Ordinary 2D movement in stage units for a root in the just-published live frame.
    /// Returns zero for snapped poses; never changes the frame's collision or script coordinates.</summary>
    public CombatVector ReadRootSpriteMovement(FighterFrame frame)
    {
        if (!definition.InterpolatesPositions || frame.Slot is < 1 or > 8 ||
            frame.DepthProjection is not null || frame.SpriteTransform is not null ||
            frame.DrawAngles is not null || frame.SpriteShader is not null || frame.TargetBinding is not null)
            return default;
        return FindRoot(frame.Slot)?.ReadSpriteMovement(frame) ?? default;
    }

    private sealed partial class Actor
    {
        private CombatVector? unboundSpriteEnd;

        internal CombatVector ReadSpriteMovement(FighterFrame frame)
        {
            if (!actedBeforeCollisions || pushed || State.PausedByController || State.PositionFrozen ||
                State.Standby || State.DestroyRequested || ExecutionDisabled || State.HasActiveTargetBinding ||
                frame.HitPauseTime != 0 || State.HitShakeTime > 0 || oldXScale != charScale ||
                unboundSpriteEnd != position || frame.Position != position)
                return default;
            // oldX is local; oldY already includes the character scale. Both were
            // sampled after script position setters, not from the previous frame.
            return new((position.X - oldX) * frame.StageScale, (position.Y * charScale - oldY) / stageScale, 0);
        }

        private CombatVector StageSpriteOffset => new(State.RuntimeOffset.X / stageScale, State.RuntimeOffset.Y / stageScale, 0);
        private float ShadowDepthOffset => position.Z * charScale * stage.DepthPerspective.DepthToScreen / stageScale;

        // Char.cueDraw shifts the body after depth projection and after recording afterimages.
        private float SampleHitShakeDrawOffset() => State.HitShakeTime > 0 && (State.StateTime & 1) != 0
            ? -Facing / stageScale : 0;

        private FighterDepthProjection? SampleDepthProjection()
        {
            float z = position.Z * charScale;
            float scale = State.DepthScale;
            if (!camera.DepthEnabled && scale == 1 && z == 0) return null;
            CombatVector original = new(position.X * charScale + definition.Size.DrawX * Facing * charScale + State.RuntimeOffset.X,
                position.Y * charScale + definition.Size.DrawY * charScale + State.RuntimeOffset.Y, z);
            var projected = camera.DepthEnabled ? stage.DepthPerspective.Project(original, camera.Center, scale) : original;
            return new(projected.X / stageScale, projected.Y / stageScale, scale, unchecked(State.SpritePriority + (int)z));
        }
    }
}
