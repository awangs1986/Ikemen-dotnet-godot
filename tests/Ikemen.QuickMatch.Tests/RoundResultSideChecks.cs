using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class RoundResultSideChecks
{
    private const string Observe = """
        PrintToConsole {
            text: "SIDE43:%d:%d:%d:%d:%d:%d:%d:%d:%d:%d|%d:%d:%d:%d:%d:%d";
            params: TeamSide, Win, Lose, RoundsWon, WinKO, WinTime, WinPerfect, WinClutch, WinSpecial, WinHyper,
                (PlayerID(Var(47)), TeamSide), (PlayerID(Var(47)), Win), (PlayerID(Var(47)), Lose),
                (PlayerID(Var(47)), RoundsWon), (PlayerID(Var(47)), LoseKO), (PlayerID(Var(47)), LoseTime);
        }
        """;

    internal static void Run(string game, MatchSetup setup)
    {
        const string dir = "chars/hit-confirm/";
        const string actor = dir + "result-side.def";
        const string stage = "stages/result-side.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = result-side.cns\nst5 = result-side.zss"));
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, setup.Stage))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));

        Check("SA", "1:0:1:0:1:0", "1:0");
        Check("HA", "1:0:1:0:0:1", "1:0");
        Check(null, "0:1:0:1:0:0", "0:1");
        Console.WriteLine("PASS physical-slot results survive same-tick side swaps, neutrality and restoration after KO and time over");

        void Check(string? attack, string winFlags, string lossFlags)
        {
            // The sweep actually connects, or the clock runs out with both roots still alive.
            File.WriteAllText(Path.Combine(game, dir + "result-side.cns"), File.ReadAllText(Path.Combine(game, dir + "round.cns"))
                .Replace("attr = S, NA", "attr = S, " + (attack ?? "NA")).Replace("damage = 65, 0", "damage = 5000, 0"));
            string action = attack is null
                ? "LifeSet { value: 9; }\nLifeSet { redirectid: Var(47); value: 3; }"
                : "ChangeState { value: 230; ctrl: 0; }";
            File.WriteAllText(Path.Combine(game, dir + "result-side.zss"), $$"""
                [StateDef -4]
                if !IsHelper && RoundState = 2 && Var(46) = 0 {
                    Var(46) := 1;
                    Var(47) := (P2, ID);
                    {{action}}
                }
                if !IsHelper && Win && RoundsWon = 1 && Var(49) = 0 {
                    Var(49) := 1;
                    {{Observe}}
                    ModifyPlayer { teamside: 2; }
                    ModifyPlayer { redirectid: Var(47); teamside: 1; }
                    {{Observe}}
                    ModifyPlayer { teamside: 0; }
                    ModifyPlayer { redirectid: Var(47); teamside: 0; }
                    {{Observe}}
                    ModifyPlayer { teamside: 1; }
                    ModifyPlayer { redirectid: Var(47); teamside: 2; }
                    {{Observe}}
                }
                """);
            var match = (setup with { Player1 = actor, Stage = stage, RoundTimeTicks = attack is null ? 12 : 90, MatchWins = 1 })
                .Load(game).Start(783);
            using var captured = new StringWriter();
            var output = Console.Out;
            RoundFrame? round = null;
            try
            {
                Console.SetOut(captured);
                for (int tick = 0; tick < 700 && !match.Complete; tick++)
                    round = match.Step(new(match.NextFrame, default, default)).Round;
            }
            finally { Console.SetOut(output); }

            string Result(int first, int second) => $"SIDE43:{first}:1:0:1:{winFlags}|{second}:0:1:0:{lossFlags}";
            var expected = new[] { Result(1, 2), Result(2, 1), "SIDE43:0:0:0:0:0:0:0:0:0:0|0:0:0:0:0:0", Result(1, 2) };
            var actual = captured.ToString().Split('\n', StringSplitOptions.TrimEntries)
                .Where(line => line.StartsWith("SIDE43:", StringComparison.Ordinal)).ToArray();
            if (match.WinnerTeam != 1 || round is not { Winner: 0, FirstWins: 1, SecondWins: 0 } ||
                round.Finish != (attack is null ? RoundFinish.Time : RoundFinish.Knockout) || !actual.SequenceEqual(expected))
                throw new Exception($"{attack ?? "time"} result-side mismatch: {round}; got {string.Join("; ", actual)}");
        }
    }
}
