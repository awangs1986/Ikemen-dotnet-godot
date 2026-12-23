// Ikemen GO v1.0.0 compiler.go hitdefvar, bytecode.go OC_ex3_hitdefvar_*
// and char.go HitDef.reset. See ../THIRD-PARTY-NOTICES.txt.
using System;

namespace Ikemen.Core.States;

internal sealed partial class CnsExpressionCompiler
{
    private Operand ReadHitDefinitionVariable()
    {
        if (!Take("(")) throw Error("Expected HitDefVar opening parenthesis");
        string field = Identifier();
        if (!Take(")")) throw Error("Expected HitDefVar closing parenthesis");
        if (field is "hitflag" or "guardflag")
        {
            bool negate = Take("!=");
            if (!negate && !Take("=")) throw Error($"Expected HitDefVar {field} comparison");
            var mask = (HitFlags)ReadHitFlagMask("HitDefVar");
            bool guard = field == "guardflag";
            return Runtime(f =>
            {
                var flags = guard
                    ? f.ActiveHit?.GuardFlags ?? (HitFlags)0
                    : f.ActiveHit?.HitFlags ?? FighterStateProgram.DefaultHitFlags;
                // eqne negates the overlap result, unlike ProjVar's complemented mask.
                return CnsValue.Bool(((flags & mask) != 0) != negate);
            });
        }

        // Read during controller execution, including partially written HitDefs.
        // An idle fighter has the reset values, not a finalized attacking HitDef.
        // Never materialize an active attack or allocate a dummy hit per query.
        Operand Integer(Func<HitDefinition, int> read, int reset = 0) =>
            Runtime(f => new(f.ActiveHit is { } h ? read(h) : reset));
        Operand Scaled(Func<FighterStateMachine, float> read) =>
            Contextual(c => CnsValue.Float(read(c.Subject) * c.LocalScaleRatio));
        static HitGuardDistance Distance(FighterStateMachine f) => f.ActiveHit?.GuardDistance ?? f.GuardDistance;

        return field switch
        {
            "id" => Integer(h => h.HitId),
            "hitdamage" => Integer(h => h.Damage),
            "guarddamage" => Integer(h => h.GuardDamage),
            "p1stateno" => Integer(h => h.AttackerState, -1),
            "p2stateno" => Integer(h => h.DefenderState, -1),
            "priority" => Integer(h => h.Priority, 4),
            "pausetime" => Integer(h => h.AttackerPause),
            "shaketime" => Integer(h => h.DefenderShake),
            "guard.pausetime" => Integer(h => h.GuardAttackerPause, int.MinValue),
            "guard.shaketime" => Integer(h => h.GuardDefenderShake, int.MinValue),
            "hitsound.group" => Integer(h => h.Sound.Group, -1),
            "hitsound.number" => Integer(h => h.Sound.Number),
            "guardsound.group" => Integer(h => h.GuardSound.Group, -1),
            "guardsound.number" => Integer(h => h.GuardSound.Number),
            "sparkno" => Runtime(f => new(f.HitSparkNumber)),
            "guard.sparkno" => Runtime(f => new(f.GuardSparkNumber)),
            "sparkx" => Scaled(f => f.ActiveHit?.SparkOffset.X ?? 0),
            "sparky" => Scaled(f => f.ActiveHit?.SparkOffset.Y ?? 0),
            "guard.dist.width.front" => Scaled(f => Distance(f).Front.X),
            "guard.dist.width.back" => Scaled(f => Distance(f).Back.X),
            "guard.dist.height.top" => Scaled(f => Distance(f).Front.Y),
            "guard.dist.height.bottom" => Scaled(f => Distance(f).Back.Y),
            "guard.dist.depth.top" => Scaled(f => Distance(f).Front.Z),
            "guard.dist.depth.bottom" => Scaled(f => Distance(f).Back.Z),
            "xaccel" => Scaled(f => f.ActiveHit?.Acceleration.X ?? 0),
            "yaccel" => Scaled(f => f.ActiveHit?.Acceleration.Y ?? f.DefaultHitGravity),
            "zaccel" => Scaled(f => f.ActiveHit?.Acceleration.Z ?? 0),
            "ground.velocity.x" => Scaled(f => f.ActiveHit?.GroundVelocity.X ?? 0),
            "ground.velocity.y" => Scaled(f => f.ActiveHit?.GroundVelocity.Y ?? 0),
            "ground.velocity.z" => Scaled(f => f.ActiveHit?.GroundVelocity.Z ?? 0),
            "air.velocity.x" => Scaled(f => f.ActiveHit?.AirVelocity.X ?? 0),
            "air.velocity.y" => Scaled(f => f.ActiveHit?.AirVelocity.Y ?? 0),
            "air.velocity.z" => Scaled(f => f.ActiveHit?.AirVelocity.Z ?? 0),
            "down.velocity.x" => Scaled(f => f.ActiveHit?.DownVelocity.X ?? float.NaN),
            "down.velocity.y" => Scaled(f => f.ActiveHit?.DownVelocity.Y ?? float.NaN),
            "down.velocity.z" => Scaled(f => f.ActiveHit?.DownVelocity.Z ?? float.NaN),
            "guard.velocity.x" => Scaled(f => f.ActiveHit?.GuardVelocity.X ?? float.NaN),
            "guard.velocity.y" => Scaled(f => f.ActiveHit?.GuardVelocity.Y ?? 0),
            "guard.velocity.z" => Scaled(f => f.ActiveHit?.GuardVelocity.Z ?? float.NaN),
            "airguard.velocity.x" => Scaled(f => f.ActiveHit?.AirGuardVelocity.X ?? float.NaN),
            "airguard.velocity.y" => Scaled(f => f.ActiveHit?.AirGuardVelocity.Y ?? float.NaN),
            "airguard.velocity.z" => Scaled(f => f.ActiveHit?.AirGuardVelocity.Z ?? float.NaN),
            "ground.cornerpush.veloff" => Scaled(f => f.ActiveHit?.CornerPush.Ground ?? float.NaN),
            "air.cornerpush.veloff" => Scaled(f => f.ActiveHit?.CornerPush.Air ?? float.NaN),
            "down.cornerpush.veloff" => Scaled(f => f.ActiveHit?.CornerPush.Down ?? float.NaN),
            "guard.cornerpush.veloff" => Scaled(f => f.ActiveHit?.CornerPush.Guard ?? float.NaN),
            "airguard.cornerpush.veloff" => Scaled(f => f.ActiveHit?.CornerPush.AirGuard ?? float.NaN),
            "fall.xvelocity" => Scaled(f => f.ActiveHit?.FallVelocity.X ?? float.NaN),
            "fall.yvelocity" => Scaled(f => f.ActiveHit?.FallVelocity.Y ?? f.DefaultFallVelocityY),
            "fall.zvelocity" => Scaled(f => f.ActiveHit?.FallVelocity.Z ?? 0),
            _ => throw Error($"Invalid HitDefVar argument: {field}")
        };
    }
}
