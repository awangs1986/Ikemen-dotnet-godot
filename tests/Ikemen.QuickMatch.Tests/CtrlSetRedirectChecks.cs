using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class CtrlSetRedirectChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/ctrlset-redirect.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        string template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "ctrlset-redirect.cns"));
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = ctrlset-redirect.cns");
        File.WriteAllText(Path.Combine(game, probe), definition);

        foreach (var (id, value, expectedRead, firstAttack) in new[]
        {
            ("", "0", "0 1 0", 8),
            ("EnemyNear, ID", "TeamSide = 2", "1 0 0", 12),
            ("EnemyNear, ID", "TeamSide = 1", "1 1 0", 8),
            ("98761", "(Var(23) := 1)", "1 1 0", 8),
        })
        {
            string controller = $"""
                [State -3, apply authored control permission]
                type = CtrlSet
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 11
                value = {value}

                """;
            if (id.Length != 0) controller += $"redirectid = {id}\n";
            File.WriteAllText(Path.Combine(folder, "ctrlset-redirect.cns"), template.Replace("CONTROL", controller));
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            for (int i = 0; i < 7; i++) match.Step(new(i, InputBits.None, InputBits.None));
            var restored = match.CaptureSnapshot().Restore();
            using var captured = new StringWriter();
            var output = Console.Out;
            int? liveAttack = null, replayAttack = null;
            try
            {
                Console.SetOut(captured);
                for (int i = 7; i < 20; i++)
                {
                    var input = new TwoPlayerInputFrame(i, InputBits.None, i is 8 or 12 ? InputBits.A : InputBits.None);
                    var live = match.Step(input);
                    Console.SetOut(TextWriter.Null);
                    var replay = restored.Step(input);
                    Console.SetOut(captured);
                    if (live.Player2.State == 200) liveAttack ??= i;
                    if (replay.Player2.State == 200) replayAttack ??= i;
                    if (live.Player1.Control != replay.Player1.Control || live.Player2.Control != replay.Player2.Control ||
                        live.Player2.State != replay.Player2.State || live.Player2.Position != replay.Player2.Position)
                        throw new InvalidOperationException($"CtrlSet replay differs for redirect {id} at tick {i}.");
                }
            }
            finally { Console.SetOut(output); }
            var lines = captured.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (liveAttack != firstAttack || replayAttack != firstAttack ||
                lines.Count(line => line == $"ctrl-read {expectedRead}") != 1 ||
                lines.Count(line => line.Contains("invalid RedirectID for CtrlSet: 98761", StringComparison.Ordinal))
                != (id == "98761" ? 1 : 0))
                throw new InvalidOperationException($"CtrlSet {id}, value {value}, attack {liveAttack}/{replayAttack}: {captured}");
        }
        Console.WriteLine("PASS CtrlSet redirects control, consumes only actionable presses and replays after snapshot");
    }
}
