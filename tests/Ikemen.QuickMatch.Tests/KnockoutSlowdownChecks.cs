using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class KnockoutSlowdownChecks
{
    internal static void Run(string game, string fighter, CombatInputTape tape)
    {
        const string fight = "reference/slowdown.def";
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, "reference/fight.def"))
            .Replace("[Round]\n", "[Round]\nslow.time = 6\nslow.speed = .25\nko.displaytime = 12\n"));

        MatchDefinition Load(int? duration = null) => MatchDefinition.Load(game, fighter, fighter,
            "stages/robot-duel.def", fight, "reference/config.ini", roundTimeTicks: duration, matchWins: 2, maxDraws: 0);

        var definition = Load();
        float[] normal = [.25f, .25f, .25f, .4375f, .625f, .8125f, 1f];
        CheckRates(definition.Start(tape.Seed), tape, normal);
        CheckPresentation(definition.Start(tape.Seed), tape);
        CheckRoundClockOrder();

        var timeout = Load(8).Start(tape.Seed);
        while (!timeout.Complete)
        {
            timeout.Step(new(timeout.NextFrame, InputBits.None, InputBits.None));
            if (timeout.PresentationSpeedMultiplier != 1) throw new Exception("Timeout started KO slowdown.");
        }

        string fighterPath = Path.Combine(game, fighter);
        string authored = File.ReadAllText(fighterPath);
        File.WriteAllText(fighterPath, authored.Replace("st4 = round.cns", "st4 = round.cns\nst5 = slowdown.zss"));
        File.WriteAllText(Path.Combine(Path.GetDirectoryName(fighterPath)!, "slowdown.zss"), """
            [StateDef -4]
            ignoreHitPause if TeamSide = 1 && GameVar(slowtime) >= 5 {
                AssertSpecial { flag: NoKOSlow }
            }
            """);
        try
        {
            CheckRates(Load().Start(tape.Seed), tape, [1f, 1f, ..normal.Skip(2)]);
        }
        finally
        {
            File.WriteAllText(fighterPath, authored);
        }
        Console.WriteLine("PASS KO slowdown resets per round, fades through authored speeds and keeps round cues on the presentation clock");
    }

    private static void CheckRoundClockOrder()
    {
        var fast = new DesktopMatchClock(60, 120);
        if (!fast.LogicPending || fast.RoundClockOrder != MatchRoundClockOrder.SharedPass)
            throw new Exception("The first desktop pass must advance both actor and collision phases.");
        fast.EndPass();
        if (!fast.LogicPending || fast.RoundClockOrder != MatchRoundClockOrder.LaterCollision)
            throw new Exception("120 FPS must defer the next collision boundary past the actor pass.");
        fast.EndPass();
        if (fast.LogicPending)
            throw new Exception("The separate collision pass must not consume another actor input.");
        fast.EndPass();
        if (!fast.LogicPending)
            throw new Exception("The next actor pass must follow the separate collision phase.");

        static HashSet<MatchRoundClockOrder> CollectOrders(int rate)
        {
            var clock = new DesktopMatchClock(60, rate);
            HashSet<MatchRoundClockOrder> orders = [];
            for (int i = 0; i < rate; i++)
            {
                if (clock.LogicPending) orders.Add(clock.RoundClockOrder);
                clock.EndPass();
            }
            return orders;
        }

        if (!CollectOrders(60).SetEquals([MatchRoundClockOrder.SharedPass]) ||
            !CollectOrders(90).SetEquals([MatchRoundClockOrder.SharedPass, MatchRoundClockOrder.LaterCollision]))
            throw new Exception("Round clock order must follow the actual phase, not the selected FPS alone.");
        Console.WriteLine("PASS desktop round-clock ordering follows shared and separate collision passes");
    }

    private static void CheckRates(FightingMatch match, CombatInputTape tape, float[] expected)
    {
        var rates = new List<float>();
        var round = 0;
        int verified = 0;
        foreach (var input in tape.Frames)
        {
            var frame = match.Step(input);
            if (frame.Round.Finish != RoundFinish.Knockout) continue;
            if (frame.Round.Number != round)
            {
                round = frame.Round.Number;
                rates.Clear();
            }
            if (rates.Count >= expected.Length) continue;
            rates.Add(match.PresentationSpeedMultiplier);
            if (rates.Count != expected.Length) continue;
            if (!rates.SequenceEqual(expected))
                throw new Exception($"Round {round} KO speeds: expected {string.Join(", ", expected)}, got {string.Join(", ", rates)}.");
            verified++;
        }
        if (verified != 2) throw new Exception("The tape must exercise two full KO slowdown sequences.");
    }

    private static void CheckPresentation(FightingMatch match, CombatInputTape tape)
    {
        var clock = new DesktopMatchClock(60, 60);
        var actual = new List<(int Intro, int KoCue)>();
        CombatFrame? frame = null;
        int cue = -1;
        for (int pass = 0; pass < tape.Frames.Count && actual.Count < 6; pass++)
        {
            match.AdvanceRoundPresentation(clock.RoundAnnouncementStep, clock.LogicPending, next => cue = next.FinishTick);
            if (clock.LogicPending) frame = match.Step(tape.Frames[(int)match.NextFrame]);
            if (frame?.Round.Finish == RoundFinish.Knockout) actual.Add((frame.Round.Intro, cue));
            clock.EndPass(match.PresentationSpeedMultiplier);
        }
        (int Intro, int KoCue)[] expected = [(-1, -1), (-2, 0), (-2, 1), (-2, 2), (-2, 3), (-3, 4)];
        if (!actual.SequenceEqual(expected))
            throw new Exception($"KO presentation: expected {string.Join(", ", expected)}, got {string.Join(", ", actual)}.");
    }
}
