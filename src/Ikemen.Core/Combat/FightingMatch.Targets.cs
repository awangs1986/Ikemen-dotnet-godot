// Ikemen GO v1.0.0 char.go actionRun, rebindIfPushed, targetLifeAdd and computeDamage.
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public sealed record TargetBindingFrame(int BinderId, int Remaining);

public sealed partial class FightingMatch
{
    private sealed partial class Actor
    {
        internal void ApplyTargetBinding(Actor target)
        {
            if (State.PausedByController || !State.BindsTarget(target.State)) return;
            if (target.State.HasActiveTargetBinding) ApplyStageBounds();
            target.State.ApplyBindingFrom(State, copyVelocity: true);
        }

        internal void RebindAfterPush(Actor target)
        {
            if (pushed && !target.pushed && target.State.HasActiveTargetBinding)
                target.State.ApplyBindingFrom(State, copyVelocity: false);
        }

        private void ApplyTargetLifeChange(FighterStateMachine source, TargetLifeAdjustment adjustment)
        {
            if (adjustment.Amount == 0) return;
            int rounded = State.ComputeDamage(-(double)adjustment.Amount, 1, adjustment.Absolute, adjustment.Kill, boundToLife: true);
            State.ApplyTargetDamage(source, rounded, adjustment);
        }
    }
}
