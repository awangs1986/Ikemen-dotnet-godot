using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HelperStateSlotChecks
{
    internal static void Run(string game, string fighter)
    {
        const string actor = "chars/hit-confirm/helper-state-slot.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = helper-state-slot.zss"));
        // Both players load the identical program. An external owner is still
        // foreign even when the StateDef itself has exactly the same bytes.
        File.WriteAllText(Path.Combine(folder, "helper-state-slot.zss"), """
            [Statedef -4]
            if !IsHelper && PlayerNo = 1 && RoundState = 2 {
                if InputTime(w) = 1 {
                    Helper { id: 4201; stateno: 9420; }
                    Helper { id: 4202; stateno: 9420; }
                } else if NumHelper(4201) {
                    Var(46) := Var(46) + 1;
                    if Var(46) = 1 { SelfState { redirectid: (Helper(4201), ID); readplayerid: ID; value: 9421; } }
                    if Var(46) = 2 || Var(46) = 4 { ChangeState { redirectid: (Helper(4201), ID); value: 9422; } }
                    if Var(46) = 3 { SelfState { redirectid: (Helper(4201), ID); readplayerid: (Player(2), ID); value: 9421; } }
                    if Var(46) = 5 { SelfState { redirectid: (Helper(4201), ID); readplayerid: (Helper(4202), ID); value: 9421; } }
                    if Var(46) = 6 { SelfState { redirectid: (Helper(4201), ID); readplayerid: 98761; value: 9422; } }
                    if Var(46) = 7 { SelfState { redirectid: (Helper(4201), ID); value: 9421; } }
                    if (Helper(4201), InCustomState) { Var(47) := 722; } else { Var(47) := 711; }
                    DisplayToClipboard {
                        text: "%d:%d:%d:%d:%d:%d";
                        params: Var(46), (Helper(4201), PlayerNo), (Helper(4201), StateOwner, PlayerNo),
                            (Helper(4201), StateNo), (Helper(4201), InCustomState), Var(47);
                    }
                }
            }
            [Statedef 9420; type: S; movetype: I; physics: N; ctrl: 0;]
            [Statedef 9421; type: S; movetype: I; physics: N; ctrl: 0;]
            [Statedef 9422; type: S; movetype: I; physics: N; ctrl: 0;]
            """);
        var initial = MatchDefinition.Load(game, actor, actor, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
        for (int i = 0; i < 8; i++) initial.Step(new(i, InputBits.None, InputBits.None));
        initial.Step(new(initial.NextFrame, InputBits.W, InputBits.None));
        foreach (var match in new[] { initial, initial.CaptureSnapshot().Restore() })
        {
            foreach (string expected in new[]
            {
                "1:1:1:9421:0:711", "2:1:1:9422:0:711",
                "3:1:2:9421:1:722", "4:1:2:9422:1:722",
                "5:1:1:9421:0:711", "6:1:1:9422:0:711", "7:1:1:9421:0:711"
            })
            {
                var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                string? actual = frame.Player1.DebugClipboard?.SingleOrDefault();
                if (actual != expected)
                    throw new InvalidOperationException($"InCustomState: expected {expected}, got {actual}.");
            }
        }
        Console.WriteLine("PASS InCustomState distinguishes physical author slots across helper, root, sibling, missing and external reads");
    }
}
