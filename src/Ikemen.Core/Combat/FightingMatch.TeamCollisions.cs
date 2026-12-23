// Ikemen GO v1.0.0 char.go CharList.collisionDetection, pushDetection and hitDetectionPlayer.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private List<Actor> collisionActors = new();
    private List<Actor> collisionOrder = new();

    private void PrepareCollisionOrderAndResolvePush()
    {
        collisionActors.Clear();
        if (helpers.Count == 0) collisionActors.AddRange(rootRunOrder);
        else
        {
            foreach (var actor in characterRunOrder)
                if (actor.State.TeamSide != 0 && !actor.State.DestroyRequested) collisionActors.Add(actor);
        }
        // actionPrepare already chose the default PlayerPush from the round state.
        // A controller may override it. Always run the push and rebind loops, including
        // neutral actors, before sorting the smaller hit list if needed.
        var participants = characterRunOrder.Count == collisionActors.Count ? collisionActors : characterRunOrder;
        SortCollisionOrder(participants);
        ObservePhase(CombatPhase.PrePush);
        ResolvePush(participants);
        if (participants != collisionActors) SortCollisionOrder(collisionActors);
    }

    private void SortCollisionOrder(List<Actor> participants)
    {
        collisionOrder.Clear();
        collisionOrder.AddRange(participants);
        collisionOrder.Sort(static (left, right) =>
        {
            int rank = (right.State.ActiveHit?.DetectionRank ?? 0).CompareTo(left.State.ActiveHit?.DetectionRank ?? 0);
            return rank != 0 ? rank : left.State.ScriptId.CompareTo(right.State.ScriptId);
        });
    }

    private void ResolvePush(List<Actor> participants)
    {
        // The action list may still contain helpers removed during FinishHelperActions.
        static bool Live(Actor actor) => !actor.ExecutionDisabled && !actor.State.DestroyRequested;
        foreach (var getter in collisionOrder)
        {
            if (!Live(getter)) continue;
            foreach (var actor in participants)
                if (actor != getter && Live(actor)) getter.PushAgainst(actor);
        }
        foreach (var getter in participants)
        {
            if (!Live(getter)) continue;
            foreach (var actor in participants)
                if (actor != getter && Live(actor)) getter.RebindAfterPush(actor);
        }
    }

    private void ResolveCharacterHits(Action? observeHitCheck)
    {
        foreach (var actor in collisionActors)
        {
            actor.TransformBoxes(recordHitCheck: true);
            actor.State.InGuardDistance = false;
        }
        observeHitCheck?.Invoke();
        if (RoundState <= 0) return;

        HashSet<int>? contenders = null;
        var events = new List<HitContact>();
        foreach (var target in collisionOrder)
        {
            if (target.ExecutionDisabled || target.State.Standby) continue;
            foreach (var attacker in collisionActors)
            {
                if (attacker == target || attacker.ExecutionDisabled || attacker.State.Standby) continue;
                int attackingSide = attacker.State.TeamSide;
                int targetSide = target.State.TeamSide;
                // A move in its startup still uses its default guard distance before it creates a HitDef.
                bool affectsTarget = attacker.State.ActiveHit?.Affects(attackingSide, targetSide) ?? attackingSide != targetSide;
                if (!affectsTarget) continue;
                if (attacker.WithinGuardDistance(target)) target.State.InGuardDistance = true;
                if (attacker.State.IsHelper && (attacker.State.MoveType != 'I' || attacker.State.ActiveHit?.IsReversal == true))
                    attacker.State.InheritJuggleBudget(target.State);
                // A one-hit definition is spent immediately, before the next defender is visited.
                if (attacker.State.HitDefinitionConsumed) continue;
                if (attacker.FindReversal(target) is { } counter)
                {
                    if (attacker.Reverse(target, counter) is { } reversal) events.Add(reversal);
                    continue;
                }
                // A geometrically eligible reversal suppresses the incoming strike, even if HitOverride rejects it later.
                if (!attacker.CanAttemptStrike(target) || target.FindReversal(attacker) is not null ||
                    target.FindStrike(attacker) is not null && !attacker.WinsTrade(target, ref contenders) ||
                    attacker.FindStrikeGeometry(target) is not { } boxes) continue;
                if (attacker.Strike(target, boxes) is { } contact) events.Add(contact);
            }
        }
        if (events.Count != 0) contacts = events.AsReadOnly();
    }
}
