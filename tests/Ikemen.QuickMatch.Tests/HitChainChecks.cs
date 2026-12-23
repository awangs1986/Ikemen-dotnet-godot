using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitChainChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hit-chain.def";
        var def = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hit-chain.cns");
        File.WriteAllText(Path.Combine(game, probe), def);
        var script = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "hit-chain.cns"));

        // P1's first normal hit sets ID 91. Follow-up changes only the filter.
        (string Filter, int FinalLife)[] cases =
        [
            ("", 16),
            ("chainid = 91", 16),
            ("chainid = 90", 89),
            ("nochainid = 1,2,3,4,5,6,7,90", 16),
            ("nochainid = 1,2,3,4,5,6,7,91", 89),
            ("nochainid = 1,2,3,4,5,6,7", 16),
            ("chainid = 91\nnochainid = 91", 89),
            ("chainid = -2", 16),
        ];

        foreach (var (filter, finalLife) in cases)
        {
            File.WriteAllText(Path.Combine(game, "chars/hit-confirm/hit-chain.cns"), script.Replace("FILTER", filter));
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", roundTimeTicks: 720, matchWins: 1).Start(783);
            CombatFrame? first = null;
            for (int tick = 0; tick <= 5; tick++)
                first = match.Step(new(tick, InputBits.None, InputBits.None));
            if (first!.Player2.Life != 89 || first.Player1.State != 777)
                throw new Exception("Hit-chain fixture must first land the 41-life strike.");

            var restored = match.CaptureSnapshot().Restore();
            for (int tick = 6; tick <= 16; tick++)
            {
                var input = new TwoPlayerInputFrame(tick, InputBits.None, InputBits.None);
                var live = match.Step(input);
                var replay = restored.Step(input);
                int expectedLife = tick < 9 ? 89 : finalLife;
                if (live.Player1.State != 778 || live.Player2.Life != expectedLife ||
                    replay.Player2.Life != expectedLife || replay.Player2.State != live.Player2.State)
                    throw new Exception($"Hit-chain {filter} treated the second strike differently at tick {tick}.");
            }
        }
        Console.WriteLine("PASS HitDef chain and eight-entry exclusion control the exact follow-up frame before and after snapshot");
        RunRecovery(game, probe);
    }

    private static void RunRecovery(string game, string probe)
    {
        var template = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "hit-chain-recovery.cns"));
        const string begin = "FIRST_HIT_START";
        const string end = "FIRST_HIT_END";
        int from = template.IndexOf(begin, StringComparison.Ordinal);
        int to = template.IndexOf(end, StringComparison.Ordinal) + end.Length;
        (bool First, string Filter, int FinalLife)[] cases =
        [
            (false, "chainid = 0", 130),
            (false, "", 57),
            (true, "chainid = 0", 16),
            (true, "", 16),
            (true, "chainid = 91", 89),
        ];
        foreach (var (first, filter, finalLife) in cases)
        {
            string script = first ? template.Replace(begin, "").Replace(end, "") : template.Remove(from, to - from);
            File.WriteAllText(Path.Combine(game, "chars/hit-confirm/hit-chain.cns"), script.Replace("FILTER", filter));
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", roundTimeTicks: 720, matchWins: 1).Start(783);
            for (int tick = 0; tick < 46; tick++)
                match.Step(new(tick, InputBits.None, InputBits.None));
            // The HitDef is already authored, but contact still lies ahead.
            var recovered = match.CaptureSnapshot().Restore();
            int beforeLife = first ? 89 : 130;
            for (int tick = 46; tick < 52; tick++)
            {
                var input = new TwoPlayerInputFrame(tick, InputBits.None, InputBits.None);
                var live = match.Step(input);
                var restored = recovered.Step(input);
                int expectedLife = tick == 46 ? beforeLife : finalLife;
                if (live.Player2.Life != expectedLife || restored.Player2.Life != expectedLife)
                    throw new Exception($"Chain recovery differs for first={first}, {filter}, tick {tick}: " +
                        $"expected {expectedLife}, live {live.Player2.Life}, restored {restored.Player2.Life}.");
            }
        }
        Console.WriteLine("PASS Fresh ID -1 and recovered raw ID 0 produce different contact at the same follow-up frame");
    }
}
