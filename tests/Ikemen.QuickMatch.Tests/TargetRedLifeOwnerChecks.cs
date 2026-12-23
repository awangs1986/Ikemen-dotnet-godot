using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class TargetRedLifeOwnerChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/target-red-actor.def";
        const string donor = "chars/hit-confirm/target-red-donor.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));
        string Profile(string script, bool modern) => definition
            .Replace("[Info]", modern ? "[Info]\nikemenversion = 1.0" : "[Info]")
            .Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {script}");

        File.WriteAllText(Path.Combine(folder, "target-red-actor.zss"), """
            [Statedef -4]
            if RoundState = 2 && InputTime(w) = 1 {
                DefenceMulSet { value: 2; multype: 1; onhit: 0; }
                DefenceMulSet { redirectid: (Player(2), ID); value: 2; multype: 1; onhit: 0; }
                LifeSet { value: 50; }
                RedLifeSet { value: 70; }
                LifeSet { redirectid: (Player(2), ID); value: 60; }
                RedLifeSet { redirectid: (Player(2), ID); value: 80; }
                SelfState { value: 4880; readplayerid: (Player(2), ID); }
            }
            if StateNo = 4880 && Time = 1 {
                TargetAdd { playerid: (Player(2), ID); }
                TargetRedLifeAdd { value: 20; }
                Var(40) := (Player(2), RedLife);
                RedLifeSet { redirectid: (Player(2), ID); value: 80; }
                TargetDrop { keepone: 0; }
            }
            [Statedef +1]
            if StateNo = 4880 || StateNo = 4881 {
                DisplayToClipboard {
                    text: "%d:%d:%d:%d:%d:%d:%d";
                    params: StateNo, Var(40), Var(41), Var(42), Var(43), Var(44), Var(45);
                }
            }
            [Statedef 4881; type: S; movetype: I; physics: N; ctrl: 0;]
            """);

        foreach (bool modern in new[] { false, true })
        foreach (bool returnsHome in new[] { false, true })
        {
            File.WriteAllText(Path.Combine(game, actor), Profile("target-red-actor.zss", modern));
            File.WriteAllText(Path.Combine(game, donor), Profile("target-red-donor.zss", !modern));
            // A redirect changes the target list to traverse, never the caller.
            File.WriteAllText(Path.Combine(folder, "target-red-donor.zss"), $$"""
                [Statedef 4880; type: S; movetype: I; physics: N; ctrl: 0;]
                if Time = 1 {
                    {{(returnsHome ? "SelfState { value: 4881; continue: 1; }" : "")}}
                    TargetAdd { playerid: (Player(2), ID); }
                    TargetAdd { redirectid: (Player(2), ID); playerid: ID; }
                    Var(41) := NumTarget * 10 + (Player(2), NumTarget);
                    TargetRedLifeAdd { value: 20; absolute: 0; }
                    Var(42) := (Player(2), RedLife);
                    TargetRedLifeAdd { redirectid: (Player(2), ID); value: 20; absolute: 0; }
                    Var(43) := RedLife;
                    RedLifeSet { redirectid: (Player(2), ID); value: 80; }
                    TargetRedLifeAdd { value: 20; absolute: 1; }
                    Var(44) := (Player(2), RedLife);
                    TargetRedLifeAdd { value: -16; absolute: 0; }
                    Var(45) := (Player(2), RedLife);
                }
                """);
            var initial = (setup with { Player1 = actor, Player2 = donor, RedLife = true, MatchWins = 1 }).Load(game).Start(783);
            for (int i = 0; i < 8; i++) initial.Step(new(i, InputBits.None, InputBits.None));
            var entry = initial.Step(new(initial.NextFrame, InputBits.W, InputBits.None));
            if (entry.Player1.State != 4880) throw new InvalidOperationException("P1 never borrowed #4880.");
            int add = (returnsHome ? modern : !modern) ? 10 : 20;
            string expected = $"{(returnsHome ? 4881 : 4880)}:{(modern ? 90 : 100)}:11:{80 + add}:{70 + add}:100:92";
            foreach (var match in new[] { initial, initial.CaptureSnapshot().Restore() })
            {
                var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                string? actual = frame.Player1.DebugClipboard?.SingleOrDefault();
                if (actual != expected)
                    throw new InvalidOperationException($"TargetRedLifeAdd modern={modern}, return={returnsHome}: expected {expected}, got {actual}.");
            }
        }
        Console.WriteLine("PASS TargetRedLifeAdd checks the live caller in negative, borrowed, continued and redirected paths");
    }
}
