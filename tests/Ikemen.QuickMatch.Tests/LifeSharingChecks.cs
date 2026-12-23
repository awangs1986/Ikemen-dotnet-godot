using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class LifeSharingChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/life-sharing.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = life-sharing.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/life-sharing.zss"), """
            [StateDef -4]
            if !IsHelper && RoundState = 2 {
                if InputTime(m) = 1 {
                    Var(20) := (P2, ID);
                    Helper { id: 71; stateno: 8871; }
                }
                if InputTime(m) = 2 {
                    LifeSet { value: 47; }
                    RedLifeSet { value: 59; }
                    LifeSet { redirectid: Var(20); value: 45; }
                    RedLifeSet { redirectid: Var(20); value: 55; }
                    ModifyPlayer { redirectid: Var(20); teamside: 1; }
                    LifeSet { value: 41; }
                    Var(21) := (PlayerID(Var(20)), Life);
                    Var(22) := (PlayerID(Var(20)), RedLife);
                    RedLifeSet { value: 54; }
                    LifeSet { redirectid: (Helper(71), ID); value: 29; }
                    RedLifeSet { redirectid: (Helper(71), ID); value: 31; }
                    PrintToConsole { text: "LIFE42-ROOT:%d:%d:%d:%d:%d:%d:%d";
                        params: Var(21), Var(22), (PlayerID(Var(20)), RedLife), Life, RedLife, (Helper(71), Life), (Helper(71), RedLife); }

                    ModifyPlayer { teamside: 0; }
                    ModifyPlayer { redirectid: Var(20); teamside: 0; }
                    LifeSet { redirectid: Var(20); value: 37; }
                    RedLifeSet { redirectid: Var(20); value: 51; }
                    PrintToConsole { text: "LIFE42-NEUTRAL:%d:%d:%d:%d";
                        params: Life, RedLife, (PlayerID(Var(20)), Life), (PlayerID(Var(20)), RedLife); }

                    ModifyPlayer { teamside: 1; }
                    ModifyPlayer { redirectid: Var(20); teamside: 2; }
                    LifeAdd { value: -3; absolute: 1; }
                    PrintToConsole { text: "LIFE42-SPLIT:%d:%d:%d:%d";
                        params: Life, RedLife, (PlayerID(Var(20)), Life), (PlayerID(Var(20)), RedLife); }
                    Var(28) := 1;
                }
            }
            [StateDef 8871; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            PlayerPush { value: 0; }
            if Var(7) = 0 && (Parent, Var(28)) = 1 {
                Var(7) := 1;
                Var(20) := (Parent, Var(20));
                ModifyPlayer { redirectid: Var(20); teamside: 1; }
                LifeSet { redirectid: Var(20); value: Life + 2; }
                RedLifeSet { redirectid: Var(20); value: RedLife + 12; }
                ModifyPlayer { redirectid: Var(20); teamside: 2; }
                PrintToConsole { text: "LIFE42-HELPER:%d:%d:%d:%d:%d:%d";
                    params: (Parent, Life), (Parent, RedLife), (PlayerID(Var(20)), Life), (PlayerID(Var(20)), RedLife), Life, RedLife; }
            }
            """);

        const string config = "reference/life-sharing.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, setup.Config!))
            .Replace("[Options]", "[Options]\nTeam.LifeShare = 1"));
        foreach (bool share in new[] { true, false })
        foreach (bool turns in new[] { false, true })
        {
            var definition = (setup with
            {
                Player1 = actor, Config = share ? config : setup.Config, RedLife = true,
                Player1TurnsReserves = turns ? [new(setup.Player2)] : null,
            }).Load(game);
            if (definition.ActivePlayerSlots is not [1, 2])
                throw new Exception("An inactive Turns reserve must not become a third live root.");
            var match = definition.Start(783);
            var initial = match.Step(new(match.NextFrame, InputBits.M, default));
            var before = match.CaptureSnapshot();
            Check(match, share);
            Check(before.Restore(), share);
            var alternate = before.Restore();
            var idle = alternate.Step(new(alternate.NextFrame, default, default));
            if (idle.Player1.Life != initial.Player1.Life || idle.Player2.Life != initial.Player2.Life ||
                idle.Player1.Hit.RedLife != initial.Player1.Hit.RedLife || idle.Player2.Hit.RedLife != initial.Player2.Hit.RedLife)
                throw new Exception("Shared life leaked into a snapshot branch without the second input.");
        }
        Console.WriteLine("PASS Life/RedLife sharing follows live root alliances and redirected receivers in Single and Turns");
    }

    private static void Check(FightingMatch match, bool share)
    {
        using var log = new StringWriter();
        var output = Console.Out;
        CombatFrame frame;
        try
        {
            Console.SetOut(log);
            match.Step(new(match.NextFrame, InputBits.M, default));
            frame = match.Step(new(match.NextFrame, default, default));
        }
        finally { Console.SetOut(output); }

        string[] expected = share
            ? ["LIFE42-ROOT:41:55:54:41:54:29:31", "LIFE42-NEUTRAL:37:51:37:51",
               "LIFE42-SPLIT:34:51:37:51", "LIFE42-HELPER:31:43:31:43:29:31"]
            : ["LIFE42-ROOT:45:55:55:41:54:29:31", "LIFE42-NEUTRAL:41:54:37:51",
               "LIFE42-SPLIT:38:54:37:51", "LIFE42-HELPER:38:54:31:43:29:31"];
        var rows = log.ToString().Split('\n').Select(s => s.TrimEnd('\r'))
            .Where(s => s.StartsWith("LIFE42-", StringComparison.Ordinal)).ToArray();
        if (!rows.SequenceEqual(expected) || frame.Player1.Life != (share ? 31 : 38) ||
            frame.Player1.Hit.RedLife != (share ? 43 : 54) || frame.Player2.Life != 31 ||
            frame.Player2.Hit.RedLife != 43 || frame.Helpers is not [{ HelperId: 71, Fighter.Life: 29, Fighter.Hit.RedLife: 31 }])
            throw new Exception($"Life sharing {share}: {string.Join(", ", rows)}; " +
                $"P1 {frame.Player1.Life}/{frame.Player1.Hit.RedLife}, P2 {frame.Player2.Life}/{frame.Player2.Hit.RedLife}.");
    }
}
