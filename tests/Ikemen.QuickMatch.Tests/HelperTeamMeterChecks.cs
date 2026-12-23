using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HelperTeamMeterChecks
{
    private static void CheckStunFlagRedirects(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/flag-redirect.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = flag-redirect.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/flag-redirect.zss"), """
            [StateDef -4]
            if GameTime = 4 {
                DizzySet { redirectID: 8300; value: (var(23) := 1); }
                GuardBreakSet { redirectID: 8301; value: (var(24) := 1); }
                DizzySet { redirectID: (P2, ID); value: 1; }
                DisplayToClipboard { text: "%d:%d:%d:%d"; params: var(23), var(24), Dizzy, (P2,Dizzy); }
            }
            """);
        var match = (setup with { Player1 = actor }).Load(game).Start(783);
        var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
        const string prefix = "4: WARNING: Robot Duelist (56) in state 0: invalid RedirectID for ";
        string[] wanted = [prefix + "DizzySet: 8300", prefix + "GuardBreakSet: 8301"];
        if (frame.Player1.DebugClipboard is not ["0:0:0:1"] || !match.ConsoleHistory.SequenceEqual(wanted))
            throw new InvalidOperationException("Stun redirect evaluated a rejected value, lost a warning, or changed the wrong actor.");
    }

    internal static void Run(string game, MatchSetup setup)
    {
        CheckStunFlagRedirects(game, setup);
        const string actor = "chars/hit-confirm/helper-team-meters.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = helper-team-meters.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/helper-team-meters.zss"), """
            [StateDef -4]
            if !IsHelper && PlayerNo = 3 {
                if InputTime(m) = 1 {
                    Var(28) := Const(data.dizzypoints);
                    Var(29) := Const(data.guardpoints);
                    ModifyPlayer { dizzypointsmax: 37; guardpointsmax: 41; }
                    ModifyPlayer { dizzypointsmax: 713; guardpointsmax: 817; }
                    Helper { id: 74; stateno: 8874; }
                }
                if InputTime(m) = 2 {
                    ModifyPlayer { dizzypointsmax: 13; guardpointsmax: 11; }
                }
                if NumHelper(74) {
                    DisplayToClipboard { text: "%d:%d:%d|%d:%d|%d:%d:%d:%d|%d:%d:%d:%d"; params:
                        MemberNo, (Helper(74),MemberNo), (Helper(74),PlayerNo), DizzyPoints, GuardPoints,
                        (Helper(74),DizzyPoints), (Helper(74),DizzyPointsMax),
                        (Helper(74),GuardPoints), (Helper(74),GuardPointsMax),
                        Const(data.dizzypoints) = Var(28), Const(data.guardpoints) = Var(29),
                        (Helper(74),Const(data.dizzypoints)) = Var(28), (Helper(74),Const(data.guardpoints)) = Var(29); }
                }
            }
            [StateDef 8874; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            PlayerPush { value: 0; }
            """);
        var match = (setup with { Player1SimulPartners = [new(actor, 1)] }).Load(game).Start(783);
        Step(match, InputBits.M, "37:41");
        var restored = match.CaptureSnapshot().Restore();
        Step(match, InputBits.M, "13:11");
        Step(restored, InputBits.None, "37:41");
        Console.WriteLine("PASS Simul helpers start with independent full meters, stable authored constants and their own MemberNo");

        static void Step(FightingMatch run, InputBits input, string parent)
        {
            var frame = run.Step(new(run.NextFrame, default, default), [new(3, input)]);
            var partner = frame.Partners?.Single(p => p.Slot == 3);
            string expected = $"2:1:3|{parent}|713:713:817:817|1:1:1:1";
            if (partner?.DebugClipboard is not [var actual] || actual != expected)
                throw new Exception($"Expected helper meters {expected}, got {partner?.DebugClipboard?.FirstOrDefault()}.");
        }
    }
}
