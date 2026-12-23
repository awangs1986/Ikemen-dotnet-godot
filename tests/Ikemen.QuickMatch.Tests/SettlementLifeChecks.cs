using System;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SettlementLifeChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        var test = setup with { LifePercentage = 80, RoundTimeTicks = 1, MatchWins = 1, MaxDraws = 0 };
        var (tied, before) = Play(test);
        Check(tied.WinnerTeam == 0 && before.Player1.Life == 104 && before.Player2.Life == 104,
            $"draw before handoff: winner={tied.WinnerTeam}, life={before.Player1.Life}/{before.Player2.Life}");
        var snapshot = tied.CaptureSnapshot();
        var after = tied.StepSettlement(new(-1, InputBits.None, InputBits.None));
        Check(after.Player1.Life == 130 && after.Player2.Life == 130, "the draw restores authored life");
        var replayed = snapshot.Restore().StepSettlement(new(-1, InputBits.None, InputBits.None));
        Check(after.Player1.Life == replayed.Player1.Life && after.Player2.Life == replayed.Player2.Life,
            "restoring a pre-settlement snapshot repeats the authored-life handoff");

        var (decisive, final) = Play(test with
        {
            ModeContext = new MatchModeContext(1, 1)
            {
                Player2StartingStats = new(30, null, null, null, null),
            },
        });
        var result = decisive.StepSettlement(new(-1, InputBits.None, InputBits.None));
        Check(decisive.WinnerTeam == 1 && final.Player1.Life == 104 && final.Player2.Life == 30 &&
            result.Player1.Life == final.Player1.Life && result.Player2.Life == final.Player2.Life,
            $"decisive handoff: winner={decisive.WinnerTeam}, {final.Player1.Life}/{final.Player2.Life} => {result.Player1.Life}/{result.Player2.Life}");
        Console.WriteLine("PASS authored post-match life is restored only for eligible roots");

        (FightingMatch Match, CombatFrame Final) Play(MatchSetup definition)
        {
            var match = definition.Load(game).Start(514);
            CombatFrame? frame = null;
            for (int i = 0; i < 1200 && !match.Complete; i++)
                frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            return match.Complete && frame is not null ? (match, frame)
                : throw new InvalidOperationException("The settlement fixture never resolved.");
        }
    }

    private static void Check(bool result, string reason)
    {
        if (!result) throw new InvalidOperationException(reason);
    }
}
