// Ikemen GO v1.0.0 compiler_functions.go hitDefSub and bytecode.go hitDef.runSub.
using System;
using System.Collections.Generic;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;

namespace Ikemen.Core.States;

public sealed partial class FighterStateProgram
{
    private HitDefinitionScript CompileHitDefinition(Section section, int number, string kind, bool zss)
    {
        var fields = new List<Action<FighterStateMachine, HitDefinition>>();
        StateCompileException Invalid(IniValue field, string reason) =>
            new(new(field.Source, field.Line, number, kind, field.Key, field.Text, reason));

        void Literal<T>(string key, Func<string, T> parse, Action<HitDefinition, T> assign)
        {
            if (section.Get(key) is not { } field) return;
            try
            {
                T value = parse(field.Text);
                fields.Add((_, hit) => assign(hit, value));
            }
            catch (FormatException err) { throw Invalid(field, err.Message); }
        }

        CnsExpression[] Parse(IniValue field, string text, int maximum)
        {
            try
            {
                var expressions = NewExpressionCompiler(text, section.Locals).CompileArguments();
                if (expressions.Length == 0 || expressions.Length > maximum)
                    throw new FormatException($"Expected one to {maximum} arguments.");
                return expressions;
            }
            catch (FormatException err) { throw Invalid(field, err.Message); }
        }

        void Numbers(string key, params Action<HitDefinition, CnsValue>[] assign)
        {
            if (section.Get(key) is not { } field) return;
            var args = Parse(field, field.Text, assign.Length);
            for (int i = 0; i < args.Length; i++)
            {
                var expression = args[i];
                var write = assign[i];
                fields.Add((caller, hit) => write(hit, expression(caller)));
            }
        }

        static int Amount(CnsValue v) => Math.Max(int.MinValue + 1, v.Integer);
        static CombatVector Axis(CombatVector v, int axis, float value) => axis switch
        {
            0 => v with { X = value }, 1 => v with { Y = value }, _ => v with { Z = value }
        };
        void Vector(string key, Func<HitDefinition, CombatVector> get, Action<HitDefinition, CombatVector> set)
        {
            Numbers(key, (h,v) => set(h, get(h) with { X = v.Single }),
                (h,v) => set(h, get(h) with { Y = v.Single }), (h,v) => set(h, get(h) with { Z = v.Single }));
        }

        void GuardRange(string key, int axis)
        {
            if (section.Get(key) is not { } field) return;
            // hitDefSub uses VT_Int: typedExp truncates constants, but runSub reads dynamic operands as floats.
            (CnsExpression First, CnsExpression? Second) args;
            try { args = NewExpressionCompiler(field.Text, section.Locals).CompilePair(integerConstants: true); }
            catch (FormatException err) { throw Invalid(field, err.Message); }
            fields.Add((c, h) =>
            {
                float front = args.First(c).Single, back = args.Second?.Invoke(c).Single ?? 0;
                var range = h.GuardDistance;
                if (front >= 0) range = range with { Front = Axis(range.Front, axis, front) };
                if (back >= 0) range = range with { Back = Axis(range.Back, axis, back) };
                h.GuardDistance = range;
            });
        }

        void Resource(string key, bool sound, Func<HitDefinition, HitResource> get, Action<HitDefinition, HitResource> set)
        {
            if (section.Get(key) is not { } field) return;
            string text = field.Text;
            string library = ReadFightEffectPrefix(ref text, "f", section.Locals);
            if (!sound && library is not ("f" or "s") && GetFightEffectPack(library)?.Visuals is null)
                throw Invalid(field, $"FightFX pack '{library}' has no animations for {key}.");
            var args = Parse(field, text, sound ? 2 : 1);
            fields.Add((c,h) =>
            {
                set(h, get(h) with { Library = library, Group = args[0](c).Integer });
                if (args.Length == 2) set(h, get(h) with { Number = args[1](c).Integer });
            });
        }
        void Shake(string prefix, bool fall)
        {
            EnvironmentShakeSettings Get(HitDefinition h) => fall ? h.FallShake : h.ContactShake;
            void Set(HitDefinition h, EnvironmentShakeSettings value)
            {
                if (fall) h.FallShake = value;
                else h.ContactShake = value;
            }
            Numbers(prefix + "time", (h,v) => Set(h, Get(h) with { Time = v.Integer }));
            Numbers(prefix + "ampl", (h,v) => Set(h, Get(h) with { Amplitude = v.Integer }));
            Numbers(prefix + "freq", (h,v) => Set(h, Get(h) with { Frequency = Math.Max(0, v.Single) }));
            Numbers(prefix + "phase", (h,v) => Set(h, Get(h) with { Phase = v.Single }));
            Numbers(prefix + "mul", (h,v) => Set(h, Get(h) with { Multiplier = v.Single }));
            Numbers(prefix + "dir", (h,v) => Set(h, Get(h) with { Direction = v.Single }));
            if (fall) return;
            Numbers(prefix + "diradd", (h,v) => Set(h, Get(h) with { DirectionStep = v.Single }));
            Numbers(prefix + "decay", (h,v) => Set(h, Get(h) with { Decay = v.Single }));
        }

        int Reaction(string text, string initials, string[] words)
        {
            text = text.Trim().ToLowerInvariant();
            int value = text.Length == 0 ? -1 : initials.IndexOf(text[0]);
            if (value >= 0 && (!zss || Array.IndexOf(words, text) >= 0)) return value;
            throw new FormatException($"Unknown reaction '{text}'.");
        }
        GroundHitType HitType(string s) => (GroundHitType)Reaction(s, "nhlt", ["none", "high", "low", "trip"]);
        int AnimType(string s) => Reaction(s, "lmhbud", ["light", "medium", "hard", "heavy", "back", "up", "diagup"]);
        CollisionBoxKind Box(string s) => CollisionBoxGroups.Parse(s) ?? throw new FormatException($"Invalid collision box '{s}'.");

        if (kind is "reversaldef" or "modifyreversaldef")
        {
            if (kind == "reversaldef" && section.Get("reversal.attr") is null)
                throw Invalid(section.Get("type")!, "Missing reversal.attr in ReversalDef.");
            Literal("reversal.attr", s => HitFilterDefinition.ReadAttributes(s, lastPostureOnly: kind == "modifyreversaldef"),
                (h,v) => h.Reversal = h.Reversal with { Attributes = v });
            Literal("reversal.guardflag", ReadHitFlags, (h,v) => h.Reversal = h.Reversal with { Guard = v });
            Literal("reversal.guardflag.not", ReadHitFlags, (h,v) => h.Reversal = h.Reversal with { ExcludedGuard = v });
        }
        Literal("attr", s => HitFilterDefinition.ReadAttributes(s, lastPostureOnly: true), (h,v) => h.Attributes = v);
        Literal("guardflag", ReadHitFlags, (h,v) => h.GuardFlags = v);
        Literal("hitflag", ReadHitFlags, (h,v) => h.HitFlags = v);
        Literal("ground.type", HitType, (h,v) => h.GroundType = v);
        Literal("air.type", HitType, (h,v) => h.AirType = v);
        Literal("animtype", AnimType, (h,v) => h.AnimationType = v);
        Literal("air.animtype", AnimType, (h,v) => h.AirAnimationType = v);
        Literal("fall.animtype", AnimType, (h,v) => h.FallAnimationType = v);
        Literal("affectteam", s => s.ToLowerInvariant() switch
        {
            ['e', ..] => 1, ['b', ..] => 0, ['f', ..] => -1, _ => throw new FormatException("Expected E, B or F.")
        }, (h,v) => h.AffectTeam = v);
        if (section.Get("teamside") is { } teamSide)
        {
            var side = Parse(teamSide, teamSide.Text, 1)[0];
            fields.Add((caller, hit) =>
            {
                int value = side(caller).Integer;
                if (value is >= 0 and <= 2) hit.TeamSide = value;
                else caller.Warn($"invalid HitDef teamside: {value}");
            });
        }

        Numbers("id", (h,v) => h.HitId = Math.Max(0, v.Integer));
        Numbers("chainid", (h,v) => h.ChainId = v.Integer);
        if (section.Get("nochainid") is { } noChainIds)
        {
            var entries = Parse(noChainIds, noChainIds.Text, HitDefinition.MaxChainExclusions);
            fields.Add((caller, hit) =>
            {
                for (int i = 0; i < entries.Length; i++) hit.SetNoChainId(i, entries[i](caller).Integer);
            });
        }
        Numbers("kill", (h,v) => h.Kill = v.Boolean);
        Numbers("guard.kill", (h,v) => h.GuardKill = v.Boolean);
        Numbers("fall.kill", (h,v) => h.FallKill = v.Boolean);
        Numbers("keepstate", (h,v) => h.KeepState = v.Boolean);
        Numbers("hitonce", (h,v) => h.SingleHit = v.Boolean);
        Numbers("air.juggle", (h,v) => h.AirJuggleCost = v.Integer);
        Numbers("getpower", (h,v) => h.PowerEarned = Amount(v), (h,v) => h.GuardPowerEarned = Amount(v));
        Numbers("damage", (h,v) => h.Damage = v.Integer, (h,v) => h.GuardDamage = v.Integer);
        Numbers("givepower", (h,v) => h.PowerGiven = Amount(v), (h,v) => h.GuardPowerGiven = Amount(v));
        Numbers("numhits", (h,v) => h.NumHits = v.Integer);
        Resource("hitsound", true, h => h.Sound, (h,v) => h.Sound = v);
        Numbers("hitsound.channel", (h,v) => h.SoundChannel = v.Integer);
        Resource("guardsound", true, h => h.GuardSound, (h,v) => h.GuardSound = v);
        Numbers("guardsound.channel", (h,v) => h.GuardSoundChannel = v.Integer);
        if (section.Get("priority") is { } priority)
        {
            try
            {
                var (expression, trade) = NewExpressionCompiler(priority.Text, section.Locals).CompileHitPriority();
                fields.Add((c,h) => { h.Priority = expression(c).Integer; h.Trade = trade; });
            }
            catch (FormatException err) { throw Invalid(priority, err.Message); }
        }
        Numbers("p1stateno", (h,v) => h.AttackerState = v.Integer);
        Numbers("p2stateno", (h,v) => { h.DefenderState = v.Integer; h.DefenderUsesAttackerState = true; });
        Numbers("p2getp1state", (h,v) => h.DefenderUsesAttackerState = v.Boolean);
        Numbers("missonoverride", (h,v) => h.MissOnOverride = v.Boolean);
        Numbers(section.Get("p1sprpriority") is null ? "sprpriority" : "p1sprpriority", (h,v) => h.AttackerSpritePriority = v.Integer);
        Numbers("p2sprpriority", (h,v) => h.DefenderSpritePriority = v.Integer);
        Numbers("forcestand", (h,v) => h.ForceStand = v.Boolean);
        Numbers("forcecrouch", (h,v) => h.ForceCrouch = v.Boolean);
        Numbers("forcenofall", (h,v) => h.ForceNoFall = v.Boolean);
        Numbers("fall.damage", (h,v) => h.FallDamage = v.Integer);
        Numbers("fall.xvelocity", (h,v) => h.FallVelocity = h.FallVelocity with { X = v.Single });
        Numbers("fall.yvelocity", (h,v) => h.FallVelocity = h.FallVelocity with { Y = v.Single });
        Numbers("fall.zvelocity", (h,v) => h.FallVelocity = h.FallVelocity with { Z = v.Single });
        Numbers("fall.recover", (h,v) => h.FallRecover = v.Boolean);
        Numbers("fall.recovertime", (h,v) => h.FallRecoveryTime = v.Integer);
        Resource("sparkno", false, h => h.Spark, (h,v) => h.Spark = v);
        Numbers("sparkangle", (h,v) => h.SparkAngle = v.Single);
        Resource("guard.sparkno", false, h => h.GuardSpark, (h,v) => h.GuardSpark = v);
        Numbers("guard.sparkangle", (h,v) => h.GuardSparkAngle = v.Single);
        Numbers("sparkxy", (h,v) => h.SparkOffset = h.SparkOffset with { X = v.Single },
            (h,v) => h.SparkOffset = h.SparkOffset with { Y = v.Single });
        Numbers("down.hittime", (h,v) => h.DownHitTime = v.Integer);
        Numbers("p1facing", (h,v) => h.AttackerFacing = v.Integer);
        Numbers("p1getp2facing", (h,v) => h.AttackerGetDefenderFacing = v.Integer);
        Vector("mindist", h => h.Bounds.Minimum, (h,v) => h.DistanceBounds = h.Bounds with { Minimum = v });
        Vector("maxdist", h => h.Bounds.Maximum, (h,v) => h.DistanceBounds = h.Bounds with { Maximum = v });
        Numbers("snap", (h,v) => { h.DistanceBounds ??= h.Bounds; h.SnapOffset = h.SnapOffset with { X = v.Single }; },
            (h,v) => h.SnapOffset = h.SnapOffset with { Y = v.Single }, (h,v) => h.SnapOffset = h.SnapOffset with { Z = v.Single },
            (h,v) => h.DistanceBounds = h.Bounds with { BindTime = v.Integer });
        Numbers("p2facing", (h,v) => h.DefenderFacing = v.Integer);
        Numbers("air.hittime", (h,v) => h.AirHitTime = v.Integer);
        Numbers("fall", (h,v) => h.GroundFall = v.Boolean);
        Numbers("air.fall", (h,v) => h.AirFall = v.Boolean);
        Numbers("air.cornerpush.veloff", (h,v) => h.CornerPush = h.CornerPush with { Air = v.Single });
        Numbers("down.bounce", (h,v) => h.DownBounce = v.Boolean);
        Vector("down.velocity", h => h.DownVelocity, (h,v) => h.DownVelocity = v);
        Numbers("down.cornerpush.veloff", (h,v) => h.CornerPush = h.CornerPush with { Down = v.Single });
        Numbers("ground.hittime", (h,v) => h.GroundHitTime = v.Integer);
        Numbers("guard.hittime", (h,v) => h.GuardHitTime = v.Integer);
        GuardRange("guard.dist", 0);
        GuardRange("guard.dist.width", 0);
        GuardRange("guard.dist.height", 1);
        GuardRange("guard.dist.depth", 2);
        Numbers("pausetime", (h,v) => h.AttackerPause = v.Integer, (h,v) => h.DefenderShake = v.Integer);
        Numbers("guard.pausetime", (h,v) => h.GuardAttackerPause = v.Integer, (h,v) => h.GuardDefenderShake = v.Integer);
        Vector("air.velocity", h => h.AirVelocity, (h,v) => h.AirVelocity = v);
        Vector("airguard.velocity", h => h.AirGuardVelocity, (h,v) => h.AirGuardVelocity = v);
        Numbers("ground.slidetime", (h,v) => h.GroundSlideTime = v.Integer);
        Numbers("guard.slidetime", (h,v) => h.GuardSlideTime = v.Integer);
        Numbers("guard.ctrltime", (h,v) => h.GuardControlTime = v.Integer);
        Numbers("airguard.ctrltime", (h,v) => h.AirGuardControlTime = v.Integer);
        if (section.Get("ground.velocity") is { } velocity)
        {
            try
            {
                var axes = NewExpressionCompiler(velocity.Text, section.Locals).CompileGroundVelocity();
                for (int i = 0; i < axes.Length; i++)
                {
                    int axis = i;
                    if (axes[i] is { } expression)
                        fields.Add((c,h) => h.GroundVelocity = Axis(h.GroundVelocity, axis, expression(c).Single));
                }
            }
            catch (FormatException err) { throw Invalid(velocity, err.Message); }
        }
        Vector("guard.velocity", h => h.GuardVelocity, (h,v) => h.GuardVelocity = v);
        Numbers("ground.cornerpush.veloff", (h,v) => h.CornerPush = h.CornerPush with { Ground = v.Single });
        Numbers("guard.cornerpush.veloff", (h,v) => h.CornerPush = h.CornerPush with { Guard = v.Single });
        Numbers("airguard.cornerpush.veloff", (h,v) => h.CornerPush = h.CornerPush with { AirGuard = v.Single });
        Numbers("xaccel", (h,v) => h.Acceleration = h.Acceleration with { X = v.Single });
        Numbers("yaccel", (h,v) => h.Acceleration = h.Acceleration with { Y = v.Single });
        Numbers("zaccel", (h,v) => h.Acceleration = h.Acceleration with { Z = v.Single });
        if (CompilePaletteEdit(section, number, kind) is { } palette)
            fields.Add((caller, hit) => hit.ContactPalette = palette(caller)(hit.ContactPalette));
        Shake("envshake.", false);
        Shake("fall.envshake.", true);
        Numbers("dizzypoints", (h,v) => h.DizzyDamage = Amount(v));
        Numbers("guardpoints", (h,v) => h.GuardPointsDamage = Amount(v));
        Numbers("redlife", (h,v) => h.HitRedLifeDamage = Amount(v), (h,v) => h.GuardRedLifeDamage = v.Integer);
        Numbers("score", (h,v) => h.AttackerScore = v.Single, (h,v) => h.DefenderScore = v.Single);
        Literal("p2clsncheck", Box, (h,v) => h.TargetBox = v);
        Literal("p2clsnrequire", Box, (h,v) => h.RequiredBox = v);
        Numbers("down.recover", (h,v) => h.DownRecover = v.Boolean);
        Numbers("down.recovertime", (h,v) => h.DownRecoveryTime = v.Integer);
        Numbers("attack.depth", (h,v) => h.AttackDepth = new(v.Single, v.Single), (h,v) => h.AttackDepth = h.AttackDepth with { Bottom = v.Single });
        Numbers("sparkscale", (h,v) => h.SparkScale = h.SparkScale with { X = v.Single },
            (h,v) => h.SparkScale = h.SparkScale with { Y = v.Single });
        Numbers("guard.sparkscale", (h,v) => h.GuardSparkScale = h.GuardSparkScale with { X = v.Single },
            (h,v) => h.GuardSparkScale = h.GuardSparkScale with { Y = v.Single });
        Numbers("unhittabletime", (h,v) => h.AttackerUnhittableTime = v.Integer, (h,v) => h.DefenderUnhittableTime = v.Integer);
        Numbers("stand.friction", (h,v) => h.StandFriction = v.Single);
        Numbers("crouch.friction", (h,v) => h.CrouchFriction = v.Single);
        Numbers("ignorereversaldef", (h,v) => h.IgnoreReversal = v.Boolean);
        return new(fields.ToArray(), section.Get("hitonce") is not null, section.Get("forcestand") is not null, section.Get("air.fall") is not null);
    }
}
