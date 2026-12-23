// Ikemen GO v1.0.0 char.go: attrCheck, hittableByChar, hitResultCheck and hitDetectionPlayer.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private sealed partial class Actor
    {
        internal HitCheckBoxes? FindReversal(Actor target)
        {
            if (State.ActiveHit is not { IsReversal: true } reversal ||
                target.State.ActiveHit is not { Attributes: > 0 } incoming ||
                reversal.HasTarget(target.State.ScriptId) || incoming.HasTarget(State.ScriptId) ||
                !reversal.Affects(State.TeamSide, target.State.TeamSide) ||
                target.State.UnhittableTime > 0 || (target.State.MoveType == 'I' && !incoming.IsReversal) ||
                (reversal.AttackerState >= 0 && State.HasPendingStrike))
                return null;
            if (!target.State.AllowsHitChain(reversal, State) ||
                incoming.IgnoreReversal || !reversal.Reversal.Matches(incoming, incoming.Attributes, target.State.Unguardable)
                || !State.CanJuggle(target.State) || !CounterDepthAllows(reversal, incoming, target)) return null;
            return State.FindCharacterContact(CollisionBoxKind.Attack, target.State, reversal.TargetBox);
        }

        private bool CounterDepthAllows(HitDefinition reversal, HitDefinition incoming, Actor target)
        {
            if (!camera.DepthEnabled) return true;
            if (!reversal.AttackDepth.Touch(position.Z, charScale, incoming.AttackDepth, target.position.Z, target.charScale))
                return false;
            // Reversal contact tests both attack depths. Priority over a normal strike also checks the attacker's body.
            return target.WithinAttackDepth(reversal.AttackDepth, position.Z, charScale) || target.FindStrike(this) is null;
        }

        internal HitContact? Reverse(Actor target, HitCheckBoxes boxes)
        {
            if (target.State.ThrowProtectedThisCollisionPass) return null;
            var reversal = State.ActiveHit!;
            var incoming = target.State.ActiveHit!;
            // As for normal strikes, a skipped query preserves the previous result;
            // an evaluated rejection clears it without committing the reversal.
            HitOverrideSlot? hitOverride = null;
            if (!target.State.HitOverrideQueryBlocked)
            {
                State.MoveHitWasOverridden = false;
                hitOverride = target.State.FindHitOverride(reversal, State.StateType, projectile: false, State.Unguardable);
                if (hitOverride is not null && reversal.MissesOverride(projectile: false)) return null;
                State.MoveHitWasOverridden = hitOverride is not null;
            }
            float damageMultiplier = State.AttackScale.Damage * (State.AttackBase / 100f);
            bool guarded = target.State.ResolveGuard(reversal, damageMultiplier, State.Unguardable, target.trainingRules);
            // ReversalDef starts with a negative hit result. ForceAir can restore
            // a positive result, which enters shared hit/guard bookkeeping first.
            int result = guarded ? -2 : -1;
            if (hitOverride is { } response)
                result = target.State.ApplyHitOverridePosture(reversal, response, result);
            guarded = Math.Abs(result) == 2;
            State.RecordStrike(target.State, guarded, guarded || reversal.TypeFor(target.State.StateType) != GroundHitType.None);
            if (reversal.AttackerSpritePriority != int.MinValue) State.SetHitSpritePriority(reversal.AttackerSpritePriority);
            target.State.SetHitSpritePriority(reversal.DefenderSpritePriority);
            State.RecordTargetContact(target.State, reversal, false, addTarget: hitOverride is null, projectile: false);
            if (!target.State.HitOverrideQueryBlocked) target.State.RecordHitSource(State, reversal);
            if (result > 0)
            {
                target.State.ReceiveStrike(reversal, damageMultiplier, charScale / target.charScale, Facing,
                    !definition.Program.UsesIkemenVersion, target.position.Y == 0, guarded, target.trainingRules,
                    causesReaction: true, hitOverride);
                // Positive results earn the shared hit/guard power. The
                // successful reversal below still awards its own hit power.
                State.PendingMoveHitPower += guarded ? reversal.GuardPowerEarned : reversal.PowerEarned;
                if (target.State.IsPlayerType)
                    target.State.PendingReceivedPower += guarded ? reversal.GuardPowerGiven : reversal.PowerGiven;
            }

            if (!guarded)
            {
                State.PendingMoveHitPower += reversal.PowerEarned;
                target.State.ReceiveReversal(reversal, State, charScale / target.charScale,
                    definition.Program.RoundsOpponentDistance ? 0 : 1, hitOverride);
                if (reversal.TypeFor(target.State.StateType) != GroundHitType.None)
                    State.RecordComboHit(target.State, reversal.NumHits);
            }

            RecordScriptSpark(target, this, reversal.SparkOffset, incoming.SparkOffset.Y);
            var spark = guarded ? reversal.GuardSpark : reversal.Spark;
            if (spark.Group >= 0) SpawnReversalSpark(target, reversal, incoming, spark, guarded);
            var sound = guarded ? reversal.GuardSound : reversal.Sound;
            State.PlayImpactSound(sound, guarded ? reversal.GuardSoundChannel : reversal.SoundChannel, target.State);
            if (!guarded)
            {
                int defenderFacing = -Math.Sign(reversal.DefenderFacing) * Facing;
                target.State.QueueHitFacing(defenderFacing != target.Facing ? defenderFacing : 0);
                // A selected override returns from Go hitResultCheck before P1StateNo.
                if (hitOverride is null) State.EnterHitFollowUp(reversal);
                State.StartContactShake(reversal.ContactShake);
            }
            return new HitContact(slot, target.slot, boxes.Attack.WorldBounds(), boxes.Hurt.WorldBounds(), spark, sound)
                { Reversed = !guarded, Guarded = guarded, AttackerId = State.ScriptId, TargetId = target.State.ScriptId };
        }

        private void SpawnReversalSpark(Actor target, HitDefinition reversal, HitDefinition incoming, HitResource spark, bool guarded)
        {
            var size = ScaleSizeBox();
            float edge = target.Facing == Facing ? size.Left : size.Right;
            float targetRatio = target.charScale / charScale;
            float drawRatio = target.bodyScale / charScale;
            float x = edge * Facing - reversal.SparkOffset.X * target.Facing
                + target.definition.Size.DrawX * target.Facing * drawRatio;
            float y = target.position.Y * targetRatio - position.Y + reversal.SparkOffset.Y + incoming.SparkOffset.Y
                + target.definition.Size.DrawY * drawRatio;
            State.SpawnImpactSpark(spark, new(x, y, 0), reversal.ImpactAngle(guarded),
                reversal.ImpactScale(guarded), target.Facing);
        }
    }
}
