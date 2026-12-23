using System.Globalization;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitVelocityRedirectChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hitvel-redirect.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        string template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "hitvel-redirect.cns"));
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitvel-redirect.cns");
        File.WriteAllText(Path.Combine(game, probe), definition);

        foreach (var (id, x, expected) in new[]
        {
            ("EnemyNear, ID", "TeamSide = 1", -2.5f),
            ("EnemyNear, ID", "TeamSide = 2", 0f),
            ("98761", "(Var(23) := 1)", 0f),
        })
        {
            string controller = $"""
                [State -3, apply hit velocity]
                type = HitVelSet
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 12
                redirectid = {id}
                x = {x}
                y = TeamSide = 2
                """;
            File.WriteAllText(Path.Combine(folder, "hitvel-redirect.cns"), template.Replace("CONTROL", controller));
            var live = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            var frame = live.Step(new(0, InputBits.None, InputBits.None));
            for (int i = 1; i < 8; i++) frame = live.Step(new(i, InputBits.None, InputBits.None));
            if (frame.Player2.Life != 89) throw new InvalidOperationException("The hit must actually land before redirect.");
            var restored = live.CaptureSnapshot().Restore();
            var outcome = Check(live, assertConsole: true);
            var replay = Check(restored, assertConsole: false);
            if (outcome != replay)
                throw new InvalidOperationException("Restoring before HitVelSet changed the movement trajectory.");

            (CombatVector Position, CombatVector Velocity) Check(FightingMatch match, bool assertConsole)
            {
                using var captured = new StringWriter(CultureInfo.InvariantCulture);
                var output = Console.Out;
                CombatFrame next;
                try
                {
                    Console.SetOut(captured);
                    next = match.Step(new(8, InputBits.None, InputBits.None));
                }
                finally { Console.SetOut(output); }
                if (next.Player2.Position.X != frame.Player2.Position.X - expected)
                    throw new InvalidOperationException("HitVelSet did not move the targeted character on the expected tick.");
                var movement = (next.Player2.Position, next.Player2.Velocity);
                if (!assertConsole) return movement;
                string[] lines = captured.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
                string read = lines.Single(line => line.StartsWith("hitvel-read ", StringComparison.Ordinal));
                float[] values = read.Split(' ').Skip(1).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
                if (!values.SequenceEqual(new[] { 0f, expected, 0f, 0f }) ||
                    lines.Count(line => line.Contains("invalid RedirectID for HitVelSet: 98761", StringComparison.Ordinal))
                    != (id == "98761" ? 1 : 0))
                    throw new InvalidOperationException($"HitVelSet redirect {id}, x={x}: {captured}");
                return movement;
            }
        }

        Console.WriteLine("PASS HitVelSet redirects stored hit velocity, skips disabled axes and rejected expressions after snapshot");
    }
}
