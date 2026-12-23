using System;
using System.Collections.Generic;
using Ikemen.Core.Combat;

namespace Ikemen.Core.Netplay;

/// <summary>State and cues produced by one GGPO simulation pass.</summary>
public readonly record struct RollbackMatchFrame(uint Checksum, CombatFrame? Combat,
    IReadOnlyList<RoundAnnouncementFrame> Announcements, bool AtPresentationBoundary);

/// <summary>Advances the game at the original rollback cadence. Publication of cues belongs to the caller.</summary>
public sealed class RollbackMatch
{
    private readonly DesktopMatchClock clock;
    private bool resetRound;

    public RollbackMatch(FightingMatch match, int logicRate) : this(match, new DesktopMatchClock(logicRate, 60))
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(logicRate);
    }

    private RollbackMatch(FightingMatch match, DesktopMatchClock clock)
    {
        ArgumentNullException.ThrowIfNull(match);
        Match = match;
        Match.UseSynchronizedMatchInput(rollback: true);
        this.clock = clock;
    }

    public FightingMatch Match { get; }

    internal (int Tick, float AccumulatedTicks, float NextStep) ReadTiming() => clock.ReadTiming();

    /// <summary>Creates a checkpoint that includes the fractional clock and pending round reset.</summary>
    public RollbackMatch Fork() => new(Match.Fork(), clock.Copy()) { resetRound = resetRound };

    /// <summary>Returns the final segment frame if the next logical tick replaces a Turns fighter.</summary>
    public RollbackMatchFrame? FinishTurnsSegment()
    {
        if (!clock.LogicPending || !Match.TurnsMemberChangePending) return null;
        // runNextRound exits before action(). The outgoing inputs are recorded with the unchanged world and clock.
        return new(Match.ReadRollbackChecksum(collisionTickPending: false), null, [], false);
    }

    /// <summary>Continues the same match with a new Turns lineup after the TCP synchronization.</summary>
    public void ResumeTurnsSegment(int seed, int preMatchTime, int connectionTime)
    {
        Match.BeginRollbackTurnsRound(seed, preMatchTime, connectionTime);
        clock.ResetRound();
        resetRound = false;
    }

    /// <summary>Runs the original final gameplay pass before leaving the rollback connection.</summary>
    public RollbackMatchFrame Settle(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners,
        Action prepareResults)
    {
        var combat = Match.StepSettlement(input with { Tick = -1 }, partners);
        prepareResults();
        uint checksum = Match.ReadRollbackChecksum(collisionTickPending: false);
        return new(checksum, combat, [], true);
    }

    /// <summary>Advances the confirmed actors behind the results screen.</summary>
    public RollbackMatchFrame AdvanceResults(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners,
        bool characterSounds, Action stepResults)
    {
        var combat = Match.StepPostMatch(input with { Tick = -1 }, characterSounds, partners);
        stepResults();
        uint checksum = Match.ReadRollbackChecksum(collisionTickPending: false);
        return new(checksum, combat, [], true);
    }

    /// <summary>Applies the same physical inputs to the opening or active match.</summary>
    public RollbackMatchFrame Advance(TwoPlayerInputFrame input, IReadOnlyList<PlayerSlotInput>? partners = null)
    {
        if (Match.Complete) throw new InvalidOperationException("The match is over.");
        if (resetRound && clock.LogicPending)
        {
            clock.ResetRound();
            resetRound = false;
        }

        List<RoundAnnouncementFrame>? announcements = null;
        Match.AdvanceRoundPresentation(clock.RoundAnnouncementStep, clock.LogicPending,
            frame => (announcements ??= new()).Add(frame));
        Match.AdvanceWorldPresentation(clock);
        CombatFrame? combat = null;
        if (clock.LogicPending)
        {
            var samples = partners ?? [];
            combat = Match.IntroPending ? Match.StepIntro(input, samples) :
                Match.Step(input with { Tick = Match.NextFrame }, samples);
            resetRound = combat.Round.Over && !combat.Round.MatchOver;
        }

        uint checksum = Match.ReadRollbackChecksum(collisionTickPending: !clock.CompletesLogicTick);
        bool atPresentationBoundary = clock.EndPass(Match.PresentationSpeedMultiplier);
        return new(checksum, combat, announcements is null ? [] : announcements.AsReadOnly(), atPresentationBoundary);
    }
}
