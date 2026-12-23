using System;

namespace Ikemen.Core.Combat;

/// <summary>Executed combat boundaries. In split Arcade the collision phases occur on a later pass.</summary>
public enum CombatPhase
{
    Input, RootsActionEnd, CollisionBegin, Collision, PrePush, HitCheck, CollisionEnd, Speed, Commit
}

/// <summary>Read-only values from one lead slot at a combat boundary.</summary>
public readonly record struct CombatPhasePlayer(int Slot, int Id, int State, int StateTime, int Action, int? AirElement,
    CombatVector Position, int Facing, int Life, int PendingDamage, int HitPauseTime, bool Guarded, bool Control);

public readonly record struct CombatPhaseObservation(CombatPhase Phase, int EngineTick, int GameTime, int MatchTime,
    int Intro, int RoundState, int Time, int RngState, float SpeedMultiplier, CombatPhasePlayer Player1,
    CombatPhasePlayer Player2, int? Input1, int? Input2, int? ContactCount);

/// <summary>Actual calls for a single lead slot. Damage measures the pending hit buffer, not scripted life changes.</summary>
public sealed class RootConsumption
{
    public long CommandUpdates { get; internal set; }
    public long CommandSamples { get; internal set; }
    public long DamageApplications { get; internal set; }
    public long BufferedDamage { get; internal set; }
}

/// <summary>Optional cumulative counters owned by a live observer, outside the saved simulation state.</summary>
public sealed class CombatConsumption
{
    public long RandomDraws { get; internal set; }
    public RootConsumption Player1 { get; } = new();
    public RootConsumption Player2 { get; } = new();
}

public sealed partial class FightingMatch
{
    /// <summary>Binds a diagnostic counter set to the current leads and shared RNG. Pass null to detach.</summary>
    public void ObserveConsumption(CombatConsumption? counters)
    {
        first.Consumption = counters?.Player1;
        second.Consumption = counters?.Player2;
        random.Consumption = counters;
    }

    /// <summary>
    /// Observes actor and collision steps, including opening and settlement. Callbacks run synchronously and
    /// must not advance the match. A fork or restored snapshot never inherits the observer.
    /// </summary>
    public event Action<CombatPhaseObservation>? PhaseObserved;

    private void ObservePhase(CombatPhase phase, InputBits? input1 = null, InputBits? input2 = null)
    {
        PhaseObserved?.Invoke(new(phase, tick, gameTime, rollbackMatchTime, intro, RoundState, time,
            random.State, PresentationSpeedMultiplier, Read(first), Read(second), (int?)input1, (int?)input2,
            phase is CombatPhase.CollisionEnd or CombatPhase.Commit ? contacts.Count : null));

        static CombatPhasePlayer Read(Actor actor)
        {
            var state = actor.State;
            return new(actor.Slot, state.ScriptId, state.StateNumber, state.StateTime, state.ActionNumber,
                state.Animation?.State.ElementIndex, state.MatchPosition, actor.Facing, state.Life, state.PendingDamage,
                state.HitPauseTime, state.GetHitGuarded, state.Control);
        }
    }
}
