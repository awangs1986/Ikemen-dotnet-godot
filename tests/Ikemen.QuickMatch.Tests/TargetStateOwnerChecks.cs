using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class TargetStateOwnerChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string folder = "chars/hit-confirm";
        const string one = folder + "/target-owner-one.def";
        const string two = folder + "/target-owner-two.def";
        string definition = File.ReadAllText(Path.Combine(game, original.Player1));
        File.WriteAllText(Path.Combine(game, one), definition.Replace("st4 = round.cns",
            "st4 = round.cns\nst5 = target-owner-one.zss"));
        File.WriteAllText(Path.Combine(game, two), definition.Replace("st4 = round.cns",
            "st4 = round.cns\nst5 = target-owner-two.zss"));

        // P1 holds P2 as a target. Both banks define 4881, so a state-number
        // check alone would not notice that the wrong script actually ran.
        foreach (var (route, phase, borrowed, expected) in new[]
        {
            ("other", "-4", true, 722), ("other", "-2", true, 722),
            ("other", "-4", false, 711), ("missing", "-4", true, 0),
            ("own", "-4", true, 711), ("own", "-2", true, 711),
            ("own", "+1", true, 711), ("self", "-4", true, 711),
            ("ordinary", "4880", true, 722)
        })
        {
            bool fromP2 = route is "other" or "missing";
            string request = fromP2
                ? "TargetAdd { redirectid: (P2, ID); playerid: ID; }"
                    + " TargetState { redirectid: " + (route == "missing" ? "98761" : "(P2, ID)") + "; value: 4881; }"
                : "TargetAdd { playerid: (P2, ID); } TargetState { "
                    + (route == "self" ? "redirectid: ID; " : "") + "value: 4881; }";
            string Call(bool second, string when) => fromP2 == second && phase == when
                ? "if GameTime = 8 { " + request + " }" : "";

            void Write(bool second, string name, int marker)
            {
                File.WriteAllText(Path.Combine(game, folder, name), $$"""
                    [Statedef -4]
                    {{(second ? "" : "if GameTime = 6 { SelfState { value: 4880; " +
                        (borrowed ? "readplayerid: (P2, ID); " : "") + "} }")}}
                    {{Call(second, "-4")}}
                    [Statedef -2]
                    {{Call(second, "-2")}}
                    [Statedef +1]
                    {{Call(second, "+1")}}
                    [Statedef 4880; type: S; movetype: I; physics: N; ctrl: 0;]
                    DisplayToClipboard { text: "holding:%d"; params: {{marker}}; }
                    {{(second ? Call(false, "4880") : "")}}
                    [Statedef 4881; type: S; movetype: I; physics: N; ctrl: 0;]
                    if Time = 0 { Var(43) := {{marker}}; }
                    DisplayToClipboard { text: "target:%d"; params: Var(43); }
                    """);
            }
            Write(false, "target-owner-one.zss", 711);
            Write(true, "target-owner-two.zss", 722);
            var initial = (original with { Player1 = one, Player2 = two }).Load(game).StartLive(783);
            for (int i = 0; i < 7; i++) Step(initial);
            var before = Step(initial);
            if (before.Player1.State != 4880 || before.Player1.DebugClipboard?.SingleOrDefault() !=
                (borrowed ? "holding:722" : "holding:711") || before.Player2.State == 4881)
                throw new InvalidOperationException($"TargetState {route}/{phase}: wrong setup before dispatch.");
            foreach (var match in new[] { initial, initial.CaptureSnapshot().Restore() })
            {
                Step(match);
                var target = Step(match).Player2;
                string? text = target.DebugClipboard?.SingleOrDefault();
                if (expected == 0 ? target.State == 4881 : target.State != 4881 || text != $"target:{expected}")
                    throw new InvalidOperationException($"TargetState {route}/{phase} borrowed={borrowed}: " +
                        $"expected {expected}, got state {target.State} '{text}'.");
            }
        }
        BorrowedHitPauseChecks.Run(game, original);
        Console.WriteLine("PASS TargetState selects the subject's live script bank across redirect, home phases and restore");
    }

    private static CombatFrame Step(FightingMatch match) => match.IntroPending ? match.StepIntro()
        : match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
}
