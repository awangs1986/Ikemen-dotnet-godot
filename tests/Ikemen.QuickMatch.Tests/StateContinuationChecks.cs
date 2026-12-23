using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class StateContinuationChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/state-continuation.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = state-continuation.zss"));
        foreach (var (kind, negative, nested, continued, expected) in new[]
                 {
                     ("ChangeState", false, false, false, 12),
                     ("ChangeState", false, false, true, 123),
                     ("SelfState", false, false, true, 123),
                     ("SelfState", true, false, true, 132),
                     ("ChangeState", false, true, true, 12435)
                 })
        {
            string block = $$"""
                if InputTime(w) = 1 {
                    Var(40) := 1;
                    {{kind}} { value: 1821; anim: 5; continue: {{(continued ? "(Var(43) := 70 + Anim) = 70" : "0")}}; }
                    Var(40) := 10 * Var(40) + 3;
                    Var(41) := Anim;
                }
                """;
            string followup = nested ? "ChangeState { value: 1822; continue: 1; } Var(40) := 10 * Var(40) + 4;" : "";
            int expectedSuffixAction = continued ? (negative ? 5 : 20) : 0;
            int expectedFlagSideEffect = continued ? 70 : 0;
            File.WriteAllText(Path.Combine(folder, "state-continuation.zss"), $$"""
                [Statedef -3]
                if RoundState = 2 && TeamSide = 1 {
                    if InputTime(x) = 1 { ChangeState { value: 1820; } }
                    {{(negative ? block : "")}}
                    if InputTime(y) = 1 {
                        LifeSet { value: 50 + (Var(40) = {{expected}}) + 2 * (Var(41) = {{expectedSuffixAction}}) +
                            4 * (Var(42) = 20) + 8 * (Var(43) = {{expectedFlagSideEffect}}); }
                    }
                }
                [Statedef 1820; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
                {{(negative ? "" : block)}}
                [Statedef 1821; type: S; movetype: I; physics: N; anim: 20; ctrl: 0;]
                if Time = 0 {
                    Var(40) := 10 * Var(40) + 2;
                    Var(42) := Anim;
                    {{followup}}
                }
                [Statedef 1822; type: S; movetype: I; physics: N; anim: 11; ctrl: 0;]
                if Time = 0 { Var(40) := 10 * Var(40) + 5; }
                """);
            var initial = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            Step(initial, InputBits.None);
            Step(initial, InputBits.None);
            Step(initial, InputBits.X);
            Step(initial, InputBits.None);
            var snapshot = initial.CaptureSnapshot();
            foreach (var match in new[] { initial, snapshot.Restore() })
            {
                var frame = Step(match, InputBits.W);
                if (frame.Player1.State != (nested ? 1822 : 1821) || frame.Player1.Action != (nested ? 11 : 20))
                    throw new InvalidOperationException($"{kind}: destination state/action not reached during the requested frame: {frame.Player1.State}/{frame.Player1.Action}.");
                Step(match, InputBits.None);
                frame = Step(match, InputBits.Y);
                if (frame.Player1.Life != 65)
                    throw new InvalidOperationException($"{kind}: same-frame continuation sequence, flag evaluation, or restored snapshot diverged: {frame.Player1.Life}.");
            }
        }
        Console.WriteLine("PASS local ChangeState and SelfState nest and continue old statements in native same-frame order");
    }

    private static CombatFrame Step(FightingMatch match, InputBits input) =>
        match.Step(new(match.NextFrame, input, InputBits.None));
}
