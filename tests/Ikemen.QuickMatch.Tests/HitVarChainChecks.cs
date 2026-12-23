using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitVarChainChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hitvar-chain.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitvar-chain.cns")
            .Replace("anim = robot.air", "anim = hitvar-chain.air"));
        File.WriteAllText(Path.Combine(folder, "hitvar-chain.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 8,-24,120,0
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        foreach (var (redirect, value, filter, clipboard, life) in new[]
        {
            ((string?)null, "0", "chainid = 77", "0 0 0", 130),
            (null, "0", "", "0 0 0", 113),
            ("EnemyNear, ID", "77", "chainid = 77", "0 77 0", 113),
            ("", "77", "chainid = 77", "77 0 0", 130),
            ("EnemyNear, ID", "0", "chainid = 0", "0 0 0", 113),
            ("EnemyNear, ID", "-7", "chainid = 0", "0 0 0", 130),
            ("98761", "(Var(23) := 1)", "chainid = 77", "0 0 0", 130),
        })
        {
            string edit = redirect is null ? "" : $"""
                [State -3, edit existing chain memory]
                type = GetHitVarSet
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 10
                {(redirect.Length == 0 ? "" : $"redirectid = {redirect}")}
                chainid = {value}
                """;
            File.WriteAllText(Path.Combine(folder, "hitvar-chain.cns"), $"""
                [Statedef -3]
                {edit}
                [State -3, read trigger aliases]
                type = DisplayToClipboard
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 10
                text = "%d %d %d"
                params = GetHitVar(ChainID), EnemyNear, GetHitVar(HitID), Var(23)
                [State -3, start actual attack]
                type = ChangeState
                trigger1 = StateNo = 0 && RoundState = 2 && TeamSide = 1 && GameTime = 10
                value = 1800
                [State -3, put P2 in a non-attacking reaction state so recovery does not reset its raw ID]
                type = ChangeState
                trigger1 = StateNo = 0 && RoundState = 2 && TeamSide = 2 && GameTime = 10
                value = 1802

                [Statedef 1802]
                type = S
                movetype = H
                physics = N
                anim = 0
                ctrl = 0

                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                anim = 1800
                ctrl = 0
                [State 1800, filtered attack]
                type = HitDef
                trigger1 = Time = 1
                attr = S, NA
                hitflag = MAF
                {filter}
                id = 55
                damage = 17,0
                pausetime = 0,0
                sparkno = -1
                hitsound = -1
                """);
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            for (int i = 0; i < 6; i++) match.Step(new(i, InputBits.None, InputBits.None));
            var edited = match.Step(new(6, InputBits.None, InputBits.None));
            var restored = match.CaptureSnapshot().Restore();
            if (edited.Player1.DebugClipboard is not [var read] || read != clipboard || edited.Player2.Life != 130)
                throw new InvalidOperationException($"GetHitVarSet {redirect} / {value} must update only the selected raw ID before contact.");
            Check(match);
            Check(restored);
            void Check(FightingMatch replay)
            {
                var contact = replay.Step(new(7, InputBits.None, InputBits.None));
                var outcome = replay.Step(new(8, InputBits.None, InputBits.None));
                if (outcome.Player2.Life != life || contact.Contacts.Count != (life == 130 ? 0 : 1))
                    throw new InvalidOperationException($"GetHitVarSet {redirect} / {value}: expected life {life}, got {outcome.Player2.Life}.");
            }
        }
        Console.WriteLine("PASS GetHitVarSet rewrites raw chain memory before contact and preserves it in rollback");
    }
}
