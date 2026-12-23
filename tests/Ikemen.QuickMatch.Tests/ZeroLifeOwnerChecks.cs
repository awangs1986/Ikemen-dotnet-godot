using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ZeroLifeOwnerChecks
{
    internal static void Run(string game, string fighter)
    {
        const string actor = "chars/hit-confirm/zero-life-actor.def";
        const string donor = "chars/hit-confirm/zero-life-donor.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter));
        string Profile(string script, bool modern) => definition
            .Replace("[Info]", modern ? "[Info]\nikemenversion = 1.0" : "[Info]")
            .Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {script}");

        File.WriteAllText(Path.Combine(folder, "zero-life-actor.zss"), """
            [Statedef -4]
            if RoundState = 2 && InputTime(w) = 1 {
                LifeSet { value: 50; }
                LifeSet { redirectid: (P2, ID); value: 60; }
                SelfState { value: 4880; readplayerid: (P2, ID); }
            }
            if StateNo = 4880 && Time = 1 {
                LifeSet { value: 0; }
                LifeAdd { value: -7; absolute: 1; kill: 0; }
                Var(41) := Life;
                LifeSet { value: 50; }
            }
            [Statedef +1]
            if StateNo = 4880 || StateNo = 4881 {
                DisplayToClipboard {
                    text: "%d:%d:%d:%d:%d:%d:%d:%d:%d";
                    params: StateNo, Var(41), Var(43), Var(44), Var(46), Var(47), Var(49), Life, (P2, Life);
                }
            }
            [Statedef 4881; type: S; movetype: I; physics: N; ctrl: 0;]
            """);
        foreach (bool modern in new[] { false, true })
        foreach (bool returnsHome in new[] { false, true })
        {
            File.WriteAllText(Path.Combine(game, actor), Profile("zero-life-actor.zss", modern));
            File.WriteAllText(Path.Combine(game, donor), Profile("zero-life-donor.zss", !modern));
            // Recover before the KO check. The three zero-HP samples belong to the
            // actor in -4, the current positive state and the redirected P2 respectively.
            File.WriteAllText(Path.Combine(folder, "zero-life-donor.zss"), $$"""
                [Statedef 4880; type: S; movetype: I; physics: N; ctrl: 0;]
                if Time = 1 {
                    {{(returnsHome ? "SelfState { value: 4881; continue: 1; }" : "")}}
                    LifeSet { value: 0; }
                    Var(43) := Life;
                    LifeAdd { value: -7; absolute: 1; kill: 0; }
                    Var(44) := Life;
                    LifeSet { value: 0; }
                    LifeAdd { value: -7; absolute: 1; kill: 1; }
                    Var(46) := Life;
                    LifeSet { value: 5; }
                    LifeAdd { value: -7; absolute: 1; kill: 0; }
                    Var(47) := Life;
                    LifeSet { value: 50; }
                    LifeSet { redirectid: (P2, ID); value: 0; }
                    LifeAdd { redirectid: (P2, ID); value: -7; absolute: 1; kill: 0; }
                    Var(49) := (P2, Life);
                    LifeSet { redirectid: (P2, ID); value: 60; }
                }
                """);
            var initial = MatchDefinition.Load(game, actor, donor, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            for (int i = 0; i < 8; i++) initial.Step(new(i, InputBits.None, InputBits.None));
            Check(initial.Step(new(initial.NextFrame, InputBits.W, InputBits.None)), "4880:0:0:0:0:0:0:50:60");
            int own = modern ? 0 : 1;
            int other = 1 - own;
            string expected = $"{(returnsHome ? 4881 : 4880)}:{own}:0:{(returnsHome ? own : other)}:0:1:{other}:50:60";
            foreach (var match in new[] { initial, initial.CaptureSnapshot().Restore() })
                Check(match.Step(new(match.NextFrame, InputBits.None, InputBits.None)), expected);

            void Check(CombatFrame frame, string wanted)
            {
                string? actual = frame.Player1.DebugClipboard?.SingleOrDefault();
                if (actual != wanted)
                    throw new InvalidOperationException($"Zero-life receiver modern={modern}, return={returnsHome}: expected {wanted}, got {actual}.");
            }
        }
        Console.WriteLine("PASS nonlethal LifeAdd at zero HP follows the live recipient across state changes and restore");
    }
}
