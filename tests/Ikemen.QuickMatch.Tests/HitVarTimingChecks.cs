using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitVarTimingChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hitvar-timing.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitvar-timing.cns"));
        File.WriteAllText(Path.Combine(folder, "hitvar-timing.cns"), """
            [Statedef -3]
            [State -3, stay in a hit reaction so the stored variables are not reset by idle recovery]
            type = ChangeState
            trigger1 = StateNo = 0 && RoundState = 2 && GameTime = 10
            value = 1802

            [Statedef 1802]
            type = S
            movetype = H
            physics = N
            anim = 0
            ctrl = 0

            [State 1802, self write deliberately listed opposite to compiler order]
            type = GetHitVarSet
            trigger1 = Time = 1 && TeamSide = 1
            slidetime = GetHitVar(ctrltime) + Var(23)
            damage = (Var(23) := GetHitVar(ctrltime)) * 0
            ctrltime = GetHitVar(chainid) + 2
            chainid = 5

            [State 1802, redirected write reads caller and the already updated enemy]
            type = GetHitVarSet
            trigger1 = Time = 1 && TeamSide = 1
            redirectid = EnemyNear, ID
            ctrltime = GetHitVar(ctrltime) + 1
            slidetime = GetHitVar(slidetime) + (EnemyNear, GetHitVar(ctrltime))

            [State 1802, invalid target skips both operands]
            type = GetHitVarSet
            trigger1 = Time = 1 && TeamSide = 1
            redirectid = 98761
            ctrltime = (Var(24) := 1)
            slidetime = (Var(25) := 1)

            [State 1802, signed control time and explicit zero slide time]
            type = GetHitVarSet
            trigger1 = Time = 4 && TeamSide = 1
            redirectid = EnemyNear, ID
            ctrltime = -3
            slidetime = 0

            [State 1802, read script-visible timing]
            type = DisplayToClipboard
            trigger1 = Time >= 1 && TeamSide = 1
            text = "%d %d %d %d %d %d"
            params = GetHitVar(ctrltime), GetHitVar(slidetime), EnemyNear, GetHitVar(ctrltime), EnemyNear, GetHitVar(slidetime), Var(24), Var(25)
            """);

        var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
        for (int i = 0; i < 7; i++) match.Step(new(i, InputBits.None, InputBits.None));
        Check(match, 7, "7 14 8 22 0 0");
        var restored = match.CaptureSnapshot().Restore();
        foreach (var replay in new[] { match, restored })
        {
            Check(replay, 8, "7 14 8 22 0 0");
            Check(replay, 9, "7 14 8 22 0 0");
            Check(replay, 10, "7 14 -3 0 0 0");
            Check(replay, 11, "7 14 -3 0 0 0");
        }

        static void Check(FightingMatch replay, int frame, string expected)
        {
            var actual = replay.Step(new(frame, InputBits.None, InputBits.None)).Player1.DebugClipboard;
            if (actual is not [var line] || line != expected)
                throw new InvalidOperationException($"GetHitVarSet timing at frame {frame}: expected {expected}; got {string.Join(", ", actual ?? [])}.");
        }

        Console.WriteLine("PASS GetHitVarSet writes signed timing in compiler order to self and redirect, skips invalid targets, and survives rollback without ticking down");
        CheckHitTime(game, fighter);
    }
    private static void CheckHitTime(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hitvar-hit-time.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitvar-hit-time.cns"));
        File.WriteAllText(Path.Combine(folder, "hitvar-hit-time.cns"), """
            [Statedef -3]
            [State -3, enter a normal hit reaction]
            type = ChangeState
            trigger1 = StateNo = 0 && RoundState = 2 && GameTime = 10
            value = 1803

            [Statedef 1803]
            type = S
            movetype = H
            physics = N
            anim = 0
            ctrl = 0

            [State 1803, hitcount writes hittime before hitshaketime before hittime]
            type = GetHitVarSet
            trigger1 = Time = 1 && TeamSide = 1
            hittime = GetHitVar(hitshaketime)
            hitshaketime = GetHitVar(hittime) - 3
            hitcount = 5

            [State 1803, write hitcount alone to the enemy using caller time]
            type = GetHitVarSet
            trigger1 = Time = 1 && TeamSide = 1
            redirectid = EnemyNear, ID
            hitcount = GetHitVar(hittime) + 1

            [State 1803, missing target suppresses both operands]
            type = GetHitVarSet
            trigger1 = Time = 1 && TeamSide = 1
            redirectid = 98761
            hitcount = (Var(24) := 1)
            hittime = (Var(25) := 1)

            [State 1803, write signed hittime to the enemy]
            type = GetHitVarSet
            trigger1 = Time = 5 && TeamSide = 1
            redirectid = EnemyNear, ID
            hittime = -7

            [State 1803, read timing]
            type = DisplayToClipboard
            trigger1 = Time >= 1
            text = "%d %d %d %d %d"
            params = GetHitVar(hittime), GetHitVar(hitshaketime), HitOver, Var(24), Var(25)
            """);

        var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
        for (int frame = 0; frame < 7; frame++) match.Step(new(frame, InputBits.None, InputBits.None));
        Check(match, 7, "2 2 0 0 0", "3 0 0 0 0");
        var restored = match.CaptureSnapshot().Restore();
        foreach (var replay in new[] { match, restored })
        {
            Check(replay, 8, "2 1 0 0 0", "2 0 0 0 0");
            Check(replay, 9, "1 0 0 0 0", "1 0 0 0 0");
            Check(replay, 10, "0 0 0 0 0", "0 0 0 0 0");
            Check(replay, 11, "-1 0 1 0 0", "-7 0 1 0 0");
            Check(replay, 12, "-1 0 1 0 0", "-7 0 1 0 0");
        }

        static void Check(FightingMatch replay, int frame, string expectedP1, string expectedP2)
        {
            var actual = replay.Step(new(frame, InputBits.None, InputBits.None));
            if (actual.Player1.DebugClipboard is not [var p1] || p1 != expectedP1
                || actual.Player2.DebugClipboard is not [var p2] || p2 != expectedP2)
                throw new InvalidOperationException($"GetHitVarSet hit time at frame {frame}: expected [{expectedP1}]/[{expectedP2}]; got [{string.Join(", ", actual.Player1.DebugClipboard ?? [])}]/[{string.Join(", ", actual.Player2.DebugClipboard ?? [])}].");
        }

        Console.WriteLine("PASS GetHitVarSet hitcount aliases hittime; hit shake gates countdown and HitOver, including after rollback");
    }

}
