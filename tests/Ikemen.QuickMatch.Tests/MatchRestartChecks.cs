using System.Globalization;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class MatchRestartChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/match-restart-probe.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = restart.cns\nst6 = restart.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/restart.cns"), """
            [Statedef -3]
            [State -3, restart current round]
            type = MatchRestart
            trigger1 = PlayerNo = 1 && GameTime = 11

            [State -3, same tick still runs with the flag set]
            type = LifeSet
            trigger1 = PlayerNo = 1 && GameTime = 11 && DebugMode(RoundReset)
            value = 13
            """);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/restart.zss"), """
            [StateDef -4]
            if PlayerNo = 1 && GameTime = 10 { var(29) := Random; }
            if GameTime = 10 || GameTime = 16 {
                var(30) := 41;
                fvar(30) := 3.5;
                sysvar(1) := 77;
                Map(Probe) := 85;
            }
            if PlayerNo = 1 && GameTime = 17 {
                MatchRestart {
                    resetmatch: (var(31) = 9);
                    p2palette: (var(31) := var(31) + 2);
                    p1palette: (var(31) := var(31) + 1);
                    p2def: "unused.def";
                    preservevars: (var(31) := var(31) + 4), 0;
                    reload: (var(31) := 2) = 0;
                }
            }
            if PlayerNo = 1 && RoundState = 2 {
                if RoundNo = 1 && InputTime(x) = 1 {
                    ScoreAdd { value: 25.5; }
                    RoundTimeAdd { value: -150; }
                }
                if RoundNo = 2 && (InputTime(c) = 1 || InputTime(z) = 1) {
                    ScoreAdd { value: 9; }
                    if InputTime(c) = 1 { MatchRestart { resetmatch: 1; } }
                }
            }
            DisplayToClipboard {
                text: "%d %v %d %d %d\n%v %v %d %d";
                params: var(30), fvar(30), sysvar(1), Floor(Map(Probe)), var(31), Score, ScoreTotal, TimeElapsed, TimeTotal;
            }
            """);
        var definition = (original with { Player1 = probe, Player2 = probe, MatchWins = 2 }).Load(game);
        var match = definition.StartLive(783);
        AdvanceThrough(match, 10);
        var snapshot = match.CaptureSnapshot();
        CheckRoundRestarts(match);
        CheckRoundRestarts(snapshot.Restore());

        CheckSynchronizedRestarts(definition.Start(783, 0, 0, null, 0, default, synchronizedInput: true));
        var delayed = definition.StartLive(783);
        delayed.UseSynchronizedMatchInput();
        CheckSynchronizedRestarts(delayed);

        var rollback = new RollbackMatch(definition.StartLive(783), 60);
        var rollbackMatch = rollback.Match;
        AdvanceThrough(rollbackMatch, 10);
        CheckImplicitRestartSuppressed(rollbackMatch);
        AdvanceThrough(rollbackMatch, 16);
        var rollbackBefore = Step(rollbackMatch);
        var rollbackAfter = Step(rollbackMatch);
        if (rollbackBefore.RoundRestarted || rollbackAfter.Tick != rollbackBefore.Tick + 1 ||
            ReadVariables(rollbackAfter.Player1) != "41 3.5 77 85 9")
            throw new Exception("Rollback consumed a local match-reset flag or skipped its parameter evaluation.");

        CheckAcrossRoundHistory(match);
        Console.WriteLine("PASS MatchRestart defers round and match resets, preserves selected variables, and isolates snapshot branches");
    }

    private static void CheckAcrossRoundHistory(FightingMatch match)
    {
        int roundOneElapsed = 0;
        for (int attempts = 0; attempts < 120; attempts++)
        {
            var live = Step(match);
            if (live.RoundState != 2) continue;
            var scored = ReadAccounting(Step(match, InputBits.X).Player1);
            if (scored.CurrentScore != 25.5f || scored.TotalScore != 25.5f || scored.RoundElapsed < 150 ||
                scored.RoundElapsed != scored.TotalElapsed)
                throw new Exception("The first active round did not accrue the authored score and time.");
            roundOneElapsed = scored.RoundElapsed;
            break;
        }
        if (roundOneElapsed == 0) throw new Exception("MatchRestart never resumed active battle input.");
        match.SetDebugLife(0, side: 2);

        for (int attempts = 0; attempts < 1200; attempts++)
        {
            var frame = Step(match);
            var accounting = ReadAccounting(frame.Player1);
            if (frame.Round.Number == 1)
            {
                roundOneElapsed = accounting.RoundElapsed;
                continue;
            }
            if (frame.RoundState != 2) continue;
            if (frame.Round.FirstWins != 1 || accounting.TotalScore != 25.5f || accounting.CurrentScore != 0 ||
                accounting.TotalElapsed != roundOneElapsed + accounting.RoundElapsed)
                throw new Exception("The ordinary round transition did not preserve the first-round history.");

            var control = match.Fork();
            var unchanged = Step(control, InputBits.Z);
            var controlScore = ReadAccounting(unchanged.Player1);
            if (unchanged.RoundRestarted || unchanged.Round.Number != 2 ||
                controlScore is not { CurrentScore: 9, TotalScore: 34.5f } ||
                controlScore.TotalElapsed != roundOneElapsed + controlScore.RoundElapsed)
                throw new Exception("The ordinary no-reset branch did not retain both rounds' accounting.");

            var trigger = Step(match, InputBits.C);
            var restored = Step(match);
            if (!trigger.RoundRestarted || trigger.Round.FirstWins != 1 ||
                ReadAccounting(trigger.Player1) is not { CurrentScore: 9, TotalScore: 34.5f } ||
                restored.Round.Number != 1 || restored.Round.FirstWins != 0 || restored.Tick != 0 ||
                restored.ScriptGameTime != trigger.ScriptGameTime + 1 ||
                ReadAccounting(restored.Player1) != new Accounting(0, 25.5f, 0, roundOneElapsed) ||
                match.RecordedScores.Player1 != 25 || match.ElapsedMatchTicks != roundOneElapsed)
                throw new Exception("MatchRestart did not restore round one while preserving completed time and score.");
            Console.WriteLine("PASS MatchRestart preserves completed score and timer history across the full reset");
            return;
        }
        throw new Exception("MatchRestart probe did not reach round two.");
    }

    private static void CheckRoundRestarts(FightingMatch match)
    {
        var before = Step(match);
        if (!before.RoundRestarted || before.Player1.Life != 13 || before.ScriptGameTime != 11 || before.RngState == 783)
            throw new Exception("MatchRestart did not expose its flag and finish the triggering tick.");
        var restarted = Step(match);
        if (restarted.Tick != 0 || restarted.ScriptGameTime != 12 || restarted.RngState != before.RngState ||
            restarted.Player1.Life != restarted.Player1.MaximumLife || ReadVariables(restarted.Player1) != "0 0 0 0 0")
            throw new Exception("MatchRestart did not restore the round start while keeping the session clock and RNG.");
        AdvanceThrough(match, 16);
        CheckExplicitRestart(match);
    }

    private static void CheckSynchronizedRestarts(FightingMatch match)
    {
        AdvanceThrough(match, 10);
        CheckImplicitRestartSuppressed(match);
        AdvanceThrough(match, 16);
        CheckExplicitRestart(match);
    }

    private static void CheckImplicitRestartSuppressed(FightingMatch match)
    {
        var suppressed = Step(match);
        if (suppressed.RoundRestarted || suppressed.Player1.Life == 13)
            throw new Exception("Synchronized input treated an implicit MatchRestart as a local round reset.");
    }

    private static void CheckExplicitRestart(FightingMatch match)
    {
        var before = Step(match);
        var after = Step(match);
        if (!before.RoundRestarted || after.Tick != 0 || after.ScriptGameTime != 18 ||
            ReadVariables(after.Player1) != "41 3.5 0 85 9" || ReadVariables(after.Player2) != "0 0 0 0 0")
            throw new Exception($"MatchRestart did not preserve the requested ordinary variables and map. " +
                $"P1 '{ReadVariables(after.Player1)}', P2 '{ReadVariables(after.Player2)}'.");
    }

    private readonly record struct Accounting(float CurrentScore, float TotalScore, int RoundElapsed, int TotalElapsed);

    private static Accounting ReadAccounting(FighterFrame actor)
    {
        var fields = actor.DebugClipboard is [_, var metrics] ? metrics.Split(' ')
            : throw new Exception("Missing MatchRestart accounting probe.");
        return new(float.Parse(fields[0], CultureInfo.InvariantCulture), float.Parse(fields[1], CultureInfo.InvariantCulture),
            int.Parse(fields[2], CultureInfo.InvariantCulture), int.Parse(fields[3], CultureInfo.InvariantCulture));
    }

    private static string? ReadVariables(FighterFrame actor) => actor.DebugClipboard?.FirstOrDefault();

    private static CombatFrame Step(FightingMatch match, InputBits input = InputBits.None) => match.IntroPending
        ? match.StepIntro(input) : match.Step(new(match.NextFrame, input, InputBits.None));

    private static void AdvanceThrough(FightingMatch match, int gameTime)
    {
        while (match.GameTime <= gameTime) Step(match);
    }
}
