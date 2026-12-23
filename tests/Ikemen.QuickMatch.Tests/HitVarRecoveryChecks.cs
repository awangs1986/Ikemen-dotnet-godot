using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitVarRecoveryChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hitvar-recovery.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitvar-recovery.cns"));
        File.WriteAllText(Path.Combine(folder, "hitvar-recovery.cns"), """
            [Statedef -3]
            [State -3, enter a deterministic hit reaction]
            type = ChangeState
            trigger1 = StateNo = 0 && RoundState = 2 && GameTime = 10
            value = 1803

            [Statedef 1803]
            type = S
            movetype = H
            physics = N
            anim = 0
            ctrl = 0

            [State 1803, self write in reverse listing order]
            type = GetHitVarSet
            trigger1 = Time = 1 && TeamSide = 1
            fallcount = GetHitVar(fall.recovertime) + 3
            fall.recovertime = GetHitVar(fall) + GetHitVar(fall.recover)
            fall.recover = GetHitVar(fall)
            fall = (GetHitVar(fallcount) - 2) * 0.25

            [State 1803, redirect changes only the enemy but operands read the caller]
            type = GetHitVarSet
            trigger1 = Time = 1 && TeamSide = 1
            redirectid = EnemyNear, ID
            fallcount = -GetHitVar(fallcount)
            fall.recovertime = GetHitVar(fall.recovertime)
            fall.recover = 1
            fall = 0.75

            [State 1803, invalid redirect leaves operands unevaluated]
            type = GetHitVarSet
            trigger1 = Time = 1 && TeamSide = 1
            redirectid = 98762
            fall = (Var(24) := 1)
            fallcount = (Var(25) := 1)
            fall.recovertime = (Var(26) := 1)

            [State 1803, explicitly clear enemy's count and lower threshold without starting the fall clock]
            type = GetHitVarSet
            trigger1 = Time = 3 && TeamSide = 2
            fallcount = 0
            fall.recovertime = -1

            [State 1803, report script-visible pre-transition values]
            type = DisplayToClipboard
            trigger1 = Time >= 1
            text = "%d %d %d %d %d"
            params = GetHitVar(fall), GetHitVar(fallcount), GetHitVar(fall.recovertime), CanRecover, Var(24) + Var(25) + Var(26)

            [State 1803, let CanRecover gate a real state transition]
            type = ChangeState
            trigger1 = Time >= 1 && CanRecover
            value = 1804

            [Statedef 1804]
            type = S
            movetype = I
            physics = N
            anim = 0
            ctrl = 1

            [State 1804, idle can read threshold but flag and count are reset]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%d %d %d %d %d"
            params = GetHitVar(fall), GetHitVar(fallcount), GetHitVar(fall.recovertime), CanRecover, Var(24) + Var(25) + Var(26)
            """);

        var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 1).Start(784);
        for (int i = 0; i < 7; i++) match.Step(new(i, InputBits.None, InputBits.None));
        Check(match, 7, 1803, "1 5 2 0 0", 1803, "0 -5 2 0 0");
        var restored = match.CaptureSnapshot().Restore();
        foreach (var replay in new[] { match, restored })
        {
            Check(replay, 8, 1803, "1 5 2 0 0", 1803, "0 -5 2 0 0");
            Check(replay, 9, 1804, "1 5 2 1 0", 1804, "0 0 -1 1 0");
            Check(replay, 10, 1804, "0 0 2 1 0", 1804, "0 0 -1 1 0");
        }

        static void Check(FightingMatch replay, int frame, int firstState, string firstLine, int secondState, string secondLine)
        {
            var actual = replay.Step(new(frame, InputBits.None, InputBits.None));
            if (actual.Player1.State != firstState || actual.Player2.State != secondState ||
                actual.Player1.DebugClipboard is not [var p1] || p1 != firstLine ||
                actual.Player2.DebugClipboard is not [var p2] || p2 != secondLine)
                throw new InvalidOperationException($"GetHitVarSet recovery frame {frame}: expected P1 {firstState}/{firstLine}, P2 {secondState}/{secondLine}; " +
                    $"got P1 {actual.Player1.State}/{string.Join(", ", actual.Player1.DebugClipboard ?? [])}, " +
                    $"P2 {actual.Player2.State}/{string.Join(", ", actual.Player2.DebugClipboard ?? [])}.");
        }

        Console.WriteLine("PASS GetHitVarSet fall flag, signed count and recovery threshold affect CanRecover transitions and survive snapshot replay");
    }
}
