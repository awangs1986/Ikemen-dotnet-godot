// Ikemen GO v1.0.0 char.go: Projectile.update, tradeDetection, tick and cueDraw.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Ikemen.Core.Animation;
using Ikemen.Core.States;
using Ikemen.Core.Sprites;

namespace Ikemen.Core.Combat;

internal readonly record struct ProjectileAnimation(int Number, bool FightEffects, AirAction? Action, float Scale,
    string? Library = null, string? AuthoredPrefix = null)
{
    internal string Prefix => AuthoredPrefix ?? (FightEffects ? "f" : "");
}

internal sealed class ActiveProjectile
{
    internal required long Instance { get; init; }
    internal required int OwnerSlot { get; init; }
    internal required int OwnerId { get; init; }
    internal required int Id { get; set; }
    internal required HitDefinition Hit { get; set; }
    internal required AttackMultipliers SpawnAttackScale { get; init; }
    internal required ProjectileAnimation MainAnimation { get; set; }
    internal required ProjectileAnimation HitAnimation { get; set; }
    internal required ProjectileAnimation RemovedAnimation { get; set; }
    internal required ProjectileAnimation CancelledAnimation { get; set; }
    internal required CombatVector Position { get; set; }
    private CombatVector previousPosition;
    internal required CombatVector Velocity { get; set; }
    internal required CombatVector RemoveVelocity { get; set; }
    internal required CombatVector Acceleration { get; set; }
    internal required CombatVector VelocityMultiplier { get; set; }
    internal required CombatVector Scale { get; set; }
    internal required CombatVector CollisionScale { get; set; }
    internal float CollisionAngle { get; set; }
    internal float DrawAngle { get; set; }
    internal float DrawXAngle { get; set; }
    internal float DrawYAngle { get; set; }
    internal FighterSpriteProjection Projection { get; set; }
    internal float FocalLength { get; set; }
    internal float XShear { get; set; }
    internal FighterSpriteWindow Window { get; set; }
    internal PaletteEffectRgb Shadow { get; set; }
    internal int Reflection { get; set; } = -1;
    internal required float StageScale { get; init; }
    internal required float GameScale { get; init; }
    internal required int Facing { get; set; }
    internal required int RemoveFacing { get; init; }
    internal required int Hits { get; set; }
    internal required int MissTime { get; set; }
    internal required int PriorityPoints { get; set; }
    internal required int SpritePriority { get; set; }
    internal required int Layer { get; set; }
    internal required int RemoveTime { get; set; }
    internal required int EdgeBound { get; set; }
    internal required int StageBound { get; set; }
    internal required int DepthBound { get; set; }
    internal required float TopBound { get; set; }
    internal required float BottomBound { get; set; }
    internal required bool RemoveOnHit { get; set; }
    internal required bool LegacyHitPause { get; init; }
    internal SpriteNumberRemaps? SpriteRemaps { private get; set; }
    internal bool OwnPalette { get; init; }
    internal SpritePaletteMap? PaletteAtSpawn { get; init; }
    // Captured authored values; an immutable table can be shared by snapshot copies.
    internal IReadOnlyList<float> ShaderParameters { get; set; } = Array.Empty<float>();

    internal int PauseMoveTime { private get; set; }
    internal int SuperMoveTime { private get; set; }

    private int age, miss, hitPause, priority, totalHits;
    private bool pausedByController;
    private bool contactedThisTick;
    private bool frozen, startedRemoval;
    private ProjectileAnimation current;
    private AirCursor? cursor;
    private SpriteNumber? spriteRemap;
    public ProjectileStatus Status { get; private set; }
    internal bool Finished { get; private set; }
    internal bool CanHit => !Finished && Hits > 0 && (hitPause == 0 || contactedThisTick) && miss == 0 && Hit.Attributes > 0;
    internal bool CanClash => !Finished && Hits >= 0 && Status == ProjectileStatus.Active;

    // Expose only fields already carried by the authoritative projectile. No presentation
    // samples or predicted render coordinates are used for script reads.
    internal CnsValue ReadVariable(string field, string axis, int filter, float callerScale, float callerCameraX)
    {
        return field switch
        {
            "pos" when axis == "x" => CnsValue.Float((Position.X * GameScale - callerCameraX * callerScale) / callerScale),
            "pos" => CnsValue.Float(Scaled(Component(Position))),
            "vel" => CnsValue.Float(Scaled(Component(Velocity))),
            "accel" => CnsValue.Float(Scaled(Component(Acceleration))),
            "remvelocity" => CnsValue.Float(Scaled(Component(RemoveVelocity))),
            "velmul" => CnsValue.Float(Component(VelocityMultiplier)),
            "scale" => CnsValue.Float(Component(Scale)),
            "attr" => CnsValue.Bool((Hit.Attributes & filter & HitFilterDefinition.PostureMask) != 0 &&
                (Hit.Attributes & filter & ~HitFilterDefinition.PostureMask & int.MaxValue) != 0),
            "hitflag" => CnsValue.Bool(((int)Hit.HitFlags & filter) != 0),
            "teamside" => new(Hit.TeamSide ?? 0),
            "guardflag" => CnsValue.Bool(((int)Hit.GuardFlags & filter) != 0),
            // Cue switches to the hit/cancel/remove sprite animation without changing the configured projanim.
            "anim" => new(MainAnimation.Number),
            "angle" => CnsValue.Float(axis switch { "x" => DrawXAngle, "y" => DrawYAngle, _ => DrawAngle }),
            "shadow" => new(axis switch { "r" => Shadow.Red, "g" => Shadow.Green, _ => Shadow.Blue }),
            "animelem" => cursor is { } animation ? new(animation.State.ElementIndex + 1) : new(double.NaN),
            "facing" => CnsValue.Float(Facing),
            "highbound" => new((int)Scaled(BottomBound)),
            "lowbound" => new((int)Scaled(TopBound)),
            "pausemovetime" => new(PauseMoveTime),
            "projcancelanim" => new(CancelledAnimation.Number),
            "projedgebound" => new((int)Scaled(EdgeBound)),
            "projhitanim" => new(HitAnimation.Number),
            "projhits" => new(Hits),
            "projhitsmax" => new(totalHits),
            "projpriority" => new(priority),
            "projid" => new(Id),
            "projlayerno" => new(Layer),
            "projmisstime" => new(miss),
            "projremanim" => new(RemovedAnimation.Number),
            "projremove" => CnsValue.Bool(RemoveOnHit),
            "projremovetime" => new(RemoveTime),
            "projsprpriority" => new(SpritePriority),
            "projstagebound" => new((int)Scaled(StageBound)),
            "xshear" => CnsValue.Float(XShear),
            "supermovetime" => new(SuperMoveTime),
            "time" => new(age),
            _ => throw new ArgumentOutOfRangeException(nameof(field), field, "Uncompiled ProjVar field.")
        };

        float Scaled(float value) => value * GameScale / callerScale;
        float Component(CombatVector value) => axis switch
        {
            "x" => value.X, "y" => value.Y, "z" => value.Z,
            _ => throw new ArgumentOutOfRangeException(nameof(axis), axis, "Uncompiled ProjVar axis.")
        };
    }

    internal ActiveProjectile Copy(Func<SpriteNumberRemaps?, SpriteNumberRemaps?> copySpriteRemaps)
    {
        var copy = (ActiveProjectile)MemberwiseClone();
        copy.cursor = cursor?.Copy();
        copy.Hit = Hit.Copy();
        copy.SpriteRemaps = copySpriteRemaps(SpriteRemaps);
        return copy;
    }

    internal void SetPriority(int value) => priority = PriorityPoints = value;

    internal void Initialize()
    {
        priority = PriorityPoints;
        totalHits = Hits;
        SetAnimation(MainAnimation);
        AlignMovement();
        previousPosition = Position;
    }

    internal void ReplaceMainAnimation(ProjectileAnimation next)
    {
        if (MainAnimation.Number == next.Number && MainAnimation.Prefix == next.Prefix) return;
        MainAnimation = next;
        SpriteRemaps = null;
        SetAnimation(next);
    }

    // Missing terminal animations leave the current cursor in place. Report
    // the transition once to the live owner; never retain a roster in a shot.
    internal string? Move(float viewLeft, float viewRight, float stageLeft, float stageRight,
        float stageTop, float stageBottom, MatchPause pause, bool completesTick)
    {
        string? warning = null;
        if (completesTick) SamplePause(pause);
        if (pausedByController)
        {
            previousPosition = Position;
            return warning;
        }
        if (hitPause == 0)
        {
            if (Status == ProjectileStatus.Active && (
                RemoveTime == 0 || RemoveTime < -1 && (cursor is null || cursor.State.LoopEnd) ||
                Position.X < viewLeft / GameScale - EdgeBound || Position.X > viewRight / GameScale + EdgeBound ||
                Velocity.X * Facing < 0 && Position.X < stageLeft / GameScale - StageBound ||
                Velocity.X * Facing > 0 && Position.X > stageRight / GameScale + StageBound ||
                Velocity.Y > 0 && Position.Y > BottomBound || Velocity.Y < 0 && Position.Y < TopBound ||
                Position.Z < stageTop / GameScale - DepthBound ||
                Position.Z > stageBottom / GameScale + DepthBound))
                Status = ProjectileStatus.Removed;

            if (Status != ProjectileStatus.Active)
            {
                if (!startedRemoval)
                {
                    var replacement = Status switch
                    {
                        ProjectileStatus.Hit => HitAnimation,
                        ProjectileStatus.Cancelled => CancelledAnimation,
                        _ => RemovedAnimation
                    };
                    if (replacement.Number != current.Number || replacement.Prefix != current.Prefix)
                    {
                        if (replacement.Number == -1 || replacement.Action is not null)
                        {
                            SpriteRemaps = null;
                            SetAnimation(replacement);
                        }
                        else if (replacement.Number >= 0)
                        {
                            warning = FormattableString.Invariant(
                                $"projectile with ID {Id} called invalid action {replacement.Prefix.ToUpperInvariant()}{replacement.Number}");
                        }
                    }
                    Velocity = RemoveVelocity with { X = RemoveVelocity.X * RemoveFacing * Facing };
                    Acceleration = default;
                    VelocityMultiplier = new(1, 1, 1);
                    startedRemoval = true;
                }
                if (cursor is null || current.Action?.TotalTime <= 0 || cursor.State.AnimTime == 0)
                {
                    Finished = true;
                    return warning;
                }
            }
        }
        if (hitPause > 0 || frozen)
        {
            previousPosition = Position;
            return warning;
        }
        Position = new(Position.X + Velocity.X * Facing, Position.Y + Velocity.Y, Position.Z + Velocity.Z);
        if (completesTick)
        {
            previousPosition = Position;
            AdvanceVelocity();
        }
        return warning;
    }

    internal void CompleteMovement(MatchPause pause)
    {
        SamplePause(pause);
        previousPosition = Position;
        if (!pausedByController && hitPause == 0 && !frozen) AdvanceVelocity();
    }

    private void SamplePause(MatchPause pause)
    {
        int allowance = pause.Super.IsActive ? SuperMoveTime : PauseMoveTime;
        pausedByController = pause.IsActive && (allowance == 0 || allowance < -1);
    }

    private void AdvanceVelocity()
    {
        Velocity = new((Velocity.X + Acceleration.X) * VelocityMultiplier.X,
            (Velocity.Y + Acceleration.Y) * VelocityMultiplier.Y, (Velocity.Z + Acceleration.Z) * VelocityMultiplier.Z);
        if (current.Number != -1) AlignMovement();
    }

    internal void Contact(bool guarded)
    {
        // Contact can still reach other fighters this tick. The last result determines hit pause.
        contactedThisTick = true;
        hitPause = Math.Max(0, (guarded ? Hit.GuardAttackerPause : Hit.AttackerPause) - (LegacyHitPause ? 1 : 0));
    }

    internal void Clash(ActiveProjectile other)
    {
        if (PriorityPoints > other.PriorityPoints) PriorityPoints--;
        else Hits--;
        if (Hits <= 0) Cancel();
        else hitPause = Math.Max(0, Hit.AttackerPause);
    }

    internal void Cancel()
    {
        Status = ProjectileStatus.Cancelled;
        hitPause = 0;
    }

    internal void AddDebugBoxes(List<DebugCollisionBox> boxes)
    {
        if (Finished || cursor?.Presented.Element is not { } drawn) return;
        var transform = new CombatBoxTransform(Position.X * GameScale, Position.Y * GameScale,
            CollisionScale.X * GameScale, CollisionScale.Y * GameScale, Facing) { AngleDegrees = CollisionAngle };
        foreach (var box in drawn.AttackBoxes) boxes.Add(new(DebugCollisionKind.Hit, box, transform));
        foreach (var box in drawn.HurtBoxes) boxes.Add(new(DebugCollisionKind.Partial, box, transform));
    }

    internal CollisionBoxSample Boxes(bool attack)
    {
        var element = cursor?.State.Element;
        var boxes = attack ? element?.AttackBoxes : element?.HurtBoxes;
        var transform = new CombatBoxTransform(Position.X * GameScale, Position.Y * GameScale,
            CollisionScale.X * GameScale, CollisionScale.Y * GameScale, Facing) { AngleDegrees = CollisionAngle };
        return new(boxes ?? [], transform);
    }

    internal bool WithinGuardDistance(float worldX, float worldY, float worldZ)
    {
        float dx = (worldX / GameScale - Position.X) * Facing;
        float dy = worldY / GameScale - Position.Y;
        float dz = worldZ / GameScale - Position.Z;
        var (front, back) = (Hit.GuardDistance.Front, Hit.GuardDistance.Back);
        return !Finished && Hits > 0 && Hit.Attributes > 0 && dx < front.X && dx > -back.X &&
            (dy == 0 || dy > -front.Y && dy < back.Y) &&
            (dz == 0 || dz > -front.Z && dz < back.Z);
    }

    internal ProjectileFrame FinishTick()
    {
        if (contactedThisTick)
        {
            contactedThisTick = false;
            miss = Math.Max(0, MissTime);
            if (Hits >= 0)
            {
                Hits--;
                if (Hits <= 0 && RemoveOnHit) Status = ProjectileStatus.Hit;
            }
            Hit.AirJuggleCost = 0;
        }
        if (!pausedByController) StepActiveTick();
        return SampleDrawFrame();
    }

    internal ProjectileFrame SampleDrawFrame(float interpolation = 1)
    {
        var position = interpolation == 1 ? Position : new CombatVector(
            Position.X - (Position.X - previousPosition.X) * (1 - interpolation),
            Position.Y - (Position.Y - previousPosition.Y) * (1 - interpolation),
            Position.Z - (Position.Z - previousPosition.Z) * (1 - interpolation));
        int color = (Shadow.Red << 16) | ((Shadow.Green & 255) << 8) | (Shadow.Blue & 255);
        var presented = cursor?.Presented;
        if (presented is { } sample && spriteRemap is { } replacement)
            presented = sample with { SpriteRemap = replacement };
        return new(Instance, OwnerSlot, Id, Status, age, Hits, current.Number, current.FightEffects,
            presented, position, Velocity, Facing,
            new(Scale.X * current.Scale, Scale.Y * current.Scale, 1), StageScale, Layer, SpritePriority)
        {
            EffectLibrary = current.Library,
            Angle = DrawAngle, XAngle = DrawXAngle, YAngle = DrawYAngle,
            Projection = Projection, FocalLength = FocalLength, XShear = XShear, Window = Window,
            ShadowColor = color, Reflects = Reflection > 0 || Reflection < 0 && color != 0,
        };
    }

    private void StepActiveTick()
    {
        if (hitPause == 0)
        {
            age++;
            if (PauseMoveTime > 0) PauseMoveTime--;
            if (SuperMoveTime > 0) SuperMoveTime--;
            if (RemoveTime > 0) RemoveTime--;
            if (miss > 0) miss--;
            frozen = false;
        }
        else
        {
            hitPause--;
            frozen = true;
        }
        if (hitPause == 0 && cursor is { } animation)
        {
            var previous = animation.Presented;
            animation.Advance();
            var next = animation.Presented;
            if (SpriteRemaps is not null && (next.ElementIndex != previous.ElementIndex ||
                next.ElementTime == 0 && next.Time != previous.Time || next.Time < previous.Time))
                spriteRemap = SpriteNumberRemaps.Apply(SpriteRemaps, next)?.SpriteRemap;
        }
    }

    private void SetAnimation(ProjectileAnimation animation)
    {
        current = animation;
        cursor = animation.Action?.CreateCursor();
        if (SpriteRemaps is not null) cursor?.SetElement(1, 0);
        spriteRemap = SpriteNumberRemaps.Apply(SpriteRemaps, cursor?.Presented)?.SpriteRemap;
    }

    private void AlignMovement()
    {
        if (Velocity.X >= 0) return;
        Velocity = Velocity with { X = -Velocity.X };
        Acceleration = Acceleration with { X = -Acceleration.X };
        Facing *= -1;
    }
}
