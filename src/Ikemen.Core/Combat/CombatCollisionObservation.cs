using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Animation;

namespace Ikemen.Core.Combat;

public enum CombatCollisionBoundary { ActorsUpdated, BeforePush, HitCheck, ContactsResolved, FrameCaptured, ActionEnd }

public readonly record struct CombatCollisionGeometry(CombatBoxTransform Transform, int BoxCount, IReadOnlyList<AirBox> Boxes);

public readonly record struct CombatCollisionActor(int Id, int Slot, int Life, int PendingDamage, int Action,
    CombatCollisionGeometry? Attack, CombatCollisionGeometry? Hurt)
{
    public int? AnimationElement { get; init; }
    public int? AnimationElementTime { get; init; }
    public int HitPauseTime { get; init; }
}

/// <summary>A detached sample at an executed combat boundary. A null contact count precedes resolution.</summary>
public readonly record struct CombatCollisionObservation(CombatCollisionBoundary Boundary, long LogicalFrame, int EngineTick,
    int GameTime, int RoundState, int Time, int RngState, int? ContactCount, int ActorCount,
    IReadOnlyList<CombatCollisionActor> Actors);

public sealed partial class FightingMatch
{
    /// <summary>Runs the same complete combat step and samples its executed boundaries on the calling thread.</summary>
    public CombatFrame StepWithCollisionObservation(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners,
        MatchRoundClockOrder order, Action<CombatCollisionObservation> observe)
    {
        ArgumentNullException.ThrowIfNull(observe);
        if (partners is not null) ValidatePartnerInputs(partners);
        return StepCore(input, partners, order, observe);
    }

    private CombatCollisionObservation CaptureCollisionObservation(CombatCollisionBoundary boundary, long logicalFrame)
    {
        bool geometry = boundary is CombatCollisionBoundary.BeforePush or CombatCollisionBoundary.HitCheck;
        IReadOnlyList<Actor> participants = boundary != CombatCollisionBoundary.HitCheck ? characterRunOrder :
            definition.HasPartnerSlots || collisionActors.Count > roots.Length ? collisionActors : roots;
        var actors = participants.Take(8).Select(actor => actor.ObserveCollision(geometry,
            boundary == CombatCollisionBoundary.HitCheck)).ToArray();
        return new(boundary, logicalFrame, tick, gameTime, RoundState, time, random.State,
            boundary is CombatCollisionBoundary.ContactsResolved or CombatCollisionBoundary.FrameCaptured
                ? contacts.Count : null,
            participants.Count, Array.AsReadOnly(actors));
    }

    private sealed partial class Actor
    {
        // Capture the committed local boxes and their transform together. AIR lists are
        // immutable and ApplyBoxOverrides returns its own list when a controller edits one.
        internal HitCheckBoxes ReadCollisionGeometry() => new(
            ReadCollisionBoxesForTriggers(CollisionBoxKind.Attack, runningScript: false),
            ReadCollisionBoxesForTriggers(CollisionBoxKind.Hurt, runningScript: false));

        internal HitCheckBoxes? BeforePushBoxes { get; set; }

        internal CombatCollisionActor ObserveCollision(bool geometry, bool checkedGeometry)
        {
            var sample = geometry ? checkedGeometry ? CheckedBoxes : ReadCollisionGeometry() : null;
            return new(State.ScriptId, Slot, State.Life, State.PendingDamage, State.ActionNumber,
                sample is { } boxes ? Copy(boxes.Attack) : null, sample is { } other ? Copy(other.Hurt) : null)
            {
                AnimationElement = State.Animation?.State.ElementIndex,
                AnimationElementTime = State.Animation?.State.ElementTime,
                HitPauseTime = State.HitPauseTime,
            };

            static CombatCollisionGeometry Copy(CollisionBoxSample sample) =>
                new(sample.Transform, sample.Boxes.Count, Array.AsReadOnly(sample.Boxes.Take(32).ToArray()));
        }
    }
}
