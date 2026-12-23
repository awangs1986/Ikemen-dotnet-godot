using System.Globalization;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class TurnRedirectChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/turn-redirect.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        string template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "turn-redirect.cns"));
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = turn-redirect.cns");
        File.WriteAllText(Path.Combine(game, probe), definition);

        foreach (var (id, expected) in new (string, float[])[]
        {
            ("", [-1, -1, -.5f, .75f]),
            ("ID", [-1, -1, -.5f, .75f]),
            ("EnemyNear, ID", [1, 1, .5f, -.75f]),
            ("98761", [1, -1, .5f, .75f]),
        })
        {
            string controller = """
                [State -3, apply authored turn]
                type = Turn
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 12

                """;
            if (id.Length != 0) controller += $"redirectid = {id}\n";
            File.WriteAllText(Path.Combine(folder, "turn-redirect.cns"), template.Replace("CONTROL", controller));
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            var frame = match.Step(new(0, InputBits.None, InputBits.None));
            for (int i = 1; i < 8; i++) frame = match.Step(new(i, InputBits.None, InputBits.None));
            if (frame.Player1.Facing != 1 || frame.Player2.Facing != -1)
                throw new InvalidOperationException("The two actors must still face each other before the authored frame.");
            var restored = match.CaptureSnapshot().Restore();
            var input = new TwoPlayerInputFrame(8, InputBits.None, InputBits.None);
            using var captured = new StringWriter(CultureInfo.InvariantCulture);
            var output = Console.Out;
            CombatFrame after;
            try
            {
                Console.SetOut(captured);
                after = match.Step(input);
            }
            finally { Console.SetOut(output); }
            string[] lines = captured.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            var values = lines.Single(line => line.StartsWith("turn-read ", StringComparison.Ordinal))
                .Split(' ').Skip(1).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
            if (!values.SequenceEqual(expected) ||
                lines.Count(line => line.Contains("invalid RedirectID for Turn: 98761", StringComparison.Ordinal))
                != (id == "98761" ? 1 : 0))
                throw new InvalidOperationException($"Turn redirect {id}: {captured}");

            var replay = restored.Step(input);
            if (after.Player1.Facing != expected[0] || after.Player2.Facing != expected[1] ||
                after.Player1.Position.X != frame.Player1.Position.X + .5f ||
                after.Player2.Position.X != frame.Player2.Position.X - .75f ||
                Movement(after.Player1) != Movement(replay.Player1) || Movement(after.Player2) != Movement(replay.Player2))
                throw new InvalidOperationException($"Turn redirect {id} changed the authored tick or world movement.");
        }
        Console.WriteLine("PASS Turn redirect changes only the resolved facing, preserves world movement and replays after snapshot");
    }

    private static (int Facing, CombatVector Position, CombatVector Velocity) Movement(FighterFrame frame) =>
        (frame.Facing, frame.Position, frame.Velocity);
}
