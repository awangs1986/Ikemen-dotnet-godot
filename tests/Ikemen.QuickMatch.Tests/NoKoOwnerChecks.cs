using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class NoKoOwnerChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/noko-actor.def";
        const string donor = "chars/hit-confirm/noko-donor.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));
        string Profile(string script, bool modern) => definition
            .Replace("[Info]", modern ? "[Info]\nikemenversion = 1.0" : "[Info]")
            .Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {script}");

        File.WriteAllText(Path.Combine(folder, "noko-actor.zss"), """
            [Statedef -4]
            if RoundState = 2 && InputTime(w) = 1 {
                SelfState { value: 4880; readplayerid: (Player(2), ID); }
            }
            if StateNo = 4880 && Time = 1 {
                AssertSpecial { flag: NoKO; }
                Var(41) := 100 * IsAsserted(NoKO) + IsAsserted(GlobalNoKO);
                AssertSpecial { flag: NoKO; enabled: 0; }
            }
            [Statedef +1]
            if StateNo = 4880 || StateNo = 4881 {
                DisplayToClipboard {
                    text: "%d:%d:%d:%d:%d:%d:%d";
                    params: StateNo, Var(41), Var(42), Var(43), Var(44), Var(45), Var(46);
                }
            }
            [Statedef 4881; type: S; movetype: I; physics: N; ctrl: 0;]
            """);
        foreach (bool modern in new[] { false, true })
        foreach (bool returnsHome in new[] { false, true })
        {
            File.WriteAllText(Path.Combine(game, actor), Profile("noko-actor.zss", modern));
            File.WriteAllText(Path.Combine(game, donor), Profile("noko-donor.zss", !modern));
            // NoWalk must remain local to P2 even when NoKO is global. Clear
            // both before a final redirect that has a real same-tick KO outcome.
            File.WriteAllText(Path.Combine(folder, "noko-donor.zss"), $$"""
                [Statedef 4880; type: S; movetype: I; physics: N; ctrl: 0;]
                if Time = 1 {
                    {{(returnsHome ? "SelfState { value: 4881; continue: 1; }" : "")}}
                    AssertSpecial { redirectid: 98761; flag: NoKO; enabled: (Var(42) := Var(42) + 1); }
                    AssertSpecial { redirectid: (Player(2), ID); flag: NoKO; flag2: NoWalk; }
                    Var(43) := 100 * IsAsserted(NoKO) + 10 * (Player(2), IsAsserted(NoKO)) + IsAsserted(GlobalNoKO);
                    Var(44) := 10 * IsAsserted(NoWalk) + (Player(2), IsAsserted(NoWalk));
                    AssertSpecial { redirectid: (Player(2), ID); flag: NoKO; flag2: NoWalk; enabled: 0; }
                    Var(45) := (Player(2), IsAsserted(NoKO)) + IsAsserted(GlobalNoKO) + (Player(2), IsAsserted(NoWalk));
                    AssertSpecial { flag: GlobalNoKO; }
                    Var(46) := IsAsserted(GlobalNoKO);
                    AssertSpecial { flag: GlobalNoKO; enabled: 0; }
                    AssertSpecial { redirectid: (Player(2), ID); flag: NoKO; }
                    LifeSet { value: 0; }
                }
                """);
            var initial = (setup with { Player1 = actor, Player2 = donor, MatchWins = 1 }).Load(game).Start(783);
            for (int i = 0; i < 8; i++) initial.Step(new(i, InputBits.None, InputBits.None));
            var entry = initial.Step(new(initial.NextFrame, InputBits.W, InputBits.None));
            if (entry.Player1.State != 4880) throw new InvalidOperationException("P1 never borrowed #4880.");
            bool global = returnsHome ? !modern : modern;
            string expected = $"{(returnsHome ? 4881 : 4880)}:{(modern ? 100 : 1)}:0:{(global ? 1 : 10)}:1:0:1";
            foreach (var match in new[] { initial, initial.CaptureSnapshot().Restore() })
            {
                var player = match.Step(new(match.NextFrame, InputBits.None, InputBits.None)).Player1;
                string? actual = player.DebugClipboard?.SingleOrDefault();
                if (actual != expected || player.Life != 0 || player.Recovery.Alive != global)
                    throw new InvalidOperationException($"NoKO modern={modern}, return={returnsHome}: expected {expected}, alive {global}; got {actual}, life {player.Life}, alive {player.Recovery.Alive}.");
            }
        }
        Console.WriteLine("PASS NoKO scope follows the live caller without promoting unrelated redirected flags");
    }
}
