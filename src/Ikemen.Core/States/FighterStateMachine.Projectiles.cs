// Ikemen GO v1.0.0 char.go: spawnProjectile, helperPos and commitProjectile.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.States;

internal enum ProjectileContactKind { Hit, Guarded, Cancelled }

public sealed partial class FighterStateMachine
{
    private readonly record struct ProjectileContact(int Id, ProjectileContactKind Kind, int Time);
    private ProjectileContact? latestProjectileContact;
    internal List<ActiveProjectile> Projectiles { get; private set; } = new();
    private int projectileLimit = 256;
    private long nextProjectile;
    internal void ConfigureProjectiles(int limit) => projectileLimit = limit;

    private bool CanOwnProjectiles => !IsHelper || ownsProjectile;

    // The slot stores all projectiles, but script queries see only the caller's active instances.
    private IEnumerable<ActiveProjectile> ActiveProjectiles(int id) => !CanOwnProjectiles ? [] :
        RootCharacter.Projectiles.Where(projectile => projectile.OwnerId == ScriptId &&
            projectile.Status == ProjectileStatus.Active && (id < 0 || projectile.Id == id));

    internal void RecordProjectileContact(int id, ProjectileContactKind kind) =>
        latestProjectileContact = new(id, kind, 0);

    // Char.actionRun advances the owner timer before projectile collision records a new contact.
    internal void AdvanceProjectileContactTime()
    {
        if (latestProjectileContact is { Time: >= 0 } contact)
            latestProjectileContact = contact with { Time = unchecked(contact.Time + 1) };
    }

    internal int ReadProjectileContactTime(int id, ProjectileContactKind? kind)
    {
        if (!CanOwnProjectiles || latestProjectileContact is not { } contact ||
            id > 0 && contact.Id != id) return -1;

        // ProjContactTime reports hits and guards. Cancellation has its own trigger.
        bool matches = kind is { } requested ? contact.Kind == requested : contact.Kind != ProjectileContactKind.Cancelled;
        return matches ? contact.Time : -1;
    }

    internal int CountProjectiles() => ActiveProjectiles(-1).Count();

    internal int CountProjectiles(int id) => ActiveProjectiles(ValidateProjectileId(id)).Count();

    // Only launch and NumProjID clamp a negative value. A negative selector in
    // ModifyProjectile is a wildcard; a negative replacement ID retires the shot.
    private int ValidateProjectileId(int id)
    {
        if (id >= 0) return id;
        AppendScriptWarning(FormattableString.Invariant($"negative projID {id} clamped to 0"));
        return 0;
    }

    internal ActiveProjectile? FindProjectile(int id, int index) => ActiveProjectiles(id).ElementAtOrDefault(index);

    private ActiveProjectile? FindScriptProjectile(int id, int index)
    {
        if (index < 0)
        {
            Warn("projectile index cannot be negative");
            return null;
        }
        if (!CanOwnProjectiles) return null;
        var projectile = FindProjectile(id, index);
        if (projectile is null) Warn($"found no projectile with ID {id} and index {index}");
        return projectile;
    }

    internal CnsValue ReadProjectileVariable(int id, int index, string field, string axis, int filter,
        FighterStateMachine origin)
    {
        if (FindScriptProjectile(id, index) is not { } projectile) return new(double.NaN);
        if (field is "drawpal.group" or "drawpal.index")
            return ReadEffectDrawPalette(field, projectile.OwnPalette ? projectile.PaletteAtSpawn : PaletteRemap);
        return projectile.ReadVariable(field, axis, filter, origin.LocalScale, origin.CameraCenterX);
    }

    internal bool ReadProjectileOverlap(int index, int targetId, CollisionBoxKind group, FighterStateMachine origin)
    {
        if (FindScriptProjectile(-1, index) is not { } projectile) return false;
        if (PlayerById(targetId) is not { } target) return false;
        if (ScriptCamera?.DepthEnabled == true && !projectile.Hit.AttackDepth.Touch(projectile.Position.Z, projectile.GameScale,
            target.CollisionDepth(group), target.MatchPosition.Z, target.LocalScale)) return false;
        return target.FindProjectileContact(projectile, group, attack: true, origin) is not null ||
            target.FindProjectileContact(projectile, group, attack: false, origin) is not null;
    }

    private void ModifyProjectile(Dictionary<string, CnsExpression> parameters,
        IReadOnlyDictionary<string, ProjectileActionScript> actions, (int Index, CnsExpression Value)[] shaderParameters,
        bool hasIgnoredPalette)
    {
        int shaderCount = shaderParameters.Length;
        int shaderWidth = 1 + 2 * shaderCount;
        bool redirected = parameters.ContainsKey("redirectid");
        // With no redirect, stock scans the shader packet before any target lookup.
        if (shaderCount > 0) VisitScriptArgumentGroup(redirected ? 1 : shaderWidth);
        if (ResolveControllerTarget(parameters) is not { } target || shaderCount == 0 && target.IsHelper) return;
        int id = parameters.TryGetValue("id", out var requested) ? requested(this).Integer : -1;
        int index = parameters.TryGetValue("index", out var selected) ? selected(this).Integer : -1;
        bool hasEarlierPayload = hasIgnoredPalette || actions.Count > 0 || parameters.Keys.Any(key => key is not ("redirectid" or "id" or "index"));
        if (shaderCount == 0 && !hasEarlierPayload) return;

        // The native callback performs selection only after decoding the first
        // non-selector packet. A shader-only miss visits it but does not evaluate it.
        if (shaderCount > 0 && redirected && !hasEarlierPayload) VisitScriptArgumentGroup(shaderWidth);
        if (target.IsHelper) return;
        var active = target.ActiveProjectiles(id);
        if (index >= 0) active = active.Skip(index).Take(1);
        var matches = active.ToArray();
        if (matches.Length == 0)
        {
            target.Warn($"found no projectile with ID {id} and index {index}");
            return;
        }

        float ratio = LocalScale / target.LocalScale;
        // Upstream compiles these fields in this order, not INI order. Each expression
        // is evaluated once in the caller before its result is applied to all selected objects.
        Apply("projid", static (p, x) => p.Id = x.Integer);
        Apply("projremove", static (p, x) => p.RemoveOnHit = x.Boolean);
        Apply("projremovetime", static (p, x) => p.RemoveTime = x.Integer);
        Apply("projshadow.r", static (p, x) => p.Shadow = p.Shadow with { Red = x.Integer });
        Apply("projshadow.g", static (p, x) => p.Shadow = p.Shadow with { Green = x.Integer });
        Apply("projshadow.b", static (p, x) => p.Shadow = p.Shadow with { Blue = x.Integer });
        Apply("projreflection", static (p, x) => p.Reflection = x.Integer);
        Apply("projmisstime", static (p, x) => p.MissTime = x.Integer);
        Apply("projhits", static (p, x) => p.Hits = x.Integer);
        Apply("projpriority", static (p, x) => p.SetPriority(x.Integer));
        ApplyAnimation("projhitanim", int.MinValue, false, static (p, a) => p.HitAnimation = a);
        ApplyAnimation("projremanim", -2, false, static (p, a) => p.RemovedAnimation = a);
        ApplyAnimation("projcancelanim", -1, false, static (p, a) => p.CancelledAnimation = a);
        ApplyVector("velocity", ratio, static (p, x) => p.Velocity = x);
        ApplyVector("velmul", 1, static (p, x) => p.VelocityMultiplier = x);
        ApplyVector("remvelocity", ratio, static (p, x) => p.RemoveVelocity = x);
        ApplyVector("accel", ratio, static (p, x) => p.Acceleration = x);
        ApplyVector("projscale", 1, static (p, x) => p.Scale = x with { Z = 1 });
        Apply("projangle", static (p, x) => p.DrawAngle = x.Single);
        Apply("projyangle", static (p, x) => p.DrawYAngle = x.Single);
        Apply("projxangle", static (p, x) => p.DrawXAngle = x.Single);
        ApplyVector("projclsnscale", 1, static (p, x) => p.CollisionScale = x with { Z = 1 });
        Apply("projclsnangle", static (p, x) => p.CollisionAngle = x.Single);
        if (parameters.TryGetValue("projwindow.l", out var left))
        {
            var window = new FighterSpriteWindow(left(this).Single * ratio,
                parameters["projwindow.t"](this).Single * ratio, parameters["projwindow.r"](this).Single * ratio,
                parameters["projwindow.b"](this).Single * ratio);
            foreach (var projectile in matches) projectile.Window = window;
        }
        Apply("projxshear", static (p, x) => p.XShear = x.Single);
        Apply("projsprpriority", static (p, x) => p.SpritePriority = x.Integer);
        Apply("projlayerno", static (p, x) => p.Layer = Math.Clamp(x.Integer, -1, 1));
        Apply("projstagebound", (p, x) => p.StageBound = (int)(x.Integer * ratio));
        Apply("projedgebound", (p, x) => p.EdgeBound = (int)(x.Integer * ratio));
        ApplyVector("projheightbound", ratio, static (p, x) =>
        {
            p.TopBound = (int)x.X;
            p.BottomBound = (int)x.Y;
        });
        Apply("projdepthbound", (p, x) => p.DepthBound = (int)(x.Integer * ratio));
        ApplyAnimation("projanim", int.MinValue, true, static (p, a) => p.ReplaceMainAnimation(a));
        Apply("supermovetime", static (p, x) => p.SuperMoveTime = EffectiveProjectileAllowance(x.Integer));
        Apply("pausemovetime", static (p, x) => p.PauseMoveTime = EffectiveProjectileAllowance(x.Integer));
        Apply("projprojection", static (p, x) => p.Projection = (FighterSpriteProjection)x.Integer);
        Apply("projfocallength", static (p, x) => p.FocalLength = x.Single);
        Apply("attr", static (p, x) => p.Hit.Attributes = x.Integer);
        Apply("guardflag", static (p, x) => p.Hit.GuardFlags = (HitFlags)x.Integer);
        Apply("hitflag", static (p, x) => p.Hit.HitFlags = (HitFlags)x.Integer);
        Apply("ground.type", static (p, x) => p.Hit.GroundType = (GroundHitType)x.Integer);
        Apply("air.type", static (p, x) => p.Hit.AirType = (GroundHitType)x.Integer);
        Apply("animtype", static (p, x) => p.Hit.AnimationType = x.Integer);
        Apply("air.animtype", static (p, x) => p.Hit.AirAnimationType = x.Integer);
        Apply("fall.animtype", static (p, x) => p.Hit.FallAnimationType = x.Integer);
        Apply("affectteam", static (p, x) => p.Hit.AffectTeam = x.Integer);
        if (parameters.TryGetValue("teamside", out var requestedSide))
        {
            int side = requestedSide(this).Integer;
            if (side is >= 0 and <= 2)
                foreach (var projectile in matches) projectile.Hit.TeamSide = side;
            else target.Warn($"invalid teamside: {side}");
        }
        Apply("chainid", static (p, x) => p.Hit.ChainId = x.Integer);
        for (int i = 0; i < HitDefinition.MaxChainExclusions; i++)
        {
            if (!parameters.TryGetValue($"nochainid.{i}", out var expression)) break;
            int value = expression(this).Integer;
            foreach (var projectile in matches) projectile.Hit.SetNoChainId(i, value);
        }
        Apply("kill", static (p, x) => p.Hit.Kill = x.Boolean);
        Apply("guard.kill", static (p, x) => p.Hit.GuardKill = x.Boolean);
        Apply("fall.kill", static (p, x) => p.Hit.FallKill = x.Boolean);
        Apply("hitonce", static (p, x) => p.Hit.SingleHit = x.Boolean);
        Apply("air.juggle", static (p, x) => p.Hit.AirJuggleCost = x.Integer);
        ApplyAmounts("getpower", clampSentinel: true, static (p, hit, guard) => (p.Hit.PowerEarned, p.Hit.GuardPowerEarned) = (hit, guard));
        ApplyAmounts("damage", clampSentinel: false, static (p, hit, guard) => (p.Hit.Damage, p.Hit.GuardDamage) = (hit, guard));
        ApplyAmounts("givepower", clampSentinel: true, static (p, hit, guard) => (p.Hit.PowerGiven, p.Hit.GuardPowerGiven) = (hit, guard));
        Apply("numhits", static (p, x) => p.Hit.NumHits = x.Integer);
        ApplyHitResource("hitsound", static (h, r) => h.Sound = r);
        Apply("hitsound.channel", static (p, x) => p.Hit.SoundChannel = x.Integer);
        ApplyHitResource("guardsound", static (h, r) => h.GuardSound = r);
        Apply("guardsound.channel", static (p, x) => p.Hit.GuardSoundChannel = x.Integer);
        if (parameters.TryGetValue("priority", out var priority))
        {
            int value = priority(this).Integer;
            var trade = (TradeType)parameters["priority.trade"](this).Integer;
            foreach (var projectile in matches) (projectile.Hit.Priority, projectile.Hit.Trade) = (value, trade);
        }
        Apply("p1stateno", static (p, x) => p.Hit.AttackerState = x.Integer);
        Apply("p2stateno", static (p, x) => (p.Hit.DefenderState, p.Hit.DefenderUsesAttackerState) = (x.Integer, true));
        Apply("p2getp1state", static (p, x) => p.Hit.DefenderUsesAttackerState = x.Boolean);
        Apply("p2sprpriority", static (p, x) => p.Hit.DefenderSpritePriority = x.Integer);
        Apply("forcestand", static (p, x) => p.Hit.ForceStand = x.Boolean);
        Apply("forcenofall", static (p, x) => p.Hit.ForceNoFall = x.Boolean);
        Apply("fall.damage", static (p, x) => p.Hit.FallDamage = x.Integer);
        Apply("fall.xvelocity", static (p, x) => p.Hit.FallVelocity = p.Hit.FallVelocity with { X = x.Single });
        Apply("fall.yvelocity", static (p, x) => p.Hit.FallVelocity = p.Hit.FallVelocity with { Y = x.Single });
        Apply("fall.zvelocity", static (p, x) => p.Hit.FallVelocity = p.Hit.FallVelocity with { Z = x.Single });
        Apply("fall.recover", static (p, x) => p.Hit.FallRecover = x.Boolean);
        Apply("fall.recovertime", static (p, x) => p.Hit.FallRecoveryTime = x.Integer);
        ApplyHitResource("sparkno", static (h, r) => h.Spark = r);
        Apply("sparkangle", static (p, x) => p.Hit.SparkAngle = x.Single);
        ApplyHitResource("guard.sparkno", static (h, r) => h.GuardSpark = r);
        Apply("guard.sparkangle", static (p, x) => p.Hit.GuardSparkAngle = x.Single);
        ApplyVector("sparkxy", 1, static (p, x) => p.Hit.SparkOffset = x);
        Apply("down.hittime", static (p, x) => p.Hit.DownHitTime = x.Integer);
        Apply("p2facing", static (p, x) => p.Hit.DefenderFacing = x.Integer);
        Apply("air.hittime", static (p, x) => p.Hit.AirHitTime = x.Integer);
        Apply("fall", static (p, x) => p.Hit.GroundFall = x.Boolean);
        Apply("air.fall", static (p, x) => p.Hit.AirFall = x.Boolean);
        Apply("down.bounce", static (p, x) => p.Hit.DownBounce = x.Boolean);
        ApplyVector("down.velocity", 1, static (p, x) => p.Hit.DownVelocity = x);
        Apply("ground.hittime", static (p, x) => p.Hit.GroundHitTime = x.Integer);
        Apply("guard.hittime", static (p, x) => p.Hit.GuardHitTime = x.Integer);
        GuardDistance("guard.dist", 0);
        GuardDistance("guard.dist.width", 0);
        GuardDistance("guard.dist.height", 1);
        GuardDistance("guard.dist.depth", 2);
        ApplyAmounts("pausetime", false, static (p, hit, shake) => (p.Hit.AttackerPause, p.Hit.DefenderShake) = (hit, shake));
        ApplyAmounts("guard.pausetime", false, static (p, hit, shake) => (p.Hit.GuardAttackerPause, p.Hit.GuardDefenderShake) = (hit, shake));
        ApplyVector("air.velocity", 1, static (p, x) => p.Hit.AirVelocity = x);
        ApplyVector("airguard.velocity", 1, static (p, x) => p.Hit.AirGuardVelocity = x);
        Apply("ground.slidetime", static (p, x) => p.Hit.GroundSlideTime = x.Integer);
        Apply("guard.slidetime", static (p, x) => p.Hit.GuardSlideTime = x.Integer);
        Apply("guard.ctrltime", static (p, x) => p.Hit.GuardControlTime = x.Integer);
        Apply("airguard.ctrltime", static (p, x) => p.Hit.AirGuardControlTime = x.Integer);
        Apply("ground.velocity.x", static (p, x) => p.Hit.GroundVelocity = p.Hit.GroundVelocity with { X = x.Single });
        Apply("ground.velocity.y", static (p, x) => p.Hit.GroundVelocity = p.Hit.GroundVelocity with { Y = x.Single });
        Apply("ground.velocity.z", static (p, x) => p.Hit.GroundVelocity = p.Hit.GroundVelocity with { Z = x.Single });
        ApplyVector("guard.velocity", 1, static (p, x) => p.Hit.GuardVelocity = x);
        Apply("xaccel", static (p, x) => p.Hit.Acceleration = p.Hit.Acceleration with { X = x.Single });
        Apply("yaccel", static (p, x) => p.Hit.Acceleration = p.Hit.Acceleration with { Y = x.Single });
        Apply("zaccel", static (p, x) => p.Hit.Acceleration = p.Hit.Acceleration with { Z = x.Single });
        ApplyShake("envshake.", false);
        ApplyShake("fall.envshake.", true);
        Apply("dizzypoints", static (p, x) => p.Hit.DizzyDamage = Math.Max(int.MinValue + 1, x.Integer));
        Apply("guardpoints", static (p, x) => p.Hit.GuardPointsDamage = Math.Max(int.MinValue + 1, x.Integer));
        ApplyAmounts("redlife", false, static (p, hit, guard) =>
            (p.Hit.HitRedLifeDamage, p.Hit.GuardRedLifeDamage) = (Math.Max(int.MinValue + 1, hit), guard));
        ApplyVector("score", 1, static (p, x) => (p.Hit.AttackerScore, p.Hit.DefenderScore) = (x.X, x.Y));
        Apply("p2clsncheck", static (p, x) => p.Hit.TargetBox = (CollisionBoxKind)x.Integer);
        Apply("p2clsnrequire", static (p, x) => p.Hit.RequiredBox = (CollisionBoxKind)x.Integer);
        Apply("down.recover", static (p, x) => p.Hit.DownRecover = x.Boolean);
        Apply("down.recovertime", static (p, x) => p.Hit.DownRecoveryTime = x.Integer);
        ApplyVector("attack.depth", 1, static (p, x) => p.Hit.AttackDepth = new(x.X, x.Y));

        if (shaderCount > 0)
        {
            if (redirected && hasEarlierPayload) VisitScriptArgumentGroup(shaderWidth);
            // Evaluate once in the caller before applying the packet to every selected projectile.
            var authored = new (int Index, float Value)[shaderParameters.Length];
            for (int i = 0; i < authored.Length; i++)
                authored[i] = (shaderParameters[i].Index, shaderParameters[i].Value(this).Single);
            foreach (var projectile in matches)
            {
                var values = new float[16];
                for (int i = 0; i < projectile.ShaderParameters.Count; i++)
                    values[i] = projectile.ShaderParameters[i];
                foreach (var (shaderIndex, value) in authored) values[shaderIndex] = value;
                projectile.ShaderParameters = Array.AsReadOnly(values);
            }
        }

        void ApplyHitResource(string key, Action<HitDefinition, HitResource> write)
        {
            if (!actions.TryGetValue(key, out var resource)) return;
            var value = new HitResource(resource.Prefix, resource.Action(this).Integer,
                resource.SoundNumber is { } number ? number(this).Integer : 0);
            foreach (var projectile in matches) write(projectile.Hit, value);
        }

        void ApplyShake(string prefix, bool fall)
        {
            void Field(string name, Func<EnvironmentShakeSettings, CnsValue, EnvironmentShakeSettings> write) =>
                Apply(prefix + name, (p, x) =>
                {
                    if (fall) p.Hit.FallShake = write(p.Hit.FallShake, x);
                    else p.Hit.ContactShake = write(p.Hit.ContactShake, x);
                });
            Field("time", static (s, x) => s with { Time = x.Integer });
            Field("ampl", static (s, x) => s with { Amplitude = x.Integer });
            Field("freq", static (s, x) => s with { Frequency = Math.Max(0, x.Single) });
            Field("phase", static (s, x) => s with { Phase = x.Single });
            Field("mul", static (s, x) => s with { Multiplier = x.Single });
            Field("dir", static (s, x) => s with { Direction = x.Single });
            if (fall) return;
            Field("diradd", static (s, x) => s with { DirectionStep = x.Single });
            Field("decay", static (s, x) => s with { Decay = x.Single });
        }

        void GuardDistance(string key, int axis) => ApplyVector(key, 1, (p, x) =>
        {
            var range = p.Hit.GuardDistance;
            p.Hit.GuardDistance = range with
            {
                Front = x.X >= 0 ? SetAxis(range.Front, axis, x.X) : range.Front,
                Back = x.Y >= 0 ? SetAxis(range.Back, axis, x.Y) : range.Back,
            };
        });

        static CombatVector SetAxis(CombatVector previous, int axis, float value) => axis switch
        {
            0 => previous with { X = value }, 1 => previous with { Y = value }, _ => previous with { Z = value },
        };

        void ApplyAnimation(string key, int minimum, bool main, Action<ActiveProjectile, ProjectileAnimation> apply)
        {
            if (!actions.TryGetValue(key, out var script)) return;
            int number = Math.Max(minimum, script.Action(this).Integer);
            string library = target.AnimationLibrary(script.Prefix);
            var visuals = target.ExplodVisuals(library);
            var action = target.ResolveExplodAction(number, library, visuals);
            // Main replacement uses Go getAnim, which does not apply FightFX's per-package scale.
            float factor = main ? 1 : target.ExplodAnimationScale(visuals);
            var animation = new ProjectileAnimation(number, library.Length != 0, action, factor,
                NamedExplodLibrary(library), script.Prefix);
            foreach (var projectile in matches) apply(projectile, animation);
        }

        void ApplyAmounts(string key, bool clampSentinel, Action<ActiveProjectile, int, int> apply)
        {
            if (!parameters.TryGetValue(key, out var first)) return;
            int hit = first(this).Integer;
            int guard = parameters.TryGetValue(key + ".y", out var second) ? second(this).Integer : 0;
            if (clampSentinel)
            {
                hit = Math.Max(int.MinValue + 1, hit);
                guard = Math.Max(int.MinValue + 1, guard);
            }
            foreach (var projectile in matches) apply(projectile, hit, guard);
        }

        void Apply(string key, Action<ActiveProjectile, CnsValue> apply)
        {
            if (!parameters.TryGetValue(key, out var expression)) return;
            var value = expression(this);
            foreach (var projectile in matches) apply(projectile, value);
        }

        void ApplyVector(string key, float scale, Action<ActiveProjectile, CombatVector> apply)
        {
            if (!parameters.TryGetValue(key, out var first)) return;
            float x = first(this).Single;
            float y = parameters.TryGetValue(key + ".y", out var second) ? second(this).Single : 0;
            float z = parameters.TryGetValue(key + ".z", out var third) ? third(this).Single : 0;
            var value = new CombatVector(x * scale, y * scale, z * scale);
            foreach (var projectile in matches) apply(projectile, value);
        }
    }

    private static int EffectiveProjectileAllowance(int authored) =>
        authored >= 0 && authored < int.MaxValue ? authored + 1 : authored;

    private void SpawnProjectile(StateController controller)
    {
        var definition = controller.Projectile!;
        int shaderCount = definition.ShaderParameters.Length;
        int shaderWidth = 1 + 2 * shaderCount;
        bool redirected = controller.Parameters.ContainsKey("redirectid");
        // The final supported shader packet is reached by the initial scan only
        // without redirectid. Capacity denial happens after that scan, before evaluation.
        if (shaderCount > 0) VisitScriptArgumentGroup(redirected ? 1 : shaderWidth);
        if (ResolveControllerTarget(controller.Parameters) is not { } runner) return;
        var slot = runner.RootCharacter;
        if (slot.Projectiles.Count >= slot.projectileLimit)
        {
            slot.AppendScriptWarning(FormattableString.Invariant(
                $"Reached limit of {slot.projectileLimit} projectiles. New projectile creation skipped"));
            return;
        }
        if (shaderCount > 0 && redirected) VisitScriptArgumentGroup(shaderWidth);
        SpawnProjectile(definition, runner, slot);
    }

    private void SpawnProjectile(ProjectileDefinition definition, FighterStateMachine runner, FighterStateMachine slot)
    {
        // Storage and the instance counter belong to the player slot even if a Helper owns the projectile.
        var owner = runner.ownsProjectile ? runner : slot;

        // Expressions run in the original caller. The projectile and its assets belong to the receiving slot.
        float redirectScale = LocalScale / runner.LocalScale;
        var offset = ScaleAxes(Vector("offset", default), includeDepth: true);
        int facing = runner.Facing;
        var position = definition.Anchor switch
        {
            ExplodAnchor.Player => new(runner.MatchPosition.X + offset.X * facing,
                runner.MatchPosition.Y + offset.Y, runner.MatchPosition.Z + offset.Z),
            ExplodAnchor.Opponent => OpponentPosition(),
            ExplodAnchor.Front => Edge(Facing > 0, offset.X * Facing),
            ExplodAnchor.Back => Edge(Facing < 0, offset.X * Facing),
            ExplodAnchor.Left => Edge(false, offset.X),
            ExplodAnchor.Right => Edge(true, offset.X),
            _ => offset
        };

        var action = AnimationFor("projanim", new(0, false, runner.program.Actions.Find(0), 1));
        var hitAction = AnimationFor("projhitanim", new(-1, false, null, 1));
        if (hitAction.Number == -1) hitAction = action with { Number = -1, Action = null };
        var removeAction = AnimationFor("projremanim", hitAction);
        var cancelAction = AnimationFor("projcancelanim", removeAction);
        var scale = Vector("projscale", new(1, 1, 1));
        var size = runner.AuthoredSize;
        if (size.ProjectileScaleFlag != 0) scale = new(scale.X * size.ScaleX, scale.Y * size.ScaleY, 1);
        var collisionScale = Vector("projclsnscale", definition.Arguments.ContainsKey("projclsnscale")
            ? new(1, 1, 1) : new(size.ScaleX, size.ScaleY, 1));
        float collisionAngle = Value("projclsnangle", new(0)).Single;
        float originalScale = 320 / runner.effectScreenWidth;
        var bounds = HeightBounds();
        var hit = runner.program.NewHit(runner, projectile: true);
        definition.Hit.Apply(this, hit);
        runner.program.FinishHit(runner, hit, definition.Hit);
        // Char.projectile keeps the chain rules only for Ikemen-authored states.
        if (!runner.UsesIkemenStateRules) hit.ClearChainLimits();
        var window = definition.Arguments.TryGetValue("projwindow", out var boundsExpressions)
            ? new FighterSpriteWindow(boundsExpressions[0](this).Single * redirectScale, boundsExpressions[1](this).Single * redirectScale,
                boundsExpressions[2](this).Single * redirectScale, boundsExpressions[3](this).Single * redirectScale)
            : default;
        var shadow = definition.Arguments.TryGetValue("projshadow", out var shadowArgs)
            ? new PaletteEffectRgb(shadowArgs[0](this).Integer,
                shadowArgs.Length > 1 ? shadowArgs[1](this).Integer : 0,
                shadowArgs.Length > 2 ? shadowArgs[2](this).Integer : 0)
            : default;
        bool ownPalette = Value("ownpal", new(0)).Boolean;
        // Evaluate remappal even when ownpal is false; Go ignores the result in that case.
        int group = -1, number = 0;
        if (definition.Arguments.TryGetValue("remappal", out var remap))
        {
            group = remap[0](this).Integer;
            if (remap.Length > 1) number = remap[1](this).Integer;
        }
        var paletteAtSpawn = runner.PaletteRemap ?? SpritePaletteMap.Native;
        if (ownPalette && group >= 0 && number >= 0 && runner.program.PaletteArchive is { } archive)
            paletteAtSpawn = archive.Value.RemapPalette(paletteAtSpawn, (-1, 0), (group, number)) ?? paletteAtSpawn;
        var projectile = new ActiveProjectile
        {
            Instance = slot.nextProjectile++, OwnerSlot = slot.playerSlot, OwnerId = owner.ScriptId,
            Id = Int("projid", 0),
            Hit = hit, SpawnAttackScale = runner.AttackScale, MainAnimation = action, HitAnimation = hitAction,
            RemovedAnimation = removeAction, CancelledAnimation = cancelAction,
            Position = position, Facing = facing, RemoveFacing = runner.Facing,
            Velocity = ScaleAxes(Vector("velocity", default), includeDepth: true),
            RemoveVelocity = ScaleAxes(Vector("remvelocity", default), includeDepth: true),
            // The original scales Z for velocity and removal velocity, but not for initial acceleration.
            Acceleration = ScaleAxes(Vector("accel", default)), VelocityMultiplier = Vector("velmul", new(1, 1, 1)),
            Scale = scale, CollisionScale = collisionScale, CollisionAngle = collisionAngle,
            DrawAngle = Value("projangle", new(0)).Single, DrawYAngle = Value("projyangle", new(0)).Single,
            DrawXAngle = Value("projxangle", new(0)).Single, XShear = Value("projxshear", new(0)).Single, Window = window, Shadow = shadow,
            Reflection = Int("projreflection", -1),
            Projection = (FighterSpriteProjection)Int("projprojection", (int)(runner.UsesMugen11StateRules
                ? FighterSpriteProjection.Perspective : FighterSpriteProjection.Orthographic)),
            FocalLength = Value("projfocallength", new(0)).Single,
            StageScale = runner.effectStageScale, GameScale = runner.gameLocalScale,
            Hits = Int("projhits", 1), MissTime = Int("projmisstime", 0), PriorityPoints = Int("projpriority", 1),
            SpritePriority = Int("projsprpriority", 3),
            Layer = definition.Arguments.ContainsKey("projlayerno") ? Math.Clamp(Int("projlayerno", 0), -1, 1) : runner.SpriteLayer,
            RemoveTime = Int("projremovetime", -1), RemoveOnHit = Value("projremove", new(1)).Boolean,
            EdgeBound = Distance("projedgebound", (int)(40 / originalScale)),
            StageBound = Distance("projstagebound", (int)(40 / originalScale)),
            DepthBound = Distance("projdepthbound", int.MaxValue), TopBound = bounds.Top, BottomBound = bounds.Bottom,
            PauseMoveTime = Allowance("pausemovetime"), SuperMoveTime = Allowance("supermovetime"),
            LegacyHitPause = runner.program.LegacyProjectilePause,
            OwnPalette = ownPalette, PaletteAtSpawn = paletteAtSpawn
        };
        bool visibleDuringArguments = definition.ShaderParameters.Length != 0;
        if (visibleDuringArguments)
        {
            // Stock spawnProjectile already owns a live slot when shader arguments run.
            // In particular, a caller-side NumProjID can see the just-assigned ID.
            slot.Projectiles.Add(projectile);
            var values = new float[16];
            foreach (var (index, expression) in definition.ShaderParameters) values[index] = expression(this).Single;
            projectile.ShaderParameters = Array.AsReadOnly(values);
        }

        // As in projectile.Run, the HitDef keeps the authored ID. commitProjectile
        // validates the live object only after argument evaluation and inheritance.
        hit.SourceProjectileId = projectile.Id;
        projectile.Id = runner.ValidateProjectileId(projectile.Id);
        projectile.MainAnimation = ValidateAnimation("projanim", action);
        projectile.HitAnimation = ValidateAnimation("projhitanim", hitAction);
        projectile.RemovedAnimation = ValidateAnimation("projremanim", removeAction);
        projectile.CancelledAnimation = ValidateAnimation("projcancelanim", cancelAction);
        if (projectile.MainAnimation.Action is null && runner.Animation is not null)
        {
            var missing = projectile.MainAnimation;
            owner.AppendScriptWarning(FormattableString.Invariant(
                $"projectile with ID {projectile.Id} called invalid action {missing.Prefix.ToUpperInvariant()}{missing.Number}"));
            projectile.MainAnimation = new(runner.ActionNumber, false,
                runner.animationOwner.program.Actions.Find(runner.ActionNumber), 1);
            // The fallback copies the current animation and shares its remap table.
            projectile.SpriteRemaps = runner.spriteRemaps ??= new();
        }
        projectile.Initialize();
        if (!visibleDuringArguments) slot.Projectiles.Add(projectile);

        CombatVector ScaleAxes(CombatVector value, bool includeDepth = false) =>
            new(value.X * redirectScale, value.Y * redirectScale, includeDepth ? value.Z * redirectScale : value.Z);
        int Distance(string key, int fallback) => definition.Arguments.TryGetValue(key, out var values)
            ? ScaleDistance(values[0](this).Integer) : fallback;
        int ScaleDistance(int value) => redirectScale == 1 ? value : (int)(value * redirectScale);
        (int Top, int Bottom) HeightBounds()
        {
            int top = (int)(-240 / originalScale), bottom = (int)(1 / originalScale);
            if (!definition.Arguments.TryGetValue("projheightbound", out var values)) return (top, bottom);
            // Constant bounds have already been converted to integer by the compiler.
            // Dynamic expressions retain their fractional value until after redirect scaling.
            return ((int)(values[0](this).Single * redirectScale),
                values.Length > 1 ? (int)(values[1](this).Single * redirectScale) : bottom);
        }
        CombatVector Edge(bool right, float x) =>
            new(runner.CameraLeftX + (right ? runner.effectScreenWidth : 0) + x, offset.Y, offset.Z);
        CombatVector OpponentPosition()
        {
            if (runner.Opponent is not { } target) return default;
            float ratio = target.effectStageScale / runner.effectStageScale;
            var at = target.MatchPosition;
            return new(at.X * ratio + offset.X * target.Facing, at.Y * ratio + offset.Y, at.Z * ratio + offset.Z);
        }
        int Allowance(string key)
        {
            if (!definition.Arguments.ContainsKey(key)) return 0;
            int authored = Int(key, 0);
            return authored >= 0 && authored < int.MaxValue ? authored + 1 : authored;
        }
        int Int(string key, int fallback) => Value(key, new(fallback)).Integer;
        CnsValue Value(string key, CnsValue fallback) => definition.Arguments.TryGetValue(key, out var values) ? values[0](this) : fallback;
        CombatVector Vector(string key, CombatVector fallback)
        {
            if (!definition.Arguments.TryGetValue(key, out var values)) return fallback;
            return new(values[0](this).Single, values.Length > 1 ? values[1](this).Single : fallback.Y,
                values.Length > 2 ? values[2](this).Single : fallback.Z);
        }
        ProjectileAnimation AnimationFor(string key, ProjectileAnimation fallback)
        {
            if (!definition.Arguments.TryGetValue(key, out var values)) return fallback;
            int number = values[0](this).Integer;
            number = key switch { "projremanim" => Math.Max(-2, number), "projcancelanim" => Math.Max(-1, number), _ => number };
            return ResolveAnimation(number, definition.AnimationPrefixes.GetValueOrDefault(key) ?? "");
        }
        ProjectileAnimation ValidateAnimation(string key, ProjectileAnimation animation)
        {
            if (animation.Number >= -2) return animation;
            runner.AppendScriptWarning(FormattableString.Invariant($"Illegal {key}: {animation.Number}"));
            return ResolveAnimation(0, animation.Prefix);
        }
        ProjectileAnimation ResolveAnimation(int number, string prefix)
        {
            var library = runner.AnimationLibrary(prefix);
            var visuals = runner.ExplodVisuals(library);
            var cursorAction = runner.ResolveExplodAction(number, library, visuals);
            return new(number, library.Length != 0, cursorAction, runner.ExplodAnimationScale(visuals),
                NamedExplodLibrary(library), prefix);
        }
    }
}
