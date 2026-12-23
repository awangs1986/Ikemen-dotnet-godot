// Ikemen GO v1.0.0 compiler.go attr/paramAnimtype/paramHittype, compiler_functions.go
// hitDefSub, bytecode.go hitDef.Run and char.go HitDef.reset/finalizeParams.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

[Flags]
internal enum HitFlags
{
    High = 1, Low = 2, Air = 4, Down = 8, Falling = 16, Projectile = 32, Minus = 64, Plus = 128
}

internal enum TradeType { Hit, Miss, Dodge }
internal enum GroundHitType { None, High, Low, Trip }

public readonly record struct HitResource(string Library, int Group, int Number);

internal readonly record struct HitGuardDistance(CombatVector Front, CombatVector Back);

internal readonly record struct HitCornerPush(float Ground, float Air, float Down, float Guard, float AirGuard)
{
    internal float? For(char posture, bool guarded) => (posture, guarded) switch
    {
        ('S' or 'C', false) => Ground,
        ('A', false) => Air,
        ('L', false) => Down,
        ('S' or 'C', true) => Guard,
        ('A', true) => AirGuard,
        _ => null,
    };
}

internal readonly record struct HitAttributeFilter(int Attributes, HitFlags? Guard, HitFlags? ExcludedGuard)
{
    internal bool Matches(HitDefinition incoming, int attackerPosture, bool unguardable)
    {
        return (Attributes & attackerPosture & HitFilterDefinition.PostureMask) != 0
            && (Attributes & incoming.Attributes & ~HitFilterDefinition.PostureMask) != 0
            && (Guard is not { } wanted || (!unguardable && (wanted & incoming.GuardFlags) != 0))
            && (ExcludedGuard is not { } excluded || unguardable || (excluded & incoming.GuardFlags) == 0);
    }
}

internal readonly record struct HitDistanceBounds(CombatVector Minimum, CombatVector Maximum, int BindTime);

internal sealed class HitDefinition
{
    internal int Attributes, Priority, Damage, GuardDamage, AttackerPause, DefenderShake;
    internal bool Kill, GuardKill;
    internal int AttackerUnhittableTime, DefenderUnhittableTime;
    internal int AttackerSpritePriority, DefenderSpritePriority;
    internal int AttackerFacing, AttackerGetDefenderFacing, DefenderFacing;
    internal int AttackerState, DefenderState;
    internal bool DefenderUsesAttackerState;
    internal FighterStateMachine StateOwner = null!;
    internal int GroundHitTime, AirHitTime, DownHitTime, GroundSlideTime, AnimationType, AirAnimationType, FallAnimationType;
    internal bool GroundFall, AirFall, ForceStand, ForceCrouch, ForceNoFall, FallRecover, DownRecover, DownBounce;
    internal CombatVector Acceleration;
    internal bool KeepState;
    internal CombatVector FallVelocity;
    internal int FallRecoveryTime, DownRecoveryTime;
    internal int FallDamage;
    internal bool FallKill;
    internal int GuardAttackerPause, GuardDefenderShake, GuardHitTime, GuardSlideTime, GuardControlTime, AirGuardControlTime;
    internal int PowerEarned, PowerGiven, GuardPowerEarned, GuardPowerGiven;
    internal int NumHits;
    internal int DizzyDamage, GuardPointsDamage, HitRedLifeDamage, GuardRedLifeDamage;
    internal int? AirJuggleCost;
    internal HitFlags HitFlags, GuardFlags;
    internal GroundHitType GroundType, AirType;
    internal TradeType Trade;
    internal CombatVector GroundVelocity, GuardVelocity, SparkOffset;
    internal CombatVector AirVelocity, AirGuardVelocity, DownVelocity;
    internal HitGuardDistance GuardDistance;
    internal CombatDepth AttackDepth;
    internal HitCornerPush CornerPush;
    internal float StandFriction = float.NaN, CrouchFriction = float.NaN;
    internal HitDistanceBounds? DistanceBounds;
    internal static CombatVector Unspecified => new(float.NaN, float.NaN, float.NaN);
    internal CombatVector SnapOffset = Unspecified;
    internal HitDistanceBounds Bounds => DistanceBounds ?? new(Unspecified, Unspecified, 0);
    // HitDef.reset uses 255, not the standalone PalFX controller's 256.
    internal CharacterPalFxDefinition ContactPalette = new(0, 1, 0, default, new(255, 255, 255),
        default, default, default, default, false);
    internal EnvironmentShakeSettings ContactShake, FallShake;
    internal bool IgnoreReversal;
    internal HitAttributeFilter Reversal;
    internal bool? MissOnOverride;
    internal bool MissesOverride(bool projectile) => MissOnOverride ?? (!projectile && (AttackerState >= 0 || DefenderState >= 0));
    internal bool IsReversal => Reversal.Attributes > 0;
    internal CollisionBoxKind TargetBox, RequiredBox;
    internal int DetectionRank => IsReversal ? 2 : Attributes > 0 ? 1 : 0;

    internal GroundHitType TypeFor(char targetState) => targetState == 'A' ? AirType : GroundType;
    internal HitResource Spark, GuardSpark, Sound, GuardSound;
    internal float SparkAngle, GuardSparkAngle;
    internal CombatVector SparkScale = new(1, 1, 1), GuardSparkScale = new(1, 1, 1);

    internal float ImpactAngle(bool guarded) => guarded ? GuardSparkAngle : SparkAngle;
    internal CombatVector ImpactScale(bool guarded) => guarded ? GuardSparkScale : SparkScale;
    internal int SoundChannel, GuardSoundChannel;
    internal float AttackerScore = float.NaN, DefenderScore = float.NaN;
    internal int TargetSlot { get; private set; }
    internal const int MaxChainExclusions = 8;
    internal int HitId;
    internal int SourceProjectileId = -1;
    internal int ChainId = -1;
    private int[]? noChainIds;

    internal bool ExcludesChainFrom(int hitId) =>
        hitId >= 0 && noChainIds is not null && Array.IndexOf(noChainIds, hitId) >= 0;

    internal void SetNoChainId(int index, int hitId)
    {
        // Modifiers only overwrite authored positions; absent positions keep their previous IDs.
        if (noChainIds is null)
        {
            noChainIds = new int[MaxChainExclusions];
            Array.Fill(noChainIds, -1);
        }
        noChainIds[index] = hitId;
    }

    internal void ClearChainLimits()
    {
        ChainId = -1;
        noChainIds = null;
    }
    // Helpers share their root's player slot but are independent collision targets.
    private HashSet<int>? contactedCharacters, pendingCharacters;
    private int pendingTargetContacts;
    // The original trigger reads the length of the collision list. Membership
    // remains unique for hit eligibility, but it is not the scripting counter.
    internal int CommittedTargetContacts { get; private set; }
    internal int AffectTeam = 1;
    internal int? TeamSide;

    internal bool Affects(int source, int target) => AffectTeam == 0 || ((TeamSide ?? source) != target) == (AffectTeam > 0);

    internal void BufferTarget(FighterStateMachine target)
    {
        TargetSlot = target.PlayerNumber;
        (pendingCharacters ??= new()).Add(target.ScriptId);
        pendingTargetContacts++;
    }

    // The priority check can still see a connecting counter later in this collision pass.
    internal void CommitTargets()
    {
        if (pendingCharacters is null || pendingCharacters.Count == 0) return;
        (contactedCharacters ??= new()).UnionWith(pendingCharacters);
        pendingCharacters.Clear();
        CommittedTargetContacts += pendingTargetContacts;
        pendingTargetContacts = 0;
    }

    internal bool HasTarget(int characterId) => contactedCharacters?.Contains(characterId) == true;
    internal bool SingleHit;

    internal HitDefinition Copy()
    {
        var copy = (HitDefinition)MemberwiseClone();
        if (noChainIds is not null) copy.noChainIds = (int[])noChainIds.Clone();
        if (contactedCharacters is not null) copy.contactedCharacters = new(contactedCharacters);
        if (pendingCharacters is not null) copy.pendingCharacters = new(pendingCharacters);
        return copy;
    }
}

public sealed partial class FighterStateProgram
{
    // Keep expression evaluation in the order emitted by CharCompiler.hitDefSub,
    // regardless of the order of lines in the CNS file.
    private static string[] HitDefParameters =>
    [
        "attr", "guardflag", "hitflag", "ground.type", "air.type", "animtype", "air.animtype", "fall.animtype", "affectteam", "teamside", "getpower", "damage", "givepower", "numhits",
        "hitsound", "hitsound.channel", "guardsound", "guardsound.channel",
        "priority", "p1sprpriority", "sprpriority", "p2sprpriority", "forcestand", "forcecrouch", "forcenofall", "fall.xvelocity", "fall.yvelocity", "fall.zvelocity",
        "fall.recover", "fall.recovertime", "sparkno", "sparkangle", "guard.sparkno", "guard.sparkangle", "sparkxy", "p1facing", "p1getp2facing", "p2facing",
        "p1stateno", "p2stateno", "p2getp1state", "air.hittime", "fall", "air.fall", "air.cornerpush.veloff", "ground.hittime", "guard.hittime",
        "guard.dist", "guard.dist.width", "guard.dist.height", "guard.dist.depth", "pausetime", "guard.pausetime",
        "air.velocity", "airguard.velocity", "ground.slidetime", "guard.slidetime", "guard.ctrltime", "airguard.ctrltime",
        "ground.velocity", "guard.velocity", "ground.cornerpush.veloff", "guard.cornerpush.veloff", "airguard.cornerpush.veloff",
        "down.velocity", "down.cornerpush.veloff", "down.hittime", "down.bounce",
        "xaccel", "yaccel", "zaccel", .. PaletteSubParameters, "score", "redlife", "down.recover", "down.recovertime", "missonoverride", "id", "chainid", "nochainid",
        "fall.damage", "kill", "guard.kill", "fall.kill", "keepstate", "hitonce", "air.juggle", "mindist", "maxdist", "snap", "p2clsncheck", "p2clsnrequire",
        "envshake.time", "envshake.ampl", "envshake.freq", "envshake.phase", "envshake.mul", "envshake.dir",
        "envshake.diradd", "envshake.decay", "fall.envshake.time", "fall.envshake.ampl", "fall.envshake.freq",
        "fall.envshake.phase", "fall.envshake.mul", "fall.envshake.dir", "dizzypoints", "guardpoints", "attack.depth", "sparkscale", "guard.sparkscale", "unhittabletime",
        "stand.friction", "crouch.friction", "ignorereversaldef"
    ];

    private static string[] ReversalDefParameters =>
        [.. HitDefParameters, "reversal.attr", "reversal.guardflag", "reversal.guardflag.not"];

    private static HitFlags ReadHitFlags(string text)
    {
        HitFlags flags = 0;
        foreach (char item in text.ToLowerInvariant())
            flags |= item switch
            {
                'h' => HitFlags.High, 'l' => HitFlags.Low, 'm' => HitFlags.High | HitFlags.Low,
                'a' => HitFlags.Air, 'f' => HitFlags.Falling, 'd' => HitFlags.Down, 'p' => HitFlags.Projectile,
                '-' => HitFlags.Minus, '+' => HitFlags.Plus, _ => 0
            };
        return flags;
    }

    internal int DefaultSpark { get; private init; } = 2;
    internal int DefaultGuardSpark { get; private init; } = 40;
}
