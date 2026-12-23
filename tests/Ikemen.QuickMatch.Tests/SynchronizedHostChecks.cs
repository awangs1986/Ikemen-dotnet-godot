using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SynchronizedHostChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/synchronized-host.def";
        var folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = synchronized-host.cns"));
        File.WriteAllText(Path.Combine(folder, "synchronized-host.cns"), """
            [Statedef -2]
            [State -2, expose host selection]
            type = LifeSet
            trigger1 = RoundState = 2
            value = 70 + IsHost
            """);
        var definition = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 2);
        var local = definition.Start(1729);
        var rollback = local.Fork();
        rollback.UseSynchronizedMatchInput(rollback: true);
        Check(local, 70, 70, "local original remains local after rollback fork");
        Check(rollback, 71, 70, "rollback fork first human");
        var first = Replay(0, 0);
        Check(first, 71, 70, "replay with two humans");
        Check(Replay(3, 0), 70, 71, "replay with slot one CPU");
        Check(Replay(3, 3), 70, 70, "replay with two CPU slots then an empty slot");
        var second = Replay(3, 0).CaptureSnapshot().Restore();
        Check(second, 70, 71, "restored replay uses its own roster");
        Console.WriteLine("PASS IsHost distinguishes local play and resolves the first zero-AI slot after replay, fork and restore");

        FightingMatch Replay(float p1, float p2) => definition.Start(1729, p1, p2, null, 0, default,
            synchronizedInput: true);

        static void Check(FightingMatch match, int p1, int p2, string mode)
        {
            for (var tick = 0; tick < 6; tick++)
            {
                var frame = match.Step(new(tick, InputBits.None, InputBits.None));
                if ((frame.Player1.Life, frame.Player2.Life) != (p1, p2))
                    throw new InvalidOperationException($"{mode}, tick {tick}: expected host markers {p1},{p2}; " +
                        $"got {frame.Player1.Life},{frame.Player2.Life}.");
            }
        }
    }
}
