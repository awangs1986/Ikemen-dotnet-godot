using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class RedirectedStateTransitionChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/redirect-state.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = redirect-state.zss"));
        foreach (var (kind, slot, valid, stops) in new[]
                 {
                     ("ChangeState", 1, true, false), ("ChangeState", 2, true, false),
                     ("SelfState", 1, true, true), ("SelfState", 1, false, false)
                 })
        {
            string redirect = valid ? "(P2, ID)" : "(Var(41) := 9009)";
            string continuation = stops ? "continue: 0;" : "";
            File.WriteAllText(Path.Combine(folder, "redirect-state.zss"), $$"""
                [Statedef -3]
                if RoundState = 2 {
                    if InputTime(x) = 1 { ChangeState { value: 1820; } }
                    if TeamSide = {{slot}} && InputTime(w) = 1 {
                        ChangeAnim { value: 11; }
                        Var(40) := 1;
                        {{kind}} { redirectid: {{redirect}}; value: 1821 + ((Var(42) := Anim) != 11); anim: 5; ctrl: 0; {{continuation}} }
                        Var(40) := 13;
                        Var(43) := (P2, Anim);
                    }
                    if TeamSide = {{slot}} && InputTime(y) = 1 {
                        LifeSet { value: 50 + (Var(40) = {{(stops ? 1 : 13)}}) +
                            2 * (Var(41) = {{(valid ? 0 : 9009)}}) + 4 * (Var(42) = {{(valid ? 11 : 0)}}) +
                            8 * (Var(43) = {{(valid && !stops ? 5 : 0)}}); }
                    }
                }
                [Statedef 1820; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
                [Statedef 1821; type: S; movetype: I; physics: N; anim: 20; ctrl: 0;]
                """);
            var original = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            Step(original);
            Step(original);
            Step(original, InputBits.X, InputBits.X);
            Step(original);
            var snapshot = original.CaptureSnapshot();
            foreach (var match in new[] { original, snapshot.Restore() })
            {
                var requested = slot == 1 ? Step(match, InputBits.W) : Step(match, second: InputBits.W);
                var caller = slot == 1 ? requested.Player1 : requested.Player2;
                var target = slot == 1 ? requested.Player2 : requested.Player1;
                if (caller is not { State: 1820, Action: 11 } || target.State != (valid ? 1821 : 1820) ||
                    target.Action != (valid ? slot == 1 ? 20 : 5 : 0))
                    throw new InvalidOperationException($"{kind}, caller slot {slot}: changed the wrong fighter or ran entry at the wrong time.");
                var entered = Step(match);
                target = slot == 1 ? entered.Player2 : entered.Player1;
                if (target.Action != (valid ? 20 : 0))
                    throw new InvalidOperationException($"{kind}: queued target did not enter on its own action turn.");
                var checkedFrame = slot == 1 ? Step(match, InputBits.Y) : Step(match, second: InputBits.Y);
                caller = slot == 1 ? checkedFrame.Player1 : checkedFrame.Player2;
                if (caller.Life != 65)
                    throw new InvalidOperationException($"{kind}: caller evaluation or stopping semantics incorrect, life={caller.Life}.");
            }
        }
        Console.WriteLine("PASS redirected ChangeState and SelfState queue the other fighter and only stop the caller when authored");
    }

    private static CombatFrame Step(FightingMatch match, InputBits first = InputBits.None, InputBits second = InputBits.None) =>
        match.Step(new(match.NextFrame, first, second));
}
