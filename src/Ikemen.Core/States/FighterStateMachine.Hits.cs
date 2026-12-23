// Ikemen GO v1.0.0 char.go actionRun, hitResultCheck, hitDetectionPlayer, tick.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Ikemen.Core.Audio;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal readonly record struct AttackMultipliers(float Damage, float RedLife, float DizzyPoints, float GuardPoints)
{
    internal static AttackMultipliers Uniform(float value) => new(value, value, value, value);
}

public sealed partial class FighterStateMachine
{
    internal AttackMultipliers AttackScale { get; private set; } = AttackMultipliers.Uniform(1);
    internal float EffectiveAttack => (float)(Math.Round((double)AttackBase * AttackScale.Damage * 1000,
        MidpointRounding.AwayFromZero) / 1000);

    private void SetAttackMultipliers(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        // Commit each field in upstream order so later expressions can read the new AttackMul.
        if (parameters.TryGetValue("value", out var all)) target.AttackScale = AttackMultipliers.Uniform(all(this).Single);
        if (parameters.TryGetValue("damage", out var damage)) target.AttackScale = target.AttackScale with { Damage = damage(this).Single };
        if (parameters.TryGetValue("redlife", out var red)) target.AttackScale = target.AttackScale with { RedLife = red(this).Single };
        if (parameters.TryGetValue("dizzypoints", out var dizzy)) target.AttackScale = target.AttackScale with { DizzyPoints = dizzy(this).Single };
        if (parameters.TryGetValue("guardpoints", out var guard)) target.AttackScale = target.AttackScale with { GuardPoints = guard(this).Single };
    }

    // Outside character scripts (including collision detection), stWgi uses the
    // recipient's own version. Inside a script it follows the executing state's owner.
    private bool LegacyDamageRules => !(executingStateOwner ?? this).program.UsesIkemenVersion;

    // Char.computeDamage applies the positive minimum and KO bound before rounding.
    internal int ComputeDamage(double damage, float attackMultiplier, bool absolute, bool kill, bool boundToLife)
    {
        if (damage == 0 || !absolute && attackMultiplier == 0) return 0;
        if (!absolute) damage *= attackMultiplier / FinalDefense;
        if (damage is > 0 and < 1) damage = 1;
        if (boundToLife) damage = Math.Min(Life, damage);
        if (!kill && damage >= Life && (Life > 0 || LegacyDamageRules)) damage = Life - 1;
        return (int)Math.Clamp(Math.Round(damage, MidpointRounding.AwayFromZero), int.MinValue, int.MaxValue);
    }

    internal HitDefinition? ActiveHit { get; private set; }
    internal bool HitDefinitionConsumed => consumedHitDefinition;
    internal HitGuardDistance GuardDistance { get; private set; }

    private void SetAttackDistance(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } owner) return;
        float scale = LocalScale / owner.LocalScale;
        // The value alias is evaluated first; width can subsequently replace just its front side.
        Apply("value", 0);
        Apply("width", 0);
        Apply("height", 1);
        Apply("depth", 2);

        void Apply(string key, int axis)
        {
            if (!parameters.TryGetValue(key, out var front)) return;
            owner.GuardDistance = owner.GuardDistance with { Front = Axis(owner.GuardDistance.Front, front(this).Single) };
            if (owner.ActiveHit is { } hit) hit.GuardDistance = owner.GuardDistance;
            if (!parameters.TryGetValue(key + ".second", out var back)) return;
            owner.GuardDistance = owner.GuardDistance with { Back = Axis(owner.GuardDistance.Back, back(this).Single) };
            if (owner.ActiveHit is { } updated) updated.GuardDistance = owner.GuardDistance;

            CombatVector Axis(CombatVector vector, float input)
            {
                float value = Math.Max(0, input * scale);
                return axis switch
                {
                    0 => vector with { X = value },
                    1 => vector with { Y = value },
                    _ => vector with { Z = value }
                };
            }
        }
    }
    internal HitGuardDistance DefaultGuardDistance { get; private set; } =
        new(new(160, 1000, 4), new(0, 1000, 4));

    internal CombatDepth DefaultAttackDepth { get; private set; } = new(4, 4);

    internal void ConfigureCollisionSize(FighterSize size)
    {
        GuardDistance = DefaultGuardDistance = new(size.GuardFront, size.GuardBack);
        DefaultAttackDepth = size.AttackDepth;
        authoredBodyDepth = size.BodyDepth;
    }

    private (float X, float Y) collisionScaleMultiplier = (1, 1);
    internal (float X, float Y) AppliedCollisionScale { get; private set; } = (1, 1);
    internal float CollisionAngle { get; private set; }

    private void ApplyCollisionTransform(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        if (parameters.TryGetValue("scale", out var horizontal))
        {
            target.collisionScaleMultiplier.X *= horizontal(this).Single;
            if (parameters.TryGetValue("scale.y", out var vertical))
                target.collisionScaleMultiplier.Y *= vertical(this).Single;
            target.AppliedCollisionScale = target.collisionScaleMultiplier;
        }
        if (parameters.TryGetValue("angle", out var angle)) target.CollisionAngle += angle(this).Single;
    }

    internal Func<CollisionBoxKind, bool, CollisionBoxSample>? CollisionBoxesForTriggers { private get; set; }
    internal bool ProjectileTypeCollision => assertions.HasFlag(MovementAssertion.ProjectileTypeCollision);

    internal bool ReadCollisionOverlap(CollisionBoxKind first, int targetId, CollisionBoxKind second,
        FighterStateMachine origin)
    {
        if (PlayerById(targetId) is not { } target) return false;

        if (ScriptCamera?.DepthEnabled == true && !CollisionDepth(first).Touch(MatchPosition.Z, LocalScale,
            target.CollisionDepth(second), target.MatchPosition.Z, target.LocalScale)) return false;

        return FindCharacterContact(first, target, second, origin) is not null;
    }

    private CombatDepth CollisionDepth(CollisionBoxKind kind) => kind == CollisionBoxKind.Attack
        ? ActiveHit?.AttackDepth ?? DefaultAttackDepth : BodyDepth;

    internal int LifeMax { get; private set; }
    private int power;
    private int? sharedPowerMax, scriptPowerMax;
    internal Func<bool>? ReadMaximumPower { get; set; }
    private FighterStateMachine PowerOwner => Roster?.PowerOwner(this) ?? this;
    internal int StoredPower => power;
    internal int Power => PowerOwner.StoredPower;
    internal int PowerMax => scriptPowerMax ?? sharedPowerMax ?? program.PowerMax;

    internal void ConfigurePowerMax(int? maximum) => sharedPowerMax = maximum;

    internal void FillOwnPower() => power = PowerMax;

    internal void RestorePower(int amount)
    {
        var owner = PowerOwner;
        owner.power = owner.ClampPower(amount);
    }

    internal void AddPower(int amount)
    {
        if (amount != 0) SetScriptPower((long)Power + amount);
    }

    internal void SetScriptPower(long amount)
    {
        // Char.setPower permits changes during intros and active rounds.
        if (RoundState >= 3) return;
        var owner = PowerOwner;
        if (ReadMaximumPower?.Invoke() == true) owner.FillOwnPower();
        else owner.power = owner.ClampPower(amount);
    }

    private int ClampPower(long amount) => amount < 0 ? 0 : (int)Math.Min(amount, PowerMax);
    public int HitPauseTime { get; private set; }
    private int contactTime;
    private bool consumedHitDefinition;
    private bool counterHit;
    private enum ContactType { Hit, Guarded, Reversed }
    private ContactType contactType;
    public int MoveContact => contactType == ContactType.Reversed ? 0 : contactTime;
    internal int MoveCountered => counterHit ? contactTime : 0;
    public int MoveReversed => contactType == ContactType.Reversed ? contactTime : 0;
    internal bool MoveHitFrame { get; private set; }
    // MoveHitReset clears the timer, not the most recently contacted character.
    internal int MoveHitPlayerId { get; private set; }
    internal int MoveHitPlayerNumber { get; private set; } = 1;
    internal int MoveHitDefinitionTargetCount => ActiveHit?.CommittedTargetContacts ?? 0;
    internal float MoveHitCornerPushVelocity { get; set; }
    internal (float X, float Y) MoveHitSparkOffset { get; set; }
    // Earned by the current collision pass; consumed after the next action controllers.
    internal int PendingMoveHitPower { get; set; }
    internal bool MoveHitWasOverridden { get; set; }
    internal int UnhittableTime { get; private set; }
    private int hitFacing;
    public int MoveHit => contactType == ContactType.Hit ? MoveContact : 0;
    public int MoveGuarded => contactType == ContactType.Guarded ? MoveContact : 0;
    internal bool MatchesHitDefinitionAttributes(int mask) =>
        MoveType == 'A' && MatchesHitAttributes(ActiveHit?.Attributes ?? 0, mask);

    internal bool MatchesReversalDefinitionAttributes(int mask) =>
        MatchesHitAttributes(ActiveHit?.Reversal.Attributes ?? 0, mask);

    internal bool MatchesReceivedHitAttributes(int mask) => MatchesHitAttributes(ReceivedHitAttributes, mask);

    private static bool MatchesHitAttributes(int attributes, int mask)
    {
        int shared = attributes & mask;
        return (shared & HitFilterDefinition.PostureMask) != 0 && (shared & ~(HitFilterDefinition.PostureMask | int.MinValue)) != 0;
    }
    public int HitCount { get; private set; }
    internal int UniqueHitCount { get; private set; }
    public int GuardCount { get; private set; }
    internal int ReceivedHits { get; private set; }
    // GetHitVar(guardcount) belongs to the defender, unlike the attacker's GuardCount trigger.
    internal int ReceivedGuardCount { get; private set; }
    internal int ReceivedHitCount { get; private set; }
    internal int ReceivedGroundAnimation { get; private set; }
    internal int ReceivedAirAnimation { get; private set; }
    internal int ReceivedFallAnimation { get; private set; } = -1;
    internal int ReceivedHitPriority { get; private set; }
    internal int ReceivedFacing { get; private set; }
    internal HitFlags ReceivedGuardFlags { get; private set; }
    internal int ReceivedDamage { get; private set; }
    internal int HitSourceTeam { get; private set; } = -1;
    internal int HitSourceId { get; private set; } = -1;
    // Keep playerno and teamside in their public, one-based form (including zero and signed script writes).
    internal int HitSourcePlayerNumber { get; private set; } = -1;
    internal int HitSourceProjectileId { get; private set; } = -1;

    internal void RecordHitSource(FighterStateMachine source, HitDefinition hit)
    {
        HitSourceTeam = hit.TeamSide ?? source.TeamSide;
        HitSourceId = source.ScriptId;
        HitSourcePlayerNumber = source.PlayerNumber;
        HitSourceProjectileId = hit.SourceProjectileId;
    }
    internal int ComboCount => Roster?.ComboCount(TeamSide) ?? 0;
    public int HitControlTime { get; private set; }
    public bool GetHitGuarded { get; private set; }
    internal bool GetHitFrame { get; private set; }
    private bool receivedHitInCollisionPass;
    // Unlike the script's frame flag, the collision-pass marker never carries through pause.
    internal bool ThrowProtectedThisCollisionPass =>
        receivedHitInCollisionPass && (ReceivedHitAttributes & HitFilterDefinition.Throws) != 0;
    public bool Guarding { get; private set; }
    public bool InGuardDistance { get; internal set; }
    private bool InGuardState => StateNumber is 120 or >= 130 and <= 132 or 140 or >= 150 and <= 155;
    public int HitShakeTime { get; private set; }
    public int HitTime { get; private set; } = -1;
    public int SlideTime { get; private set; }
    public CombatVector HitVelocity { get; private set; }
    // Authored alternatives survive alongside the velocity actually selected for this contact.
    internal CombatVector GroundHitVelocity { get; private set; }
    internal CombatVector AirHitVelocity { get; private set; }
    internal CombatVector DownHitVelocity { get; private set; }
    internal CombatVector GuardHitVelocity { get; private set; }
    internal CombatVector AirGuardHitVelocity { get; private set; }
    internal CombatVector KoVelocityDelta { get; private set; }
    internal CombatVector HitPositionOffset { get; private set; }
    public bool Alive { get; internal set; } = true;
    internal void FinishKnockout()
    {
        Alive = Control = false;
        if (IsHelper || MoveType == 'H' || needsInitialization) return;
        HitFall = true;
        RequestState(5030);
        StateTime = 1;
    }

    public bool HitFall { get; private set; }
    private float hitStandFriction = float.NaN;
    private float hitCrouchFriction = float.NaN;
    internal float HitStandFriction => float.IsNaN(hitStandFriction)
        ? ReadConstant("movement.stand.friction", .85f) : hitStandFriction;
    internal float HitCrouchFriction => float.IsNaN(hitCrouchFriction)
        ? ReadConstant("movement.crouch.friction", .82f) : hitCrouchFriction;
    // v1.0.0 uses stand friction as the gate even for crouching physics and corner push.
    internal float GetMovementFriction(bool crouching, float fallback) =>
        MoveType == 'H' && !float.IsNaN(hitStandFriction)
            ? (crouching ? hitCrouchFriction : hitStandFriction) : fallback;
    private void ClearHitFriction() => (hitStandFriction, hitCrouchFriction) = (float.NaN, float.NaN);

    internal CombatVector HitAcceleration { get; private set; }
    public float HitGravity => HitAcceleration.Y;
    internal CombatVector FallVelocity { get; private set; }
    public float FallVelocityY => FallVelocity.Y;
    internal int FallDamage { get; private set; }
    internal bool FallKill { get; private set; }
    public int DownRecoveryTime { get; private set; }
    public int FallCount { get; private set; }
    internal bool DownRecover { get; private set; }
    internal bool FallRecover { get; private set; }
    private int fallTime;
    private enum HitReactionPhase { Reversed, None, Hit, Falling }
    private HitReactionPhase collisionReaction = HitReactionPhase.None;

    // Sample once before contacts. A new hit this tick must not change another
    // attacker's F, + or - eligibility midway through collision detection.
    internal void SampleHitReaction()
    {
        if (MoveType == 'H') collisionReaction = HitFall ? HitReactionPhase.Falling : HitReactionPhase.Hit;
    }

    internal bool MatchesReactionFlags(HitFlags flags, FighterStateMachine attacker)
    {
        if (collisionReaction == HitReactionPhase.Falling &&
            (!flags.HasFlag(HitFlags.Falling) || attacker.assertions.HasFlag(MovementAssertion.NoFallHitFlag))) return false;
        bool inHit = collisionReaction is HitReactionPhase.Hit or HitReactionPhase.Falling;
        if (flags.HasFlag(HitFlags.Minus) && inHit) return false;
        return !flags.HasFlag(HitFlags.Plus) || inHit && !InGuardState;
    }
    internal int FallRecoveryTime { get; private set; }
    internal int FallTime => fallTime;
    internal bool CanRecover => FallRecover && fallTime >= FallRecoveryTime;
    private static readonly string[] RecoveryKeys = ["B", "D", "F", "U", "a", "b", "c", "x", "y", "z", "s", "d", "w"];
    internal bool OverAlive { get; set; }
    private bool overKo;
    internal bool OverKo
    {
        get => overKo;
        private set
        {
            overKo = value;
            if (IsPlayerType) Roster?.InvalidateP2(this);
        }
    }
    internal void DisableRoundControl() => Control = false;
    internal void EnterRoundPose(int state)
    {
        OverAlive = true;
        RequestState(state);
    }
    public int HitAnimationType { get; private set; }
    internal int ReceivedHitAttributes { get; private set; }
    internal float ReceivedHitScore { get; set; }
    internal GroundHitType ReceivedHitType { get; private set; }
    internal GroundHitType GroundHitReaction { get; private set; }
    internal GroundHitType AirHitReaction { get; private set; }
    internal int PendingDamage { get; set; }
    // Power is the queued payout. The two nominal outcomes are separate frame accumulators.
    internal int PendingReceivedPower { get; set; }
    internal int ReceivedHitPower { get; private set; }
    internal int ReceivedGuardPower { get; private set; }
    internal int ReceivedHitDamage { get; private set; }
    internal int ReceivedGuardDamage { get; private set; }
    internal bool ReceivedKill { get; private set; }
    internal bool PreventsKnockout(bool guarded) => GlobalNoKo || assertions.HasFlag(MovementAssertion.NoKo) ||
        guarded && assertions.HasFlag(MovementAssertion.NoGuardKo);
    internal bool ReceivedKeepState { get; private set; }
    internal bool AppliesPendingHitDamage => MoveType == 'H' || ReceivedKeepState && !HitOverridden;

    internal void FinishDamageTick()
    {
        ReceivedHitDamage = ReceivedGuardDamage = 0;
        ReceivedHitPower = ReceivedGuardPower = 0;
        ReceivedKeepState = false;
    }
    private int? requestedHitState;
    private bool hasCustomHitState;
    private char forcedHitPosture;
    private FighterStateMachine? requestedHitOwner;
    private bool downHitOffset;
    // GetHitVar.targetedBy stores the remaining points per attacking fighter.
    private Dictionary<int, int> jugglePointsByAttacker = new();
    private int juggleCost;
    internal bool BufferDuringHitPause => HitPauseTime > 0 && program.Constants.GetValueOrDefault("input.pauseonhitpause") != 0;

    // Char.actionRun sets the backing-away flag after the state program, then may
    // execute guard-start or finish guard-end within this same character action.
    private bool trainingAutoGuard;
    private bool AutomaticGuard => ScriptOptions.AutoGuardEnabled || trainingAutoGuard || assertions.HasFlag(MovementAssertion.AutoGuard);

    internal void UpdateGuard(bool autoGuard = false)
    {
        trainingAutoGuard = autoGuard;
        bool backward = Commands.InputTime("B") > 0;
        bool permitsGuard = StateType switch
        {
            'S' => !assertions.HasFlag(MovementAssertion.NoStandGuard),
            'C' => !assertions.HasFlag(MovementAssertion.NoCrouchGuard),
            'A' => !assertions.HasFlag(MovementAssertion.NoAirGuard),
            _ => false
        };
        Guarding = ((controlEnabled || StateNumber == 52) && MoveType == 'I' || InGuardState)
            && (backward || AutomaticGuard) && permitsGuard;
        if (PausedByController) return;
        if (Control && InGuardDistance && Guarding && !InGuardState && (backward || trainingAutoGuard) &&
            !assertions.HasFlag(MovementAssertion.NoHardcodedKeys))
        {
            // Char.actionRun enters guard through changeStateEx after the script can regain
            // control. Only this late path can turn here. actionPrepare still has minus == 3.
            TurnForLegacyStateTransition();
            RequestState(120);
            if (HitPauseTime == 0) RunCurrentState();
        }
        if (HitPauseTime == 0 && StateNumber == 140)
        {
            var anim = Animation?.State;
            if (anim?.Element is null || StateTime >= anim.Value.Time - anim.Value.AnimTime)
            {
                RequestState(StateType switch { 'C' => 11, 'A' => 51, _ => 0 });
                RunCurrentState();
            }
        }
    }

    internal bool CanJuggle(FighterStateMachine target, int? projectileCost = null)
    {
        if (assertions.HasFlag(MovementAssertion.NoJuggleCheck)) return true;
        int remaining = target.jugglePointsByAttacker.GetValueOrDefault(ScriptId, program.JugglePointLimit);
        int cost = projectileCost ?? juggleCost;
        return cost <= remaining ||
            (program.UsesIkemenVersion ? target.collisionReaction != HitReactionPhase.Falling : projectileCost is null && !targets.Contains(target));
    }

    internal void InheritJuggleBudget(FighterStateMachine target)
    {
        if (JuggleOwner is { } owner && target.jugglePointsByAttacker.TryGetValue(owner.ScriptId, out int points))
            target.jugglePointsByAttacker.TryAdd(ScriptId, points);
    }

    internal void RecordJuggleContact(FighterStateMachine target, int? projectileCost, bool fallingStrike)
    {
        int remaining = target.jugglePointsByAttacker.GetValueOrDefault(ScriptId, program.JugglePointLimit);
        if (fallingStrike)
        {
            if (!assertions.HasFlag(MovementAssertion.NoJuggleCheck))
                remaining = unchecked(remaining - (projectileCost ?? juggleCost));
            if (projectileCost is null) juggleCost = 0;
        }
        target.jugglePointsByAttacker[ScriptId] = remaining;
    }

    internal bool HasPendingStrike => requestedHitState is not null || struckThisTick && ReceivedKeepState;
    internal bool HasUninitializedState => needsInitialization;
    // Char.hitResultCheck skips the next override query only after a real
    // get-hit and an immediate state transfer, not a queued default reaction.
    internal bool HitOverrideQueryBlocked => HasUninitializedState && GetHitFrame;

    // Ikemen hitResultCheck compares the defender's pending state author to the
    // HitDef author, even when p2getp1state will choose the defender's own state.
    // Reject this contact without spending it; a later collision pass may accept it.
    internal bool BlocksFollowUpStateTransfer(HitDefinition hit) =>
        receivedHitInCollisionPass && HasUninitializedState && hit.DefenderState >= 0 &&
        stateOwner.PlayerNumber != hit.StateOwner.PlayerNumber;
    internal bool Unguardable => assertions.HasFlag(MovementAssertion.Unguardable);

    // HitDef changes sprite priority while keeping the current draw layer.
    internal void SetHitSpritePriority(int priority) => SpritePriority = priority;

    internal void QueueHitFacing(int direction) => hitFacing = direction;

    internal void ApplyHitFacing()
    {
        // Char.actionRun applies this change after movement and only on an active action tick.
        SetFacing(hitFacing);
        hitFacing = 0;
    }

    internal bool ResolveGuard(HitDefinition hit, float damageMultiplier, bool unguardable, bool training)
    {
        bool attemptsGuard = !unguardable && CanGuard(hit.GuardFlags);
        ReceivedKill = attemptsGuard ? hit.GuardKill : hit.Kill;
        // A later hit cannot revoke lethal damage already buffered on this tick.
        if (PendingDamage >= Life) ReceivedKill = true;
        if (!attemptsGuard) return false;
        int chip = ComputeDamage(hit.GuardDamage, damageMultiplier, absolute: false, kill: hit.GuardKill, boundToLife: true);
        if (Life > chip || training || PreventsKnockout(guarded: true)) return true;
        ReceivedGuardKnockout = true;
        return false;
    }

    private bool CanGuard(HitFlags flags)
    {
        if (!Guarding || HasPendingStrike && !GetHitGuarded) return false;
        if (AutomaticGuard && !PausedByController && HitPauseTime == 0 && !HasPendingStrike)
        {
            bool high = flags.HasFlag(HitFlags.High), low = flags.HasFlag(HitFlags.Low);
            if (high && !low && StateType == 'C') ChangeStateType('S');
            else if (low && !high && StateType == 'S') ChangeStateType('C');
        }
        HitFlags posture = StateType switch { 'S' => HitFlags.High, 'C' => HitFlags.Low, 'A' => HitFlags.Air, _ => 0 };
        return (flags & posture) != 0;
    }

    internal void CommitGuardState()
    {
        // Char.update reapplies the guard flag while a guard animation is active
        // even after the physical back direction has been released.
        if (InGuardState) Guarding = true;
    }

    internal void RecordCounterHit(FighterStateMachine target) => counterHit = target.MoveType == 'A';

    internal void RecordStrike(FighterStateMachine target, bool guarded, bool causesReaction)
    {
        var hit = ActiveHit!;
        hit.BufferTarget(target);
        consumedHitDefinition |= hit.SingleHit;
        contactType = guarded ? ContactType.Guarded : ContactType.Hit;
        contactTime = 1;
        RecordMoveHitPlayer(target);
        if (hit.AttackerUnhittableTime >= 0) UnhittableTime = hit.AttackerUnhittableTime;
        if (guarded) GuardCount = unchecked(GuardCount + hit.NumHits);
        else
        {
            HitCount = unchecked(HitCount + hit.NumHits);
            UniqueHitCount = unchecked(UniqueHitCount + 1);
        }
        if (requestedHitState is null && causesReaction)
        {
            int pause = guarded ? hit.GuardAttackerPause : hit.AttackerPause;
            HitPauseTime = Math.Max(1, pause + (program.RoundsOpponentDistance ? 0 : 1));
        }
    }

    private void RecordMoveHitPlayer(FighterStateMachine player)
    {
        MoveHitFrame = true;
        MoveHitPlayerId = player.ScriptId;
        MoveHitPlayerNumber = player.PlayerNumber;
    }

    internal void RecordComboHit(FighterStateMachine victim, int count)
    {
        victim.ReceivedHits = unchecked(victim.ReceivedHits + count);
        Roster?.AddComboHits(TeamSide, count);
    }

    private void AddScriptHits(int value)
    {
        if (value == 0) return;
        HitCount = unchecked(HitCount + value);
        UniqueHitCount = unchecked(UniqueHitCount + value);
        if (targets.Count > 0)
        {
            if (targets.Find(target => !target.DestroyRequested) is { } victim)
                RecordComboHit(victim, value);
        }
        else if (TeamSide is 1 or 2 && Roster is { } roster)
        {
            // MUGEN also extends an ongoing opposing combo when the attacker has lost its target list.
            foreach (var victim in roster.HitAddOpponents(TeamSide))
                if (victim.ReceivedHits != 0 || victim.MoveType == 'H') RecordComboHit(victim, value);
        }
    }

    internal void RecordReceivedDamage(long lifeDelta)
    {
        // Char.lifeAdd includes the capped damage before lifeSet handles round protection.
        if (lifeDelta < 0)
            ReceivedDamage = unchecked(ReceivedDamage + Math.Min(Life, (int)-lifeDelta));
    }

    private void ClearReceivedCombo() => (ReceivedHits, ReceivedDamage) = (0, 0);

    private void ReceiveContactPalette(HitDefinition hit)
    {
        // Char.hitResultCheck installs a definition after actionFinish. Do not
        // refresh it here: the old effective sample is visible until the next action.
        if (hit.ContactPalette.Time > 0) paletteEffect.Replace(hit.ContactPalette);
    }

    internal void ReceiveReversal(HitDefinition reversal, FighterStateMachine counter, float localRatio, int pauseOffset,
        HitOverrideSlot? hitOverride)
    {
        if (hitOverride is null && !HitOverrideQueryBlocked) ReceiveContactPalette(reversal);
        ActiveHit!.HitFlags = 0;
        if (collisionReaction == HitReactionPhase.None) collisionReaction = HitReactionPhase.Reversed;
        ActiveHit.BufferTarget(counter);
        consumedHitDefinition = true;
        contactType = ContactType.Reversed;
        contactTime = 1;
        RecordMoveHitPlayer(counter);
        if (!HasPendingStrike) HitPauseTime = Math.Max(1, reversal.DefenderShake + pauseOffset);
        if (reversal.DefenderUnhittableTime >= 0) UnhittableTime = reversal.DefenderUnhittableTime;

        // GetHitVar.selectiveReset keeps buffered health damage and the requested state,
        // while ReversalDef replaces the previous reaction's timing and motion.
        ClearHitFriction();
        RecordHitSource(counter, reversal);
        HitShakeTime = HitControlTime = SlideTime = 0;
        HitTime = -1;
        GetHitGuarded = false;
        PendingRedLifeDamage = 0;
        ReceivedHitAttributes = reversal.Attributes;
        ReceivedHitScore = 0;
        HitAnimationType = 0;
        GroundHitReaction = AirHitReaction = ReceivedHitType = GroundHitType.None;
        ReceivedGroundAnimation = ReceivedAirAnimation = ReceivedHitPriority = 0;
        ReceivedFallAnimation = reversal.FallAnimationType;
        ReceivedGuardFlags = 0;
        ReceivedFacing = hitOverride is null ? reversal.DefenderFacing : 0;
        HitVelocity = AirHitVelocity = GroundHitVelocity = DownHitVelocity = default;
        GuardHitVelocity = AirGuardHitVelocity = KoVelocityDelta = default;
        HitAcceleration = new(0, DefaultHitGravity, 0);
        ReceivedKeepState = false;
        fallTime = 0;
        HitFall = !reversal.ForceNoFall && (HitFall || (StateType == 'A' ? reversal.AirFall : reversal.GroundFall));
        FallVelocity = Scale(reversal.FallVelocity, localRatio);
        FallRecover = reversal.FallRecover;
        FallRecoveryTime = reversal.FallRecoveryTime;
        StoreFallImpact(reversal, localRatio);
        DownRecover = reversal.DownRecover;
        DownRecoveryTime = reversal.DownRecoveryTime < 0 ? AuthoredLieDownTime : reversal.DownRecoveryTime;

        if (hitOverride is { } selected)
        {
            SelectHitOverride(selected);
            return;
        }
        if (reversal.DefenderState < 0) return;
        RequestTargetState(reversal.DefenderState, reversal.DefenderUsesAttackerState ? reversal.StateOwner : this);
        ChangeMoveType('H');
    }

    internal void EnterHitFollowUp(HitDefinition hit)
    {
        if (hit.AttackerState < 0) return;
        RequestState(hit.AttackerState, hit.StateOwner);
        Control = false;
    }

    internal void ReceiveStrike(HitDefinition hit, float damageMultiplier, float localRatio, int attackerFacing,
        bool mugenTiming, bool grounded, bool guarded, bool training, bool causesReaction, HitOverrideSlot? hitOverride)
    {
        var hitType = hit.TypeFor(StateType);
        bool inCombo = (MoveType == 'H' || HasPendingStrike) && !GetHitGuarded;
        bool preserveReaction = HitOverrideQueryBlocked;
        if (hitOverride is { } selected) SelectHitOverride(selected);
        bool transfersState = !preserveReaction && hitOverride is null && !guarded && !hit.KeepState;
        var reactionOwner = transfersState && hit.DefenderUsesAttackerState ? hit.StateOwner : this;
        bool customState = transfersState && hit.DefenderState >= 0;
        if (customState)
        {
            ClearAppliedHitOverride();
            pendingHitOverride = null;
            float oldScale = LocalScale;
            RequestState(hit.DefenderState, reactionOwner);
            localRatio *= oldScale / LocalScale;
            ChangeMoveType('H');
            Control = false;
        }
        if (!preserveReaction)
        {
            // Type None still records the original reaction type; only reaction animation sides are adapted.
            ReceivedHitType = hit.TypeFor(StateType);
            bool rearHit = Facing == attackerFacing;
            GroundHitReaction = ReactionForSide(hit.GroundType, rearHit);
            AirHitReaction = ReactionForSide(hit.AirType, rearHit);
            ReceivedKeepState = hit.KeepState;
            // The type-None path still accepts PalFX; a guard or HitOverride does not.
            if (!guarded && hitOverride is null) ReceiveContactPalette(hit);
        }
        if (!guarded && hitOverride is null) ReceivedFacing = hit.DefenderFacing;
        if (!causesReaction) return;
        if (!guarded) sounds.Stop(playerSlot, ScriptId, -1, SoundStopTrigger.Hit);
        GetHitFrame = receivedHitInCollisionPass = true;
        // Accepted hits and guards overwrite both P2 coefficients, including KeepState.
        // Missing parameters stay NaN; friction is not a local-coordinate quantity.
        (hitStandFriction, hitCrouchFriction) = (hit.StandFriction, hit.CrouchFriction);
        // The script can read both nominal outcomes even when only one affects life.
        ReceivedHitPower += hit.PowerGiven;
        ReceivedGuardPower += hit.GuardPowerGiven;
        ReceivedHitDamage += ComputeDamage(hit.Damage, damageMultiplier, absolute: false, kill: true, boundToLife: false);
        ReceivedGuardDamage += ComputeDamage(hit.GuardDamage, damageMultiplier, absolute: false, kill: true, boundToLife: false);
        if (!assertions.HasFlag(guarded ? MovementAssertion.NoGuardDamage : MovementAssertion.NoHitDamage))
            PendingDamage += ComputeDamage(guarded ? hit.GuardDamage : hit.Damage, damageMultiplier,
                absolute: false, kill: ReceivedKill, boundToLife: BoundsHitDamageToLife);
        if (PendingDamage >= Life && !ReceivedKill && Alive) PendingDamage = Life - 1;
        // Later hits still stack their damage without replacing the reaction
        // stored by the previous custom state transfer.
        if (preserveReaction) return;
        bool lethal = !training && PendingDamage >= Life && (ReceivedKill || !Alive);
        HitShakeTime = Math.Max(0, guarded ? hit.GuardDefenderShake : hit.DefenderShake);
        // The common state can convert this shake into hit pause. The contact
        // leaves the preceding reaction speeds, acceleration and state in place.
        if (hit.KeepState) return;
        if (!guarded && hit.DefenderUnhittableTime >= 0) UnhittableTime = hit.DefenderUnhittableTime;

        ReceivedHitAttributes = hit.Attributes;
        ReceivedGuardFlags = hit.GuardFlags;
        ReceivedHitPriority = hit.Priority;
        if (guarded || hitOverride is not null) ReceivedFacing = 0;
        ReceivedGroundAnimation = hit.AnimationType;
        ReceivedAirAnimation = hit.AirAnimationType;
        ReceivedFallAnimation = hit.FallAnimationType;
        ReceivedHitScore = 0;
        StoreFallImpact(guarded ? null : hit, localRatio);
        hasCustomHitState = customState;
        // Match the original branch order: ordinary ground reactions can change posture;
        // custom, guarded and trip reactions take their own paths before the force flags.
        forcedHitPosture = !guarded && !customState && hitType != GroundHitType.Trip
            ? StateType == 'C' && hit.ForceStand ? 'S' : StateType == 'S' && hit.ForceCrouch ? 'C' : '\0'
            : '\0';
        requestedHitOwner = reactionOwner;
        bool airborne = StateType == 'A';
        bool downed = StateType == 'L';
        GetHitGuarded = guarded;
        if (guarded) ReceivedGuardCount = unchecked(ReceivedGuardCount + 1);
        else ReceivedHitCount = inCombo ? unchecked(ReceivedHitCount + 1) : 1;
        SlideTime = guarded ? hit.GuardSlideTime : hit.GroundSlideTime;
        var velocity = guarded ? airborne ? hit.AirGuardVelocity : hit.GuardVelocity
            : airborne || downed && !grounded ? hit.AirVelocity
            : downed ? hit.DownVelocity : hit.GroundVelocity;
        CombatVector ToDefender(CombatVector v) => new(v.X * localRatio * -attackerFacing, v.Y * localRatio, v.Z * localRatio);
        HitVelocity = ToDefender(velocity);
        GroundHitVelocity = ToDefender(hit.GroundVelocity);
        AirHitVelocity = ToDefender(hit.AirVelocity);
        DownHitVelocity = ToDefender(hit.DownVelocity);
        GuardHitVelocity = ToDefender(hit.GuardVelocity);
        AirGuardHitVelocity = ToDefender(hit.AirGuardVelocity);
        KoVelocityDelta = default;
        var acceleration = hit.Acceleration;
        HitAcceleration = new(acceleration.X * localRatio * -attackerFacing,
            acceleration.Y * localRatio, acceleration.Z * localRatio);
        FallVelocity = guarded ? DefaultFallVelocity() : Scale(hit.FallVelocity, localRatio);
        if (!guarded && downed && grounded && !hit.DownBounce && HitVelocity.Y != 0)
            FallVelocity = new(float.NaN, 0, float.NaN);
        // A strike can clear a previously stored fall and still request a new one for this posture.
        bool fallsOnThisHit = airborne ? hit.AirFall : hit.GroundFall;
        HitFall = !guarded && ((!hit.ForceNoFall && HitFall) || fallsOnThisHit);
        FallRecover = !guarded && hit.FallRecover;
        FallRecoveryTime = guarded ? 0 : hit.FallRecoveryTime;
        if (!guarded) fallTime = 0;
        int recovery = hit.DownRecoveryTime < 0 ? AuthoredLieDownTime : hit.DownRecoveryTime;
        if (!guarded && (!downed || DownRecoveryTime > recovery)) DownRecoveryTime = recovery;
        DownRecover = !guarded && hit.DownRecover;
        if (HitFall && HitVelocity.Y == 0 && StateType is 'S' or 'C')
            HitVelocity = HitVelocity with { Y = -.001f * localRatio };
        // The hit time uses the authored launch. The reaction uses KO fall, before KO velocity is added.
        bool airHitTime = airborne || HitVelocity.Y != 0;
        if (lethal && !assertions.HasFlag(MovementAssertion.NoKoFall)) HitFall = true;
        HitAnimationType = HitFall ? hit.FallAnimationType : airborne ? hit.AirAnimationType
            : hit.AnimationType >= 3 && HitVelocity.Y == 0 ? 2 : hit.AnimationType;
        if (lethal && usesKoVelocity && !assertions.HasFlag(MovementAssertion.NoKoVelocity) && StateType is 'S' or 'C' or 'A')
        {
            string key = StateType == 'A' ? "velocity.air.gethit.ko." : "velocity.ground.gethit.ko.";
            float dx = HitVelocity.X, dy = HitVelocity.Y;
            if (StateType != 'A' && dy == 0) dx *= program.Constants[key + "xmul"];
            if (dx != 0) dx -= program.Constants[key + "add.x"] * Math.Sign(dx);
            if (dy <= 0) dy = Math.Min(dy + program.Constants[key + "add.y"], program.Constants[key + "ymin"]);
            KoVelocityDelta = new(dx - HitVelocity.X, dy - HitVelocity.Y, 0);
            HitVelocity = HitVelocity with { X = dx, Y = dy };
        }
        if (guarded && (PendingDamage < Life || training || PreventsKnockout(guarded: true)))
        {
            HitTime = Math.Max(0, hit.GuardHitTime);
            HitControlTime = airborne ? hit.AirGuardControlTime : hit.GuardControlTime;
            requestedHitState = StateType switch { 'S' => 150, 'C' => 152, _ => 154 };
            return;
        }
        HitControlTime = downed ? hit.DownHitTime : airborne ? hit.AirHitTime : hit.GroundHitTime;
        HitTime = Math.Max(0, downed ? hit.DownHitTime : airHitTime ? hit.AirHitTime : hit.GroundHitTime);
        if (mugenTiming && HitTime > 0) HitTime++;
        char reactionPosture = forcedHitPosture == '\0' ? StateType : forcedHitPosture;
        requestedHitState = StateType == 'L' && grounded ? 5080
            : hitType == GroundHitType.Trip ? 5070
            : reactionPosture == 'S' || (reactionPosture == 'C' && !customState && lethal && !PreventsKnockout(guarded: false)) ? 5000
            : reactionPosture == 'C' ? 5010 : 5020;
    }

    private static GroundHitType ReactionForSide(GroundHitType reaction, bool rearHit) => (reaction, rearHit) switch
    {
        (GroundHitType.High, true) => GroundHitType.Low,
        (GroundHitType.Low, true) => GroundHitType.High,
        _ => reaction
    };

    private float customDefense = 1;
    private float fallDefense = 1;
    private bool delayCustomDefenseUntilHit;

    private void SetDefenseMultiplier(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        // stWgi follows the caller's live owner, not the author of a continued
        // block or the redirect recipient. Negative states use the actor itself.
        var versionOwner = executingPositiveState ? stateOwner : this;
        bool legacy = !versionOwner.program.UsesIkemenVersion;
        float value = parameters["value"](this).Single;
        bool reciprocal = parameters.TryGetValue("multype", out var type) ? type(this).Integer == 0 : legacy;
        bool delay = parameters.TryGetValue("onhit", out var onHit) ? onHit(this).Boolean : legacy;
        target.customDefense = reciprocal ? 1f / value : value;
        target.delayCustomDefenseUntilHit = delay;
    }

    internal double FinalDefense { get; private set; }

    internal void UpdateDefense()
    {
        ApplyBufferedSuperDefense();
        float custom = delayCustomDefenseUntilHit && MoveType != 'H' ? 1 : customDefense;
        FinalDefense = DefenseBase * custom * superDefenseFactor * fallDefense / 100f;
    }

    internal void AdvanceHitRecovery()
    {
        if (HitPauseTime > 0) return;
        if (MoveType != 'H' && collisionReaction != HitReactionPhase.Reversed) collisionReaction = HitReactionPhase.None;
        if (program.UsesIkemenVersion && MoveType != 'A') juggleCost = 0;
        if (MoveType == 'H')
        {
            if (GetHitGuarded) ClearReceivedCombo();
            if (HitShakeTime > 0) HitShakeTime--;
            if (HitFall) fallTime++;
        }
        else if (!Dizzy)
        {
            ClearReceivedCombo();
            ReceivedHitScore = 0;
            ReceivedGuardCount = 0;
            superDefenseFactor = 1;
            fallDefense = 1;
            fallShake = fallShake with { Time = 0 };
            HitShakeTime = 0;
            HitFall = false;
            FallCount = 0;
            // Fresh and explicitly cleared IDs stay -1; ordinary recovery from a hit leaves raw 0.
            lastHitId >>= 31;
            DownRecoveryTime = AuthoredLieDownTime;
        }
        if (HitShakeTime <= 0 && HitTime >= 0) HitTime--;
        if (DownRecoveryTime > 0 && StateNumber == 5110) DownRecoveryTime--;
        if (MoveType == 'H' && StateTime == 1 && StateNumber is 5070 or 5100)
        {
            if (!assertions.HasFlag(MovementAssertion.NoFallDefenseUp)) fallDefense *= program.FallDefenseFactor;
            if (!assertions.HasFlag(MovementAssertion.NoFallCount)) FallCount++;
            if (StateNumber == 5100 && FallCount > 1)
            {
                if (DownRecoveryTime > 0) DownRecoveryTime /= 2;
                if (DownRecoveryTime <= 10) ApplyRepeatedFallHitFilter();
            }
        }
        if (StateNumber == 5150) OverKo = true;
    }

    private float HitGravityScale =>
        ReadConstant("default.legacyfallyvelyaccel", 0) == 1 ? 1 : LocalScale * (320f / gameWidth);

    internal float DefaultHitGravity => .35f / HitGravityScale;

    internal float DefaultFallVelocityY => -4.5f / HitGravityScale;

    private CombatVector DefaultFallVelocity() => new(float.NaN, DefaultFallVelocityY, float.NaN);

    private void SetGetHitVariables(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters, "GetHitVarSet") is not { } target) return;
        float scale = LocalScale / target.LocalScale;
        if (parameters.TryGetValue("airtype", out var airType)) target.AirHitReaction = (GroundHitType)airType(this).Integer;
        if (parameters.TryGetValue("animtype", out var animation)) target.HitAnimationType = animation(this).Integer;
        if (parameters.TryGetValue("attr", out var attributes)) target.ReceivedHitAttributes = attributes(this).Integer;
        // Write the raw hit ID (including negatives); the trigger clamps only on read,
        // while collision filters still distinguish explicit zero from a missing ID.
        if (parameters.TryGetValue("chainid", out var chainId)) target.lastHitId = chainId(this).Integer;
        // The original evaluates each field after applying the previous field, in the compiler's parameter order.
        if (parameters.TryGetValue("crouch.friction", out var crouchFriction))
            target.hitCrouchFriction = crouchFriction(this).Single;
        if (parameters.TryGetValue("ctrltime", out var controlTime)) target.HitControlTime = controlTime(this).Integer;
        if (parameters.TryGetValue("damage", out var damage)) target.PendingDamage = damage(this).Integer;
        if (parameters.TryGetValue("dizzypoints", out var dizzy)) target.PendingDizzyDamage = dizzy(this).Integer;
        if (parameters.TryGetValue("down.recover", out var down)) target.DownRecover = down(this).Boolean;
        if (parameters.TryGetValue("down.recovertime", out var recoverTime)) target.DownRecoveryTime = recoverTime(this).Integer;
        if (parameters.TryGetValue("fall", out var fallFlag)) target.HitFall = fallFlag(this).Boolean;
        if (parameters.TryGetValue("fall.damage", out var fallDamage)) target.FallDamage = fallDamage(this).Integer;
        SetFallShakeVariables(target, parameters, scale);
        if (parameters.TryGetValue("fall.kill", out var fallKill)) target.FallKill = fallKill(this).Boolean;
        if (parameters.TryGetValue("fall.recover", out var fall)) target.FallRecover = fall(this).Boolean;
        if (parameters.TryGetValue("fall.recovertime", out var fallRecoveryTime)) target.FallRecoveryTime = fallRecoveryTime(this).Integer;
        if (parameters.TryGetValue("fall.xvel", out var fallX)) target.FallVelocity = target.FallVelocity with { X = fallX(this).Single * scale };
        if (parameters.TryGetValue("fall.yvel", out var fallY)) target.FallVelocity = target.FallVelocity with { Y = fallY(this).Single * scale };
        if (parameters.TryGetValue("fall.zvel", out var fallZ)) target.FallVelocity = target.FallVelocity with { Z = fallZ(this).Single * scale };
        if (parameters.TryGetValue("fallcount", out var fallCount)) target.FallCount = fallCount(this).Integer;
        // This raw hit type is separate from the type sampled at the last collision.
        if (parameters.TryGetValue("groundtype", out var groundType)) target.GroundHitReaction = (GroundHitType)groundType(this).Integer;
        if (parameters.TryGetValue("guardcount", out var guardCount)) target.ReceivedGuardCount = guardCount(this).Integer;
        if (parameters.TryGetValue("guarded", out var guarded)) target.GetHitGuarded = guarded(this).Boolean;
        if (parameters.TryGetValue("guardpoints", out var guard)) target.PendingGuardDamage = guard(this).Integer;
        // In Ikemen GO v1.0.0 the authored hitcount parameter emits the hittime opcode, not the hitcount opcode.
        if (parameters.TryGetValue("hitcount", out var legacyHitTime)) target.HitTime = legacyHitTime(this).Integer;
        if (parameters.TryGetValue("hitshaketime", out var shakeTime)) target.HitShakeTime = shakeTime(this).Integer;
        if (parameters.TryGetValue("hittime", out var hitTime)) target.HitTime = hitTime(this).Integer;
        if (parameters.TryGetValue("playerid", out var playerId)) target.HitSourceId = playerId(this).Integer;
        if (parameters.TryGetValue("playerno", out var playerNo)) target.HitSourcePlayerNumber = playerNo(this).Integer;
        if (parameters.TryGetValue("projid", out var projectileId)) target.HitSourceProjectileId = projectileId(this).Integer;
        if (parameters.TryGetValue("redlife", out var redLife)) target.PendingRedLifeDamage = redLife(this).Integer;
        if (parameters.TryGetValue("stand.friction", out var standFriction))
            target.hitStandFriction = standFriction(this).Single;
        if (parameters.TryGetValue("slidetime", out var slideTime)) target.SlideTime = slideTime(this).Integer;
        if (parameters.TryGetValue("teamside", out var teamSide)) target.HitSourceTeam = teamSide(this).Integer;
        if (parameters.TryGetValue("xvel", out var x)) target.HitVelocity = target.HitVelocity with { X = x(this).Single * scale };
        if (parameters.TryGetValue("xaccel", out var xAcceleration))
            target.HitAcceleration = target.HitAcceleration with { X = xAcceleration(this).Single * scale };
        if (parameters.TryGetValue("yaccel", out var yAcceleration))
            target.HitAcceleration = target.HitAcceleration with { Y = yAcceleration(this).Single * scale };
        if (parameters.TryGetValue("zaccel", out var zAcceleration))
            target.HitAcceleration = target.HitAcceleration with { Z = zAcceleration(this).Single * scale };
        if (parameters.TryGetValue("yvel", out var y)) target.HitVelocity = target.HitVelocity with { Y = y(this).Single * scale };
        if (parameters.TryGetValue("zvel", out var z)) target.HitVelocity = target.HitVelocity with { Z = z(this).Single * scale };
    }

    private void ApplyHitFallSet(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { } target) return;
        int flag = parameters.TryGetValue("value", out var fall) ? fall(this).Integer : -1;
        // The original skips velocity expressions without an attacker and commits after reading all operands.
        if (target.jugglePointsByAttacker.Count != 0)
        {
            float x = parameters.TryGetValue("xvel", out var horizontal) ? horizontal(this).Single : float.NaN;
            float y = parameters.TryGetValue("yvel", out var vertical) ? vertical(this).Single : float.NaN;
            target.FallVelocity = target.FallVelocity with
            {
                X = float.IsNaN(x) ? target.FallVelocity.X : x,
                Y = float.IsNaN(y) ? target.FallVelocity.Y : y,
            };
        }
        if (flag >= 0) target.HitFall = flag != 0;
    }

    private void ApplyHitFallVelocity()
    {
        if (MoveType != 'H') return;
        if (!float.IsNaN(FallVelocity.X)) VelocityX = FallVelocity.X;
        VelocityY = FallVelocity.Y;
        if (!float.IsNaN(FallVelocity.Z)) VelocityZ = FallVelocity.Z;
    }

    private void StoreFallImpact(HitDefinition? hit, float localRatio)
    {
        FallDamage = hit?.FallDamage ?? 0;
        FallKill = hit?.FallKill ?? false;
        StoreFallShake(hit?.FallShake ?? default, localRatio);
    }

    private void AddScriptLife(Dictionary<string, CnsExpression> parameters)
    {
        // LifeAdd's redirect discovery visits a scalar packet even when the target is invalid.
        // Every later packet is also scalar, so the saved buffer length is one on all executed paths.
        VisitScriptArgumentGroup(1);
        if (ResolveControllerTarget(parameters, "LifeAdd", scriptConsole: true) is not { } target) return;
        bool absolute = parameters.TryGetValue("absolute", out var abs) && abs(this).Boolean;
        bool kill = !parameters.TryGetValue("kill", out var lethal) || lethal(this).Boolean;
        int amount = parameters["value"](this).Integer;
        // A continued SelfState can change the caller's active bank while the old block still runs.
        // Legacy positive healing uses life points; negative phases use the caller's own version.
        bool legacyHealing = amount > 0 && !(executingPositiveState ? stateOwner : this).program.UsesIkemenVersion;
        target.ApplyLifeAddition(amount, kill, absolute || legacyHealing);
        target.ReceivedKill = kill;
    }

    private void ApplyLifeAddition(double amount, bool kill, bool absolute = false)
    {
        if (amount == 0) return;
        double change = absolute ? amount : amount / FinalDefense;
        if (change is > -1 and < 0) change = -1;
        long delta = (long)Math.Round(change, MidpointRounding.AwayFromZero);
        RecordReceivedDamage(delta);
        if (Alive && ProtectRoundDamage) return;
        int next = unchecked((int)(Life + delta));
        if ((delta > 0 && next < Life) || (delta < 0 && next > Life)) next = 0;
        // At zero HP a nonlethal hit revives only a legacy recipient. A continuing
        // block can have switched its live state owner before reaching this call.
        if (!kill && next <= 0 && (Life > 0 || !(executingPositiveState ? stateOwner : this).program.UsesIkemenVersion))
            next = 1;
        Life = Math.Clamp(next, 0, LifeMax);
    }

    private void ApplyFallDamage(Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters) is not { MoveType: 'H' } target) return;
        target.ApplyLifeAddition(-(double)target.FallDamage, target.FallKill);
        target.FallDamage = 0;
    }

    internal void GetUpFromGround()
    {
        if (StateNumber != 5110 || StateTime < 1 || DownRecoveryTime > 0 || !Alive || assertions.HasFlag(MovementAssertion.NoGetUp)) return;
        RequestState(5120);
        RunCurrentState();
    }

    internal void ApplyDownHitOffset()
    {
        if (!downHitOffset) return;
        downHitOffset = false;
        ApplyPositionOnUnboundAxes(MatchPosition with
        {
            X = MatchPosition.X + DownHitOffsetInActiveCoordinates("movement.down.gethit.offset.x"),
            Y = MatchPosition.Y + DownHitOffsetInActiveCoordinates("movement.down.gethit.offset.y")
        });

        // Char.posUpdate converts through game coordinates, preserving these two float operations.
        float DownHitOffsetInActiveCoordinates(string key) => program.Constants[key] * HomeLocalScale / LocalScale;
    }

    internal void QueueHitDistance(HitDistanceBounds bounds, CombatVector origin, int direction,
        FighterStateMachine attacker, bool guarded, bool allowBinding)
    {
        var current = MatchPosition;
        float attackerScale = attacker.LocalScale;
        float toAttacker = LocalScale / attackerScale, toDefender = attackerScale / LocalScale;
        var min = bounds.Minimum;
        var max = bounds.Maximum;
        float minX = origin.X + direction * min.X;
        float maxX = origin.X + direction * max.X;
        float relativeX = current.X * toAttacker;
        float x = float.NaN;
        // The original X minimum check reads the defender's local position directly.
        if (direction < 0 ? current.X > minX : current.X < minX) x = minX;
        if (direction < 0 ? relativeX < maxX : relativeX > maxX) x = maxX;
        float y = !guarded || StateType == 'A' ? Limit(current.Y, origin.Y, min.Y, max.Y) : float.NaN;
        float z = Limit(current.Z, origin.Z, min.Z, max.Z);
        HitPositionOffset = new(Offset(current.X, x, HitPositionOffset.X), Offset(current.Y, y, HitPositionOffset.Y),
            Offset(current.Z, z, HitPositionOffset.Z));
        if (allowBinding && bounds.BindTime != 0)
        {
            var bindOffset = new CombatVector(float.IsNaN(x) ? float.NaN : min.X * toDefender,
                float.IsNaN(y) ? float.NaN : min.Y * toDefender, float.IsNaN(z) ? float.NaN : min.Z * toDefender);
            int time = bounds.BindTime + (bounds.BindTime > 0 && !attacker.PausedByController ? 1 : 0);
            BindToTarget(attacker, bindOffset, time);
        }

        float Limit(float currentPosition, float source, float lower, float upper)
        {
            float relative = currentPosition * toAttacker;
            return relative > source + upper ? source + upper : relative < source + lower ? source + lower : float.NaN;
        }

        float Offset(float currentPosition, float destination, float previous) =>
            float.IsNaN(destination) ? previous : destination * toDefender - currentPosition;
    }

    internal void ApplyHitPositionOffset()
    {
        if (MoveType != 'H' || HitPositionOffset == default) return;
        var current = MatchPosition;
        var offset = HitPositionOffset;
        MatchPosition = new(offset.X != 0 ? current.X + offset.X : current.X,
            offset.Y != 0 ? current.Y + offset.Y : current.Y, offset.Z != 0 ? current.Z + offset.Z : current.Z);
        HitPositionOffset = default;
    }

    internal void FinishCollisionTick()
    {
        ActiveHit?.CommitTargets();
        if (consumedHitDefinition)
        {
            if (ActiveHit is { } hit)
            {
                hit.Attributes = (hit.Attributes & ~HitFilterDefinition.PostureMask) |
                    HitFilterDefinition.Posture(StateType) | int.MinValue;
                hit.Reversal = hit.Reversal with { Attributes = hit.Reversal.Attributes | int.MinValue };
            }
            consumedHitDefinition = false;
        }
        if (requestedHitState is { } next)
        {
            requestedHitState = null;
            if (!hitOverrideKeepsState)
            {
                // The reaction owns the history update; its incoming StateDef must
                // not record H again and erase that value when it initializes.
                preserveMoveTypeHistoryOnInit = true;
                ChangeMoveType('H');
                Control = false;
                HitPauseTime = 0;
                if (hasCustomHitState)
                    PreviousState = next;
                else
                {
                    if (forcedHitPosture != '\0') ChangeStateType(forcedHitPosture);
                    RequestState(next, requestedHitOwner);
                }
                if (next == 5080 && MatchPosition.Y == 0 && HitVelocity.Y != 0) downHitOffset = true;
            }
            hasCustomHitState = false;
            forcedHitPosture = '\0';
            requestedHitOwner = null;
        }
        if (!hitOverrideKeepsState && pendingHitOverride is { State: >= 0 } hitOverride)
            RequestState(hitOverride.State, this);
        pendingHitOverride = null;
        hitOverrideKeepsState = false;
        if (PausedByController) return;
        StepHitPauseTimer();
        if (DownRecover && DownRecoveryTime > 0 && !assertions.HasFlag(MovementAssertion.NoFastRecover) && (FallCount > 0 || StateType == 'L')
            && Array.Exists(RecoveryKeys, key => Commands.InputTime(key) == 1))
            DownRecoveryTime -= Random.Range(1, (DownRecoveryTime + 1) / 2);
    }

    private void StepHitPauseTimer()
    {
        if (HitPauseTime > 0) HitPauseTime--;
    }

    private void ClearHitCount() => (HitCount, UniqueHitCount, GuardCount) = (0, 0, 0);

    private void ClearMoveHit() => (contactTime, counterHit) = (0, false);

    internal void ClearContactFrameFlags()
    {
        if (!PausedByController) MoveHitFrame = GetHitFrame = false;
    }
}
