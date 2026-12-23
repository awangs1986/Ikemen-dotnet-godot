// Ikemen GO v1.0.0 char.go: Char.checkCornerPush, Char.posUpdate and Char.hitDetectionPlayer.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private sealed partial class Actor
    {
        private float ApplyCornerPush(IReadOnlyList<Actor> actionOrder)
        {
            if (State.MoveHitCornerPushVelocity == 0) return 0;
            var (distance, friction) = CheckCornerPush(actionOrder);
            State.MoveHitCornerPushVelocity *= friction;
            if (Math.Abs(State.MoveHitCornerPushVelocity) < 1f / (charScale * originRatio)) State.MoveHitCornerPushVelocity = 0;
            return distance;
        }

        private (float Distance, float Friction) CheckCornerPush(IReadOnlyList<Actor> actionOrder)
        {
            if (State.ScriptedPause?.Super.IsActive == true) return (0, 1);

            bool foundHitTarget = false;
            bool modern = State.UsesIkemenStateRules;
            float friction = 1;
            // Use the last eligible cornered target in action order, including Simul partners.
            for (int index = actionOrder.Count - 1; index >= 0; index--)
            {
                var target = actionOrder[index];
                if (!target.State.IsPlayerType || target.State.MoveType != 'H' ||
                    target.State.HitSourceId != State.ScriptId || target.State.HitSourceProjectileId >= 0) continue;

                foundHitTarget = true;
                if (modern && target.State.HitShakeTime > 0) continue;

                bool crouching = target.State.StateType is 'C' or 'L';
                friction = !modern ? .7f : target.State.GetMovementFriction(crouching,
                    crouching ? target.definition.CrouchFriction : target.definition.StandFriction);
                float nextX = (target.position.X + target.State.VelocityX * target.Facing) * target.charScale;
                bool cornered = nextX <= camera.PlayerMin || nextX >= camera.PlayerMax;
                if (cornered && target.State.ScreenBound && camera.Tracks(target.State))
                    return (State.NoCornerPush ? 0 : State.MoveHitCornerPushVelocity, friction);
            }
            return (0, foundHitTarget ? friction : 0);
        }
    }
}
