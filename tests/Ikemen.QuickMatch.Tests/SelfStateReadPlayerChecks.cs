using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class SelfStateReadPlayerChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/selfstate-owner.def";
        const string opponent = "chars/hit-confirm/selfstate-opponent.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string template = File.ReadAllText(Path.Combine(game, fighter));
        CheckRequiredDestination(game, template);
        File.WriteAllText(Path.Combine(game, probe), template.Replace("st4 = round.cns", "st4 = round.cns\nst5 = selfstate-owner.zss"));
        File.WriteAllText(Path.Combine(game, opponent), template.Replace("st4 = round.cns", "st4 = round.cns\nst5 = selfstate-opponent.zss"));
        File.WriteAllText(Path.Combine(folder, "selfstate-opponent.zss"), """
            [Statedef -2]
            if RoundState = 2 && InputTime(x) = 1 { ChangeState { value: 1820; } }
            [Statedef 1820; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            [Statedef 1821; type: S; movetype: I; physics: N; anim: 11; ctrl: 0;]
            if Time = 0 { Var(47) := 222; }
            """);
        foreach (var (mode, read, redirected, regain, leftAction, rightAction, left, right, missing) in new[]
                 {
                     ("borrow", "readplayerid: (P2, ID);", false, false, 11, 0, 222, 0, 0),
                     ("missing", "readplayerid: (Var(41) := 9009);", false, false, 20, 0, 111, 0, 9009),
                     ("default", "", false, false, 20, 0, 111, 0, 0),
                     ("reclaim", "readplayerid: (P2, ID);", false, true, 11, 0, 111, 0, 0),
                     ("cross", "readplayerid: ID;", true, false, 0, 20, 0, 111, 0),
                     ("cross-default", "", true, false, 0, 11, 0, 222, 0)
                 })
        {
            string redirect = redirected ? "redirectid: (P2, ID);" : "";
            string reset = regain ? "if InputTime(y) = 1 { SelfState { value: 1821; } }" : "";
            File.WriteAllText(Path.Combine(folder, "selfstate-owner.zss"), $$"""
                [Statedef -2]
                if RoundState = 2 {
                    if InputTime(x) = 1 { ChangeState { value: 1820; } }
                    if InputTime(w) = 1 {
                        SelfState { {{redirect}} {{read}} value: 1821; continue: (Var(42) := 5) = 5; }
                        Var(44) := 77;
                    }
                    {{reset}}
                    if InputTime(z) = 1 {
                        LifeSet { value: 50 + (Var(47) = {{left}}) + 2 * ((P2, Var(47)) = {{right}}) +
                            4 * (Var(41) = {{missing}}) + 8 * (Var(42) = 5 && Var(44) = 77); }
                    }
                }
                [Statedef 1820; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
                [Statedef 1821; type: S; movetype: I; physics: N; anim: 20; ctrl: 0;]
                if Time = 0 { Var(47) := 111; }
                """);
            var match = MatchDefinition.Load(game, probe, opponent, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            Step(match);
            Step(match);
            Step(match, InputBits.X, InputBits.X);
            Step(match);
            var before = match.CaptureSnapshot().Restore();
            foreach (var run in new[] { match, before })
            {
                var entry = Step(run, InputBits.W);
                if (entry.Player1.Action != leftAction || entry.Player2.Action != rightAction)
                    throw new InvalidOperationException($"SelfState {mode}: wrong live definition/action {entry.Player1.Action}/{entry.Player2.Action}.");
                Step(run);
                Step(run, InputBits.Y);
                Step(run);
                var observed = Step(run, InputBits.Z);
                if (observed.Player1.Life != 65 || (regain && observed.Player1.Action != 20))
                    throw new InvalidOperationException($"SelfState {mode}: wrong destination body or continuation markers, life={observed.Player1.Life}.");
            }
        }
        Console.WriteLine("PASS SelfState readplayerid borrows real destination definitions and invalid IDs recover receiver ownership");
    }

    private static void CheckRequiredDestination(string game, string template)
    {
        // A disabled condition must not turn a malformed instruction into
        // an exception that only occurs after an authored script goes live.
        const string probe = "chars/hit-confirm/missing-selfstate.def";
        foreach (string extension in new[] { "cns", "zss" })
        {
            string file = "missing-selfstate." + extension;
            File.WriteAllText(Path.Combine(game, probe), template.Replace("st4 = round.cns",
                "st4 = round.cns\nst5 = " + file));
            string script = extension == "cns"
                ? "[Statedef -4]\n[State -4, malformed]\ntype = SelfState\ntrigger1 = GameTime = -901\nctrl = 1\n"
                : "[Statedef -4]\nif GameTime = -901 {\nSelfState { ctrl: 1; }\n}\n";
            File.WriteAllText(Path.Combine(game, "chars/hit-confirm", file), script);
            try
            {
                MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                    "reference/config.ini");
            }
            catch (StateCompileException e) when (
                e.Diagnostic is { State: -4, Controller: "selfstate", Field: "value" } &&
                e.Diagnostic.Source.EndsWith(file, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            throw new InvalidOperationException($"SelfState without a destination compiled in {extension}.");
        }
    }

    private static CombatFrame Step(FightingMatch match, InputBits first = InputBits.None, InputBits second = InputBits.None) =>
        match.Step(new(match.NextFrame, first, second));
}
