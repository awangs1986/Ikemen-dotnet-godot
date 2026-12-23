// Ikemen GO v1.0.0 char.go HitDef.reset/finalizeParams and bytecode.go hitDef.Run/modifyHitDef.Run.
using System;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

internal sealed record HitDefinitionScript(Action<FighterStateMachine, HitDefinition>[] Fields,
    bool HasHitOnce, bool HasForceStand, bool HasAirFall)
{
    internal void Apply(FighterStateMachine caller, HitDefinition hit)
    {
        foreach (var write in Fields) write(caller, hit);
    }
}

public sealed partial class FighterStateMachine
{
    internal int HitSparkNumber => ActiveHit?.Spark.Group ?? program.DefaultSpark;
    internal int GuardSparkNumber => ActiveHit?.GuardSpark.Group ?? program.DefaultGuardSpark;

    private void ApplyHitDefinition(StateController controller)
    {
        if (ResolveControllerTarget(controller.Parameters) is not { } owner) return;
        var script = controller.HitFields!;
        if (controller.Kind is "modifyhitdef" or "modifyreversaldef")
        {
            if (owner.ActiveHit is not { } current) return;
            if (controller.Kind == "modifyreversaldef" ? !current.IsReversal : current.IsReversal || current.Attributes <= 0) return;
            // runSub writes directly into the connecting move. No new targets, inheritance or juggle recharge.
            script.Apply(this, current);
            owner.GuardDistance = current.GuardDistance;
            return;
        }

        var hit = owner.program.NewHit(owner, projectile: false);
        owner.ActiveHit = hit;
        // bytecode.go sets the MUGEN 1.1 fallback only on a fresh HitDef,
        // using the executing state version even when the attack is redirected.
        if (controller.Kind == "hitdef" && UsesMugen11StateRules)
            hit.ContactPalette = hit.ContactPalette with { InvertBlend = -2 };
        script.Apply(this, hit);
        owner.program.FinishHit(owner, hit, script);
        owner.GuardDistance = hit.GuardDistance;
        if (owner.UsesIkemenStateRules && hit.AirJuggleCost is { } cost) owner.juggleCost = cost;
    }
}

public sealed partial class FighterStateProgram
{
    internal const HitFlags DefaultHitFlags = HitFlags.High | HitFlags.Low | HitFlags.Air | HitFlags.Falling;

    internal HitDefinition NewHit(FighterStateMachine owner, bool projectile)
    {
        var unset = HitDefinition.Unspecified;
        return new()
        {
            StateOwner = projectile ? owner.ExecutingStateOwner : owner.StateOwner,
            TeamSide = owner.TeamSide,
            Kill = true, GuardKill = true, FallKill = true, FallRecover = true, DownRecover = true,
            GroundType = GroundHitType.High, AirType = (GroundHitType)(-1), AirAnimationType = -1, FallAnimationType = -1,
            HitFlags = DefaultHitFlags, TargetBox = (CollisionBoxKind)(-1),
            GuardDistance = projectile ? owner.AuthoredSize.ProjectileGuardDistance : owner.GuardDistance,
            AttackDepth = owner.DefaultAttackDepth, Priority = 4, NumHits = 1, AttackerState = -1, DefenderState = -1,
            GuardAttackerPause = int.MinValue, GuardDefenderShake = int.MinValue, GuardHitTime = int.MinValue,
            GuardSlideTime = int.MinValue, GuardControlTime = int.MinValue, AirGuardControlTime = int.MinValue,
            AttackerUnhittableTime = int.MinValue, DefenderUnhittableTime = int.MinValue, AttackerSpritePriority = int.MinValue,
            PowerEarned = int.MinValue, PowerGiven = int.MinValue, GuardPowerEarned = int.MinValue, GuardPowerGiven = int.MinValue,
            DizzyDamage = int.MinValue, GuardPointsDamage = int.MinValue, HitRedLifeDamage = int.MinValue, GuardRedLifeDamage = int.MinValue,
            AirHitTime = 20, DownHitTime = 20, FallRecoveryTime = 4, DownRecoveryTime = -1,
            GuardVelocity = unset with { Y = 0 }, AirGuardVelocity = unset, DownVelocity = unset,
            FallVelocity = new(float.NaN, owner.DefaultFallVelocityY, 0), Acceleration = new(0, owner.DefaultHitGravity, 0),
            CornerPush = new(float.NaN, float.NaN, float.NaN, float.NaN, float.NaN),
            ContactShake = EnvironmentShakeSettings.Idle, FallShake = EnvironmentShakeSettings.Idle,
            Spark = new("f", DefaultSpark, 0), GuardSpark = new("f", DefaultGuardSpark, 0),
            Sound = new("f", -1, 0), GuardSound = new("f", -1, 0),
            SoundChannel = owner.DefaultImpactSoundChannel(false), GuardSoundChannel = owner.DefaultImpactSoundChannel(true),
        };
    }

    internal void FinishHit(FighterStateMachine owner, HitDefinition hit, HitDefinitionScript script)
    {
        if ((hit.Attributes & ~HitFilterDefinition.PostureMask) == 0) hit.Attributes = 0;
        if (!script.HasHitOnce) hit.SingleHit = (hit.Attributes & HitFilterDefinition.Throws) != 0;
        if (!script.HasForceStand) hit.ForceStand = hit.GroundVelocity.Y != 0;
        if (!script.HasAirFall) hit.AirFall = hit.GroundFall;
        if ((int)hit.TargetBox < 0) hit.TargetBox = hit.IsReversal ? CollisionBoxKind.Attack : CollisionBoxKind.Hurt;
        if ((int)hit.AirType < 0) hit.AirType = hit.GroundType;
        if (hit.AirAnimationType < 0) hit.AirAnimationType = hit.AnimationType;
        if (hit.FallAnimationType < 0) hit.FallAnimationType = Math.Max(3, hit.AirAnimationType);
        hit.GuardVelocity = InheritAxes(hit.GuardVelocity, hit.GroundVelocity);
        var air = hit.AirVelocity;
        hit.AirGuardVelocity = InheritAxes(hit.AirGuardVelocity, new(air.X * 1.5f, air.Y * .5f, air.Z * 1.5f));
        hit.DownVelocity = InheritAxes(hit.DownVelocity, air);
        var push = hit.CornerPush;
        float ground = Inherit(push.Ground, (hit.Attributes & 4) != 0 ? 0 :
            owner.UsesIkemenStateRules ? hit.GroundVelocity.X : hit.GuardVelocity.X * 1.3f);
        hit.CornerPush = new(ground, Inherit(push.Air, ground), Inherit(push.Down, ground), Inherit(push.Guard, ground),
            Inherit(push.AirGuard, ground));
        if (hit.DistanceBounds is { } bounds)
            hit.DistanceBounds = bounds with { Minimum = InheritAxes(hit.SnapOffset, bounds.Minimum),
                Maximum = InheritAxes(hit.SnapOffset, bounds.Maximum) };
        string category = (hit.Attributes & HitFilterDefinition.HyperHitMask) != 0 ? "super" : "default";
        int Scaled(int damage, string suffix) => (int)(damage * Constants[category + suffix]);
        if (hit.PowerEarned == int.MinValue) hit.PowerEarned = Scaled(hit.Damage, ".attack.lifetopowermul");
        if (hit.PowerGiven == int.MinValue) hit.PowerGiven = Scaled(hit.Damage, ".gethit.lifetopowermul");
        if (hit.GuardPowerEarned == int.MinValue) hit.GuardPowerEarned = (int)(hit.PowerEarned * .5f);
        if (hit.GuardPowerGiven == int.MinValue) hit.GuardPowerGiven = (int)(hit.PowerGiven * .5f);
        if (hit.DizzyDamage == int.MinValue) hit.DizzyDamage = Scaled(hit.Damage, ".lifetodizzypointsmul");
        if (hit.GuardPointsDamage == int.MinValue) hit.GuardPointsDamage = Scaled(hit.Damage, ".lifetoguardpointsmul");
        float redLife = owner.ReadConstant(category + ".lifetoredlifemul", .75f);
        if (hit.HitRedLifeDamage == int.MinValue) hit.HitRedLifeDamage = (int)(hit.Damage * redLife);
        if (hit.GuardRedLifeDamage == int.MinValue) hit.GuardRedLifeDamage = (int)(hit.GuardDamage * redLife);

        ApplyHitTimings(owner, hit);
        if (hit.AttackerUnhittableTime == int.MinValue || hit.DefenderUnhittableTime == int.MinValue)
        {
            int protection = unchecked(hit.AttackerPause + 1);
            bool isThrow = (hit.Attributes & HitFilterDefinition.Throws) != 0;
            if (hit.AttackerUnhittableTime == int.MinValue)
                hit.AttackerUnhittableTime = isThrow ? protection : -1;
            if (hit.DefenderUnhittableTime == int.MinValue)
                hit.DefenderUnhittableTime = hit.IsReversal || isThrow ? protection : -1;
        }
    }

    private static float Inherit(float value, float fallback) => float.IsNaN(value) ? fallback : value;
    private static CombatVector InheritAxes(CombatVector value, CombatVector fallback) =>
        new(Inherit(value.X, fallback.X), Inherit(value.Y, fallback.Y), Inherit(value.Z, fallback.Z));

    private void ApplyHitTimings(FighterStateMachine owner, HitDefinition hit)
    {
        void ApplyPause(HitPauseParameters? configured)
        {
            if (configured is null) return;
            hit.AttackerPause = configured.AttackerOnHit ?? hit.AttackerPause;
            hit.DefenderShake = configured.DefenderOnHit ?? hit.DefenderShake;
            hit.GuardAttackerPause = configured.AttackerOnGuard ?? hit.GuardAttackerPause;
            hit.GuardDefenderShake = configured.DefenderOnGuard ?? hit.GuardDefenderShake;
        }
        ApplyPause(HitPause);
        if (hit.GuardAttackerPause == int.MinValue) hit.GuardAttackerPause = hit.AttackerPause;
        if (hit.GuardDefenderShake == int.MinValue) hit.GuardDefenderShake = hit.DefenderShake;
        if (MoveTimings is not null && MoveTimings.TryGetValue(owner.StateNumber, out var move))
        {
            ApplyPause(move.HitPause);
            hit.GuardHitTime = move.GuardHitTime ?? hit.GuardHitTime;
        }
        if (hit.GuardHitTime == int.MinValue) hit.GuardHitTime = owner.UsesIkemenStateRules ? hit.GroundHitTime : hit.GroundSlideTime;
        if (hit.GuardSlideTime == int.MinValue) hit.GuardSlideTime = hit.GuardHitTime;
        if (hit.GuardControlTime == int.MinValue) hit.GuardControlTime = hit.GuardSlideTime;
        if (hit.AirGuardControlTime == int.MinValue) hit.AirGuardControlTime = hit.GuardControlTime;
    }
}
