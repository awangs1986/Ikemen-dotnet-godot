// Ikemen GO v1.0.0 char.go Char.getClsn, clsnCheckSingle, hittableByChar, hitResultCheck,
// computeDamage and CharList.collisionDetection for two root players.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using Ikemen.Core.Animation;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public sealed record FighterHitMemory
{
    public int MoveHit { get; init; }
    public int MoveContact { get; init; }
    public int MoveGuarded { get; init; }
    public int HitCount { get; init; }
    public int GuardCount { get; init; }
    public int ControlTime { get; init; }
    public bool Guarding { get; init; }
    public bool InGuardDistance { get; init; }
    public bool GetHitGuarded { get; init; }
    public int Shake { get; init; }
    public int HitTime { get; init; } = -1;
    public int PendingDamage { get; init; }
    internal int HitDamage { get; init; }
    internal int GuardDamage { get; init; }
    internal bool Kill { get; init; }
    internal bool GuardKo { get; init; }
    public int Power { get; init; }
    public int RedLife { get; init; }
    public int DizzyPoints { get; init; }
    public int GuardPoints { get; init; }
    public CombatVector HitVelocity { get; init; }
    public int Slide { get; init; }
    public int HitAnimationType { get; init; }
    public int TargetSlot { get; init; }
    public IReadOnlyList<AirBox> Attack { get; init; } = Array.Empty<AirBox>();
    public IReadOnlyList<AirBox> Hurt { get; init; } = Array.Empty<AirBox>();
}

public sealed record HitContact(int Attacker, int Target, IReadOnlyList<AirBox> Attack, IReadOnlyList<AirBox> Hurt,
    HitResource Spark, HitResource Sound)
{
    internal int AttackerId { get; init; }
    internal int TargetId { get; init; }
    public bool Guarded { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Reversed { get; init; }
    public int? ProjectileId { get; init; }
}

public sealed partial class FightingMatch
{
    private IReadOnlyList<HitContact> contacts = Array.Empty<HitContact>();

    private void ResolveHits(Action? observeHitCheck = null)
    {
        contacts = Array.Empty<HitContact>();
        if (definition.HasPartnerSlots || collisionActors.Count > roots.Length)
        {
            ResolveCharacterHits(observeHitCheck);
            return;
        }
        if (first.ExecutionDisabled || second.ExecutionDisabled)
        {
            // A results pose can disable a loaded fighter. Its last committed boxes and origin remain observable.
            first.TransformBoxes(recordHitCheck: true);
            second.TransformBoxes(recordHitCheck: true);
            observeHitCheck?.Invoke();
            first.State.InGuardDistance = second.State.InGuardDistance = false;
            return;
        }
        first.TransformBoxes(recordHitCheck: true);
        second.TransformBoxes(recordHitCheck: true);
        observeHitCheck?.Invoke();
        first.State.InGuardDistance = second.WithinGuardDistance(first);
        second.State.InGuardDistance = first.WithinGuardDistance(second);
        // The round-state cutoff for default PlayerPush does not cancel an
        // active strike during the outro (CharList.hitDetectionPlayer).
        if (RoundState <= 0 || first.State.Standby || second.State.Standby) return;
        var earlier = first.State.ScriptId < second.State.ScriptId ? first : second;
        var later = earlier == first ? second : first;
        var earlierCounter = earlier.FindReversal(later);
        var laterCounter = later.FindReversal(earlier);
        if (earlierCounter is { } earlierBoxes && earlier.Reverse(later, earlierBoxes) is { } earlierReversal)
        {
            contacts = Array.AsReadOnly(new[] { earlierReversal });
            return;
        }
        if (laterCounter is { } laterBoxes && later.Reverse(earlier, laterBoxes) is { } laterReversal)
        {
            contacts = Array.AsReadOnly(new[] { laterReversal });
            return;
        }
        // Reversal priority is resolved before its HitOverride acceptance.
        bool earlierAttempts = laterCounter is null && earlier.CanAttemptStrike(later);
        bool laterAttempts = earlierCounter is null && later.CanAttemptStrike(earlier);
        if (!earlierAttempts && !laterAttempts) return;
        var earlierContact = earlierAttempts ? earlier.FindStrikeGeometry(later) : null;
        var laterContact = laterAttempts ? later.FindStrikeGeometry(earlier) : null;

        // The lower-ID getter is visited first. At equal priority its counter can
        // trigger arbitration before the incoming attack's own overlap is checked.
        // Attacks buffer contact targets, but protection affects the next getter immediately.
        HashSet<int>? contenders = null;
        var events = new List<HitContact>(2);
        if (laterAttempts && (!earlierContact.HasValue || later.WinsTrade(earlier, ref contenders)) &&
            laterContact.HasValue && later.Strike(earlier, laterContact.Value) is { } laterStrike) events.Add(laterStrike);
        if (earlierAttempts && later.State.UnhittableTime <= 0 &&
            (!laterContact.HasValue || earlier.WinsTrade(later, ref contenders)) &&
            earlierContact.HasValue && earlier.Strike(later, earlierContact.Value) is { } earlierStrike) events.Add(earlierStrike);
        contacts = events.AsReadOnly();
    }

    private sealed partial class Actor
    {
        private bool actedBeforeCollisions;
        private CollisionBoxSample attack = new([], default), hurt = new([], default);

        internal HitCheckBoxes? CheckedBoxes { get; set; }

        internal void TransformBoxes(bool recordHitCheck = false)
        {
            attack = ReadCollisionBoxesForTriggers(CollisionBoxKind.Attack, runningScript: false);
            hurt = ReadCollisionBoxesForTriggers(CollisionBoxKind.Hurt, runningScript: false);
            if (recordHitCheck) CheckedBoxes = new(attack, hurt);
        }

        internal bool WithinGuardDistance(Actor target)
        {
            if (State.Standby || target.State.Standby || State.MoveType != 'A') return false;
            // Go tests affectteam before proximity guard as well as before contact.
            if (State.ActiveHit?.Affects(State.TeamSide, target.State.TeamSide) == false) return false;
            var (front, back) = State.GuardDistance;
            float x = (target.position.X * target.charScale - position.X * charScale) / charScale;
            if (Math.Abs(x) < .0001f) x = 0;
            x *= Facing;
            float y = (target.position.Y * target.charScale - position.Y * charScale) / charScale;
            float z = (target.position.Z * target.charScale - position.Z * charScale) / charScale;
            return x < front.X && x > -back.X && (y == 0 || y > -front.Y && y < back.Y) &&
                   (z == 0 || z > -front.Z && z < back.Z);
        }

        internal bool CanAttemptStrike(Actor target)
        {
            var hit = State.ActiveHit;
            return hit is not null && !hit.IsReversal && hit.Attributes > 0 && !hit.HasTarget(target.State.ScriptId) &&
                hit.Affects(State.TeamSide, target.State.TeamSide) && State.MoveType != 'I' && ContactAllowed(hit, target);
        }

        internal HitCheckBoxes? FindStrikeGeometry(Actor target)
        {
            var hit = State.ActiveHit!;
            if (!target.WithinAttackDepth(hit.AttackDepth, position.Z, charScale)) return null;
            return State.FindCharacterContact(CollisionBoxKind.Attack, target.State, hit.TargetBox);
        }

        internal HitCheckBoxes? FindStrike(Actor target) =>
            CanAttemptStrike(target) ? FindStrikeGeometry(target) : null;

        internal bool WithinAttackDepth(CombatDepth attackDepth, float z, float scale) =>
            !camera.DepthEnabled || attackDepth.Touch(z, scale,
                State.BodyDepth, position.Z, charScale);

        internal bool ContactAllowed(HitDefinition hit, Actor target, bool projectile = false)
        {
            if (target.State.UnhittableTime > 0 || (hit.AttackerState >= 0 && State.HasPendingStrike) ||
                !target.State.AllowsHitChain(hit, State)) return false;
            HitFlags posture = target.State.StateType switch
            {
                'S' => HitFlags.High, 'C' => HitFlags.Low, 'A' => HitFlags.Air, 'L' => HitFlags.Down, _ => 0
            };
            int? projectileCost = projectile ? hit.AirJuggleCost ?? 0 : null;
            return State.CanJuggle(target.State, projectileCost) && (hit.HitFlags & posture) != 0 &&
                target.State.MatchesReactionFlags(hit.HitFlags, State) &&
                target.State.AllowsHitFrom(slot, hit.Attributes, State, projectile);
        }

        internal bool WinsTrade(Actor other, ref HashSet<int>? contenders)
        {
            var hit = State.ActiveHit!;
            var counter = other.State.ActiveHit!;
            if (hit.Priority != counter.Priority) return hit.Priority > counter.Priority;
            if (counter.Trade == TradeType.Dodge || hit.Trade != TradeType.Hit) return false;
            if (counter.Trade != TradeType.Hit || counter.AttackerUnhittableTime <= 0 || !hit.SingleHit)
                return true;
            // Upstream marks the getter's atktmp negative before flipping a coin. If
            // this attack was already contested this tick, it wins without another draw.
            bool alreadyContested = contenders?.Contains(State.ScriptId) == true;
            (contenders ??= new()).Add(other.State.ScriptId);
            return alreadyContested || State.Random.Range(0, 1) == 1;
        }

        internal HitContact? Strike(Actor target, HitCheckBoxes boxes) => ApplyStrike(target, State.ActiveHit!, boxes, Facing);

        internal HitContact? ApplyStrike(Actor target, HitDefinition hit, HitCheckBoxes contactBoxes, int direction,
            ActiveProjectile? projectile = null)
        {
            // Go hitResultCheck checks the pending state author before resolving guard,
            // override, damage or the later throw-protection stop.
            if (target.State.BlocksFollowUpStateTransfer(hit) || target.State.ThrowProtectedThisCollisionPass) return null;
            bool isProjectile = projectile is not null;
            var scale = projectile?.SpawnAttackScale ?? State.AttackScale;
            float baseAttack = State.AttackBase / 100f;
            float damageMultiplier = scale.Damage * baseAttack;
            bool guarded = target.State.ResolveGuard(hit, damageMultiplier, State.Unguardable, target.trainingRules);
            // On each eligible contact, Go clears the attacker's previous override status
            // even when MissOnOverride later rejects this contact. A skipped query does not clear it.
            HitOverrideSlot? hitOverride = null;
            if (!target.State.HitOverrideQueryBlocked)
            {
                State.MoveHitWasOverridden = false;
                hitOverride = target.State.FindHitOverride(hit, State.StateType, isProjectile, State.Unguardable);
                if (hitOverride is not null && hit.MissesOverride(isProjectile)) return null;
                State.MoveHitWasOverridden = hitOverride is not null;
            }
            int Damage(int amount, float multiplier, bool boundToLife = true) =>
                target.State.ComputeDamage(amount, multiplier * baseAttack, absolute: false, kill: true, boundToLife: boundToLife);
            int result = guarded ? 2 : 1;
            if (hit.TypeFor(target.State.StateType) == GroundHitType.None) result = -result;
            if (hitOverride is { } response)
                result = target.State.ApplyHitOverridePosture(hit, response, result);
            guarded = Math.Abs(result) == 2;
            bool causesReaction = result > 0;
            if (projectile is null)
            {
                State.RecordStrike(target.State, guarded, causesReaction || guarded);
                if (hit.AttackerSpritePriority != int.MinValue) State.SetHitSpritePriority(hit.AttackerSpritePriority);
            }
            target.State.SetHitSpritePriority(hit.DefenderSpritePriority);
            State.RecordTargetContact(target.State, hit, causesReaction, addTarget: hitOverride is null,
                projectile: isProjectile);
            int hitDirection = direction;
            if (projectile is null && !guarded && causesReaction)
            {
                if (hit.AttackerGetDefenderFacing != 0)
                    hitDirection = target.Facing * Math.Sign(hit.AttackerGetDefenderFacing);
                else if (hit.AttackerFacing < 0)
                    hitDirection = -direction;
                if (hitOverride is null && hitDirection != Facing) State.QueueHitFacing(hitDirection);
            }
            int defenderFacing = guarded ? 0 : -Math.Sign(hit.DefenderFacing) * hitDirection;
            target.State.QueueHitFacing(hitOverride is null && defenderFacing != target.Facing ? defenderFacing : 0);
            if (causesReaction)
            {
                int pointsDamage = guarded ? hit.GuardPointsDamage : hit.DizzyDamage;
                target.State.RecordStunDamage(guarded, Damage(pointsDamage, guarded ? scale.GuardPoints : scale.DizzyPoints, boundToLife: false));
                int redLifeDamage = guarded ? hit.GuardRedLifeDamage : hit.HitRedLifeDamage;
                target.State.RecordRedLifeDamage(Damage(redLifeDamage, scale.RedLife, boundToLife: target.State.BoundsHitDamageToLife));
                if (projectile is null && hitOverride is null && target.State.IsPlayerType &&
                    hit.CornerPush.For(target.State.StateType, guarded) is { } push)
                    State.MoveHitCornerPushVelocity = push * Facing;
                State.PendingMoveHitPower += guarded ? hit.GuardPowerEarned : hit.PowerEarned;
                // A normal Helper can earn power for its root, but does not receive power when struck.
                if (target.State.IsPlayerType) target.State.PendingReceivedPower += guarded ? hit.GuardPowerGiven : hit.PowerGiven;
            }
            bool wasFalling = target.State.HitFall;
            // Source metadata populates even for Type None, unless a prior custom hit state retains its reaction data.
            if (!target.State.HitOverrideQueryBlocked) target.State.RecordHitSource(State, hit);
            target.State.ReceiveStrike(hit, damageMultiplier, charScale / target.charScale, hitDirection,
                !definition.Program.UsesIkemenVersion, target.position.Y == 0, guarded, target.trainingRules,
                causesReaction, hitOverride);
            if (!guarded)
            {
                if (!float.IsNaN(hit.AttackerScore) && State.AddScore(hit.AttackerScore))
                    target.State.ReceivedHitScore = hit.AttackerScore;
                if (target.State.IsPlayerType && !float.IsNaN(hit.DefenderScore)) target.State.AddScore(hit.DefenderScore);
            }
            // hitResultCheck reads the defender's movetype after applying any P2StateNo.
            if (result == 1) State.RecordCounterHit(target.State);
            // The original checks the fighter's melee HitDef reaction type even for projectiles.
            if (!guarded && hitOverride is null && State.ActiveHit?.TypeFor(target.State.StateType) != GroundHitType.None)
                State.RecordComboHit(target.State, hit.NumHits);
            if (causesReaction && !hit.KeepState && hit.DistanceBounds is { } distance)
            {
                var origin = position;
                if (projectile is not null)
                {
                    float toProjectile = charScale / projectile.GameScale;
                    origin = new(origin.X + (projectile.Position.X - origin.X * toProjectile),
                        origin.Y + (projectile.Position.Y - origin.Y * toProjectile),
                        origin.Z + (projectile.Position.Z - origin.Z * toProjectile));
                }
                target.State.QueueHitDistance(distance, origin, hitDirection, State, guarded, hitOverride is null);
            }
            if (causesReaction) target.State.GrantPauseMoveTimeFromHit();
            if (!guarded && hitOverride is null)
            {
                State.EnterHitFollowUp(hit);
                State.StartContactShake(hit.ContactShake);
            }
            State.RecordJuggleContact(target.State, isProjectile ? hit.AirJuggleCost ?? 0 : null,
                hitOverride is null && !guarded && (wasFalling || target.State.HitFall));
            if (!isProjectile) RecordScriptSpark(this, target, hit.SparkOffset);
            var spark = guarded ? hit.GuardSpark : hit.Spark;
            if (spark.Group >= 0) State.SpawnImpactSpark(spark, RelativeSparkPosition(target, hit.SparkOffset, projectile),
                hit.ImpactAngle(guarded), hit.ImpactScale(guarded));
            var sound = guarded ? hit.GuardSound : hit.Sound;
            State.PlayImpactSound(sound, guarded ? hit.GuardSoundChannel : hit.SoundChannel, target.State);
            return new HitContact(slot, target.slot, contactBoxes.Attack.WorldBounds(), contactBoxes.Hurt.WorldBounds(), spark, sound)
                { Guarded = guarded, ProjectileId = projectile?.Id, AttackerId = State.ScriptId, TargetId = target.State.ScriptId };
        }

        // Go stores the source-relative gameplay offset even when there is no animation.
        // The visual host's draw offsets are not part of this trigger.
        private void RecordScriptSpark(Actor source, Actor receiver, CombatVector offset, float reversalExtraY = 0)
        {
            var size = receiver.ScaleSizeBox();
            float edge = source.Facing == receiver.Facing ? size.Left : size.Right;
            float x = receiver.position.X * receiver.charScale - source.position.X * source.charScale;
            x += receiver.Facing * edge * receiver.charScale;
            x = x * source.Facing - offset.X * charScale;
            float y = offset.Y * charScale + reversalExtraY * charScale;
            State.MoveHitSparkOffset = (x / charScale, y / charScale);
        }

        // The HitDef offset is in the owner's coordinates. Projectiles take their horizontal offset
        // from the projectile's facing and HitDefs take it from the edge of the target's size box.
        private CombatVector RelativeSparkPosition(Actor target, CombatVector offset, ActiveProjectile? projectile)
        {
            float drawX = definition.Size.DrawX * Facing * (bodyScale / charScale);
            float drawY = definition.Size.DrawY * (bodyScale / charScale);
            if (projectile is not null)
            {
                float ratio = projectile.GameScale / charScale;
                return new(projectile.Position.X * ratio - position.X + offset.X * projectile.Facing + drawX,
                    projectile.Position.Y * ratio - position.Y + offset.Y + drawY,
                    projectile.Position.Z * ratio - position.Z);
            }

            var size = target.ScaleSizeBox();
            float edge = Facing == target.Facing ? size.Left : size.Right;
            float targetRatio = target.charScale / charScale;
            return new((target.position.X + edge * target.Facing) * targetRatio - position.X - offset.X * Facing + drawX,
                offset.Y + drawY, target.position.Z * targetRatio - position.Z);
        }

        private void ApplyPendingDamage(bool protectRoundLife)
        {
            // Char.actionRun applies both power buffers even during attacker hitpause.
            if (State.PendingReceivedPower != 0 || State.PendingMoveHitPower != 0)
            {
                State.AddPower(State.PendingReceivedPower);
                State.AddPower(State.PendingMoveHitPower);
                State.PendingReceivedPower = State.PendingMoveHitPower = 0;
            }
            if (State.PausedByController) return;
            State.ApplyPendingStunDamage();
            int damage = State.PendingDamage;
            if (damage != 0 && State.AppliesPendingHitDamage)
            {
                if (Consumption is { } counters)
                {
                    counters.DamageApplications++;
                    counters.BufferedDamage += damage;
                }
                State.RecordReceivedDamage(-(long)damage);
                if (!State.Alive || !protectRoundLife)
                {
                    long changed = (long)State.Life - damage;
                    State.Life = changed > int.MaxValue || changed < int.MinValue ? 0 : Math.Clamp((int)changed, 0, State.LifeMax);
                }
            }
            State.PendingDamage = 0;
            State.ApplyPendingRedLifeDamage();
            State.FinishDamageTick();
        }

        internal void TickAfterCollisions()
        {
            if (ExecutionDisabled) return;
            if (actedBeforeCollisions || !State.PausedByController && (State.HitPauseTime == 0 || State.AnimatesInHitPause))
            {
                State.CommittedCollisionElement = State.Animation?.State.Element;
                State.TickAnimation(actedBeforeCollisions);
            }
            State.AdvanceTargetBinding();
            State.FinishCollisionTick();
        }

        private FighterHitMemory SampleHit() => new()
        {
            MoveHit = State.MoveHit, MoveContact = State.MoveContact,
            MoveGuarded = State.MoveGuarded, HitCount = State.HitCount,
            GuardCount = State.GuardCount, ControlTime = State.HitControlTime, Guarding = State.Guarding,
            InGuardDistance = State.InGuardDistance, GetHitGuarded = State.GetHitGuarded,
            Shake = State.HitShakeTime, HitTime = State.HitTime, PendingDamage = State.PendingDamage,
            HitDamage = State.ReceivedHitDamage, GuardDamage = State.ReceivedGuardDamage,
            Kill = State.ReceivedKill, GuardKo = State.ReceivedGuardKnockout,
            Power = State.Power, Slide = State.SlideTime, HitVelocity = State.HitVelocity, HitAnimationType = State.HitAnimationType,
            RedLife = State.RedLife, DizzyPoints = State.DizzyPoints, GuardPoints = State.GuardPoints,
            TargetSlot = State.ActiveHit?.TargetSlot ?? 0, Attack = attack.WorldBounds(), Hurt = hurt.WorldBounds()
        };
    }
}
