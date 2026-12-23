using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitFilterRedirectChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/filter-redirect.def";
        const string stage = "stages/filter-redirect.def";
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        var setup = new MatchSetup(probe, fighter, stage, "reference/fight.def", "reference/config.ini");
        string source = File.ReadAllText(Path.Combine(game, fighter));

        FightingMatch Load(string extension, string script)
        {
            string file = $"filter-redirect.{extension}";
            File.WriteAllText(Path.Combine(game, probe), source.Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {file}"));
            File.WriteAllText(Path.Combine(game, "chars/hit-confirm", file), script);
            return setup.Load(game).Start(783);
        }

        foreach (string verb in new[] { "HitBy", "NotHitBy" })
        {
            string attributes = verb == "HitBy" ? "A, SA" : "S, NA";
            foreach (string fields in new[] { $"attr: {attributes}; slot: 0;", $"value: {attributes};", $"value2: {attributes};" })
            {
                var match = Load("zss", $$"""
                    [StateDef -4]
                    if RoundState = 2 {
                        Var(54) := Var(54) + 1;
                        if Var(54) = 2 {
                            {{verb}} {
                                redirectid: (Player(2), ID) + (Var(50) := Var(50) + 1) - 1;
                                {{fields}}
                                time: (Var(52) := TeamSide + 1);
                            }
                            {{verb}} {
                                redirectid: 999999;
                                attr: A, SA;
                                slot: (Var(53) := 3);
                                time: (Var(53) := 4);
                            }
                        }
                        DisplayToClipboard { text: "%d:%d:%d:%d:%d:%d:%d"; params:
                            HitByAttr(S, NA), (Player(2), HitByAttr(S, NA)), (Player(2), HitByAttr(A, SA)),
                            Var(50), Var(52), Var(53), (Player(2), Var(52)); }
                    }
                    """);
                Check(Step(match), "1:1:1:0:0:0:0");
                Check(Step(match), "1:0:1:1:2:0:0");
                var snapshot = match.CaptureSnapshot();
                foreach (var branch in new[] { match, snapshot.Restore() })
                {
                    Check(Step(branch), "1:0:1:1:2:0:0");
                    Check(Step(branch), "1:1:1:1:2:0:0");
                }
            }

            // The same ordinary strike must land when the filter expires before impact,
            // and miss entirely while it remains on the receiver.
            foreach (int duration in new[] { 1, 9 })
            {
                var match = Load("cns", $"""
                    [Statedef -4]
                    [State -4, grant or deny]
                    type = {verb}
                    trigger1 = InputTime(m) = 1
                    redirectid = (Player(2), ID)
                    value = {attributes}
                    time = {duration}
                    """);
                int initial = Step(match).Player2.Life;
                Step(match, InputBits.M);
                var frame = Step(match, InputBits.A);
                bool contact = false;
                for (int i = 0; i < 7; i++)
                {
                    contact |= frame.Contacts.Any(hit => hit.Attacker == 1 && hit.Target == 2 && !hit.Guarded);
                    frame = Step(match);
                }
                if (contact != (duration == 1) || (frame.Player2.Life < initial) != (duration == 1))
                    throw new InvalidOperationException($"{verb} time={duration}: contact={contact}, life={frame.Player2.Life}/{initial}.");
            }

            foreach (bool ignore in new[] { false, true })
            {
                var match = Load("cns", $"""
                    [Statedef -4]
                    [State -4, write only while the attacker is stopped]
                    type = {verb}
                    trigger1 = HitPauseTime > 0
                    redirectid = (Player(2), ID)
                    attr = {attributes}
                    slot = 0
                    time = (Var(52) := 2)
                    {(ignore ? "ignorehitpause = 1" : "")}
                    [State -4, observe the caller regardless of stop]
                    type = DisplayToClipboard
                    trigger1 = 1
                    ignorehitpause = 1
                    text = "%d:%d"
                    params = Var(52), (Player(2), Var(52))
                    """);
                Step(match);
                var hit = Step(match, InputBits.A);
                for (int i = 0; i < 8 && hit.Contacts.Count == 0; i++) hit = Step(match);
                if (hit.Player1.HitPauseTime <= 0) throw new InvalidOperationException($"{verb} did not enter hitpause.");
                Check(Step(match), ignore ? "2:0" : "0:0");
            }
        }
        Console.WriteLine("PASS redirected HitBy/NotHitBy preserve caller evaluation, contact gating, hitpause, snapshot and expiry");
    }

    private static CombatFrame Step(FightingMatch match, InputBits buttons = default) =>
        match.Step(new(match.NextFrame, buttons, default));

    private static void Check(CombatFrame frame, string expected)
    {
        if (frame.Player1.DebugClipboard is not [var actual] || actual != expected)
            throw new InvalidOperationException($"Hit filter GT={frame.ScriptGameTime}: expected {expected}, " +
                $"got {string.Join(',', frame.Player1.DebugClipboard ?? [])}.");
    }
}
