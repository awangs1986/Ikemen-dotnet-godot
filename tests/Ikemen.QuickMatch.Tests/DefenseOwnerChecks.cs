using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class DefenseOwnerChecks
{
    internal static void Run(string game, string fighter)
    {
        const string actor = "chars/hit-confirm/defense-owner.def";
        const string donor = "chars/hit-confirm/defense-donor.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter));
        string Profile(string script, bool modern) => definition
            .Replace("[Info]", modern ? "[Info]\nikemenversion = 1.0" : "[Info]")
            .Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {script}");

        foreach (bool modern in new[] { false, true })
        {
            File.WriteAllText(Path.Combine(game, actor), Profile("defense-owner.zss", modern));
            File.WriteAllText(Path.Combine(game, donor), Profile("defense-donor.zss", !modern));
            // Idle P1 stays at 1 if the default is delayed. Disabling the delay
            // separately reveals whether the implicit multiplier was reciprocal.
            string own = modern ? "2.00" : "1.00";
            string other = modern ? "1.00" : "2.00";
            foreach (var (name, options, expected) in new[]
            {
                ("continued", "", $"{own}:1.00"),
                ("immediate", "onhit: 0;", modern ? "2.00:1.00" : "0.50:1.00"),
                ("explicit", "multype: 0; onhit: 0;", "0.50:1.00"),
                ("redirect", "redirectid: (P2, ID);", $"1.00:{own}"),
                ("missing", "redirectid: 98761;", "1.00:1.00"),
                ("borrowed", "", $"{other}:1.00"),
                ("negative", "", $"{own}:1.00")
            })
            {
                bool returnsHome = name is not ("borrowed" or "negative");
                string apply = "DefenceMulSet { value: (Var(43) := Var(43) + 2); " + options + " }";
                File.WriteAllText(Path.Combine(folder, "defense-owner.zss"), $$"""
                    [Statedef -4]
                    if RoundState = 2 && InputTime(w) = 1 {
                        SelfState { value: 4880; readplayerid: (P2, ID); }
                    }
                    {{(name == "negative" ? "if StateNo = 4880 && Time = 1 { " + apply + " }" : "")}}
                    [Statedef +1]
                    if StateNo = 4880 || StateNo = 4881 {
                        DisplayToClipboard {
                            text: "%d:%d:%d:%.2f:%.2f";
                            params: StateNo, Var(45), Var(43), DefenceMul, (P2, DefenceMul);
                        }
                    }
                    [Statedef 4881; type: S; movetype: I; physics: N; ctrl: 0;]
                    """);
                File.WriteAllText(Path.Combine(folder, "defense-donor.zss"), $$"""
                    [Statedef 4880; type: S; movetype: I; physics: N; ctrl: 0;]
                    if Time = 0 { Var(45) := 717; }
                    {{(name == "negative" ? "" : "if Time = 1 { " +
                        (returnsHome ? "SelfState { value: 4881; continue: 1; } " : "") + apply + " }")}}
                    """);
                var initial = MatchDefinition.Load(game, actor, donor, "stages/robot-duel.def",
                    "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
                for (int i = 0; i < 8; i++) initial.Step(new(i, InputBits.None, InputBits.None));
                var entry = initial.Step(new(initial.NextFrame, InputBits.W, InputBits.None));
                Check(entry, "4880:717:0:1.00:1.00");
                string prefix = $"{(returnsHome ? 4881 : 4880)}:717:{(name == "missing" ? 0 : 2)}:";
                foreach (var match in new[] { initial, initial.CaptureSnapshot().Restore() })
                {
                    // Char.update commits final defense only after +1 has read it.
                    Check(match.Step(new(match.NextFrame, InputBits.None, InputBits.None)), prefix + "1.00:1.00");
                    Check(match.Step(new(match.NextFrame, InputBits.None, InputBits.None)), prefix + expected);
                }

                void Check(CombatFrame frame, string wanted)
                {
                    string? actual = frame.Player1.DebugClipboard?.SingleOrDefault();
                    if (actual != wanted)
                        throw new InvalidOperationException($"DefenceMulSet {name}, modern={modern}: expected {wanted}, got {actual}.");
                }
            }
        }
        Console.WriteLine("PASS DefenceMulSet uses live positive owner and own negative version across inline return, redirect and restore");
    }
}
