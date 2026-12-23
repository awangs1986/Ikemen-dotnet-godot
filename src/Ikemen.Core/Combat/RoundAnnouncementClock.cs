// Ikemen GO v1.0.0 fightscreen.go: FightScreenRound.act, handleRoundIntro and handleRoundOutro.
// See ../THIRD-PARTY-NOTICES.txt.

namespace Ikemen.Core.Combat;

internal readonly record struct RoundAnnouncementTeam(int Size, bool HasHuman);

internal sealed class RoundAnnouncementClock
{
    internal RoundAnnouncementClock Copy() => (RoundAnnouncementClock)MemberwiseClone();

    private enum Phase { Waiting, Showing, Ended }

    private readonly RoundTiming timing;
    private readonly int roundDuration;
    private readonly bool single, final;
    private int roundTick = -1, fightTick = -1, finishTick = -1, resultTick = -1;
    private int fightDelay, fightSteps, koSteps, dkoSteps, timeOverSteps, resultSteps;
    private Phase roundPhase, fightPhase, finishPhase, resultPhase;
    private RoundFinish finishKind;
    private RoundResultAnnouncementKind resultKind;
    private int resultSide = -1, resultTeamSize = 1;
    private bool outroStarted;
    private float outroAccumulator;

    internal bool FightTimerStarted { get; private set; }
    internal bool FightStarted => fightPhase != Phase.Waiting;
    internal bool FightEnded => fightPhase == Phase.Ended;
    internal bool OutroStarted => outroStarted;

    internal RoundAnnouncementClock(RoundTiming timing, int number, bool decisive, bool maximumDrawsReached, bool skipFight)
    {
        this.timing = timing;
        single = decisive && number == 1;
        final = decisive && number > 1 && maximumDrawsReached;
        roundDuration = timing.RoundCall.AfterStart(number, decisive, maximumDrawsReached);
        if (skipFight) fightPhase = Phase.Ended;
    }

    internal RoundAnnouncementFrame Capture() => new(roundTick, fightTick, finishTick, resultTick, single, final)
    {
        RoundVisible = roundPhase == Phase.Showing,
        FightVisible = fightPhase == Phase.Showing,
        FinishVisible = finishPhase == Phase.Showing,
        ResultVisible = resultPhase == Phase.Showing,
        FinishKind = finishKind,
        ResultKind = resultKind,
        ResultSide = resultSide,
        ResultTeamSize = resultTeamSize
    };

    /// <returns>Whether SkipFightDisplay has released the authored control wait.</returns>
    internal bool AdvanceIntro(RoundAssertions assertions)
    {
        if (roundPhase == Phase.Ended && fightPhase == Phase.Ended) return false;
        if (roundPhase != Phase.Ended)
        {
            if (assertions.Has(RoundAssertion.SkipRoundDisplay))
            {
                roundTick = -1;
                roundPhase = Phase.Ended;
            }
            else if (++roundTick >= timing.RoundCallTime)
                roundPhase = (long)roundTick - timing.RoundCallTime >= roundDuration ? Phase.Ended : Phase.Showing;
        }

        if (roundPhase == Phase.Ended && assertions.Has(RoundAssertion.SkipFightDisplay))
        {
            if (fightPhase != Phase.Ended) fightTick = -1;
            fightPhase = Phase.Ended;
            return true;
        }

        if (fightPhase == Phase.Waiting && roundPhase != Phase.Waiting)
        {
            if (fightDelay++ >= timing.FightCallTime)
            {
                fightPhase = Phase.Showing;
                FightTimerStarted = true;
            }
        }
        else if (fightPhase == Phase.Showing)
        {
            // The start phase can draw immediately, before the first timer tick. Fight checks End after its Action.
            var fight = timing.AnnouncementTimings.Fight;
            if (++fightTick >= fight.Start && fight.Ended(fightTick, ++fightSteps) && fightTick >= fight.Sound)
                fightPhase = Phase.Ended;
        }
        return false;
    }

    internal int CountOutroTicks(float step, bool logicPending)
    {
        if (!outroStarted)
        {
            if (!logicPending) return 0;
            outroStarted = true;
            return 1;
        }
        outroAccumulator += step;
        int count = (int)outroAccumulator;
        outroAccumulator -= count;
        return count;
    }

    internal void AdvanceOutro(RoundAssertions assertions, RoundFinish finish, int winner, bool pastWait,
        RoundAnnouncementTeam first, RoundAnnouncementTeam second)
    {
        var cues = timing.AnnouncementTimings;
        if (finishPhase != Phase.Ended)
        {
            if (assertions.Has(RoundAssertion.SkipKoDisplay))
            {
                finishPhase = Phase.Ended;
                finishTick = -1;
                finishKind = RoundFinish.Pending;
            }
            else
            {
                finishKind = finish;
                var cue = finish switch
                {
                    RoundFinish.DoubleKnockout => cues.DoubleKnockout,
                    RoundFinish.Time or RoundFinish.TimeDraw => cues.TimeOver,
                    _ => cues.Knockout
                };
                AdvanceOutroCue(cue, ref finishPhase, ref finishTick, ref FinishSteps(finish));
            }
        }

        if (resultPhase == Phase.Ended) return;
        if (assertions.Has(RoundAssertion.SkipWinDisplay))
        {
            resultPhase = Phase.Ended;
            resultTick = resultSide = -1;
            resultKind = RoundResultAnnouncementKind.None;
            resultTeamSize = 1;
        }
        else if (pastWait && SelectResult(cues, finish, winner, first, second) is { } result)
        {
            (resultKind, resultSide, resultTeamSize) = (result.Kind, result.Side, result.Size);
            AdvanceOutroCue(result.Cue, ref resultPhase, ref resultTick, ref resultSteps);
        }
    }

    private ref int FinishSteps(RoundFinish finish)
    {
        if (finish == RoundFinish.DoubleKnockout) return ref dkoSteps;
        if (finish is RoundFinish.Time or RoundFinish.TimeDraw) return ref timeOverSteps;
        return ref koSteps;
    }

    private static void AdvanceOutroCue(RoundAnnouncementCue cue, ref Phase phase, ref int tick, ref int steps)
    {
        if (++tick < cue.Start) return;
        // KO and result check End before Action. Their terminal tick can still play the authored sound.
        if (cue.Ended(tick, steps)) phase = Phase.Ended;
        else
        {
            phase = Phase.Showing;
            steps++;
        }
    }

    private static (RoundResultAnnouncementKind Kind, int Side, int Size, RoundAnnouncementCue Cue)? SelectResult(
        RoundAnnouncementTimings cues, RoundFinish finish, int winner, RoundAnnouncementTeam first, RoundAnnouncementTeam second)
    {
        if (finish == RoundFinish.TimeDraw || finish == RoundFinish.DoubleKnockout && cues.ShowDoubleKnockoutDraw)
            return (RoundResultAnnouncementKind.Draw, -1, 1, cues.Draw);
        if (winner < 0) return null;

        int loser = winner ^ 1;
        var winningTeam = winner == 0 ? first : second;
        var losingTeam = winner == 0 ? second : first;
        var winning = cues.ResultFor(winner, winningTeam.Size);
        var losing = cues.ResultFor(loser, losingTeam.Size);
        if (losingTeam.HasHuman && !winningTeam.HasHuman && losing.AiWin is { } aiWin)
            return (RoundResultAnnouncementKind.AiWin, loser, losingTeam.Size, aiWin);
        if (winningTeam.HasHuman && !losingTeam.HasHuman && winning.AiLose is { } aiLose)
            return (RoundResultAnnouncementKind.AiLose, winner, winningTeam.Size, aiLose);
        return (RoundResultAnnouncementKind.Win, winner, winningTeam.Size, winning.Win);
    }
}
