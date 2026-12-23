using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HelperPauseSlotChecks
{
    internal static void Run(string game, string fighter)
    {
        const string actor = "chars/hit-confirm/helper-pause-slot.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = helper-pause-slot.zss"));
        foreach (bool isSuper in new[] { false, true })
        {
            string kind = isSuper ? "SuperPause" : "Pause";
            string controls = isSuper ? "darken: 0; anim: -1; p2defmul: 1; unhittable: 0;" : "";
            File.WriteAllText(Path.Combine(folder, "helper-pause-slot.zss"), $$"""
                [Statedef -4]
                if !IsHelper && PlayerNo = 1 && RoundState = 2 {
                    if InputTime(w) = 1 {
                        Helper { id: 4201; stateno: 9420; }
                        Helper { id: 4202; stateno: 9420; }
                    } else if NumHelper(4201) {
                        Var(46) := Var(46) + 1;
                        if Var(46) = 1 { SelfState { redirectid: (Helper(4201), ID); readplayerid: ID; value: 9421; } }
                        if Var(46) = 11 { SelfState { redirectid: (Helper(4201), ID); readplayerid: (Helper(4202), ID); value: 9421; } }
                        if Var(46) = 21 { SelfState { redirectid: (Helper(4201), ID); readplayerid: (Player(2), ID); value: 9421; } }
                        if Var(46) = 31 || Var(46) = 41 { SelfState { redirectid: (Helper(4201), ID); value: 9421; } }
                        if Var(46) = 1 || Var(46) = 11 || Var(46) = 21 || Var(46) = 31 {
                            {{kind}} { redirectid: (Player(2), ID); time: 8; movetime: 0; {{controls}} }
                        }
                        if Var(46) = 41 {
                            {{kind}} { time: 8; movetime: 0; {{controls}} }
                        }
                        if Var(46) = 1 || Var(46) = 11 || Var(46) = 21 || Var(46) = 31 || Var(46) = 41 {
                            {{kind}} { redirectid: (Helper(4201), ID); time: 3; movetime: 0; {{controls}} }
                        }
                        DisplayToClipboard {
                            text: "%d:%d:%d:%d";
                            params: Var(46), (Helper(4201), StateOwner, PlayerNo), GameVar(pausetime), GameVar(superpausetime);
                        }
                    }
                }
                [Statedef 9420; type: S; movetype: I; physics: N; ctrl: 0;]
                [Statedef 9421; type: S; movetype: I; physics: N; ctrl: 0;]
                """);
            var initial = MatchDefinition.Load(game, actor, actor, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            for (int i = 0; i < 8; i++) initial.Step(new(i, InputBits.None, InputBits.None));
            initial.Step(new(initial.NextFrame, InputBits.W, InputBits.None));
            Check(initial.Step(new(initial.NextFrame, InputBits.None, InputBits.None)), 0);
            // Fork after the competing requests but before the timer takes effect.
            foreach (var match in new[] { initial, initial.CaptureSnapshot().Restore() })
                for (int sample = 1; sample < 50; sample++)
                    Check(match.Step(new(match.NextFrame, InputBits.None, InputBits.None)), sample);

            void Check(CombatFrame frame, int sample)
            {
                int phase = sample / 10, offset = sample % 10;
                // Only the P2-authored state or P1 replacing its own request
                // permits the shorter timer. Root and sibling are both local.
                int peak = phase is 2 or 4 ? 3 : 8;
                int remaining = offset == 0 ? 0 : Math.Max(0, peak + 1 - offset);
                string expected = $"{sample + 1}:{(phase == 2 ? 2 : 1)}:{(isSuper ? 0 : remaining)}:{(isSuper ? remaining : 0)}";
                string? actual = frame.Player1.DebugClipboard?.SingleOrDefault();
                if (actual != expected)
                    throw new InvalidOperationException($"{kind} helper competition: expected {expected}, got {actual}.");
            }
        }
        Console.WriteLine("PASS Pause and SuperPause use the receiving helper's physical state owner for competing requests");
    }
}
