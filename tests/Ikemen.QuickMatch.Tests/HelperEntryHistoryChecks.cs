using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HelperEntryHistoryChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/helper-history.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("body.cns", "helper-history-body.cns")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = helper-history.zss"));
        // Count real State 0 entries, not requests pending before helperInit.
        File.WriteAllText(Path.Combine(folder, "helper-history-body.cns"),
            File.ReadAllText(Path.Combine(folder, "body.cns")).Replace("[Statedef 20]", """
                [State 0, history marker]
                type = VarAdd
                trigger1 = Time = 0
                v = 38
                value = 1

                [Statedef 20]
                """));
        File.WriteAllText(Path.Combine(folder, "helper-history.zss"), """
            [Statedef -4]
            if IsHelper {
                DisplayToClipboard { text: "%d:%d:%d:%d"; params: PrevStateNo, StateNo, Var(38), Var(41); }
            } else {
                if StateNo = 5900 { Var(39) := StateNo; }
                if GameTime = 6 {
                    if PlayerNo = 1 {
                        Var(40) := 99;
                        Helper { id: 4201; stateno: 9421; pos: (Var(40) := (HelperIndex(1), StateNo)), 0; }
                    } else {
                        Helper { id: 4203; stateno: 0; }
                    }
                }
                if PlayerNo = 1 && GameTime = 17 { Helper { id: 4202; stateno: 9422; } }
                DisplayToClipboard { text: "%d:%d"; params: Var(39), Var(40); }
            }

            [Statedef 9421; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            if Time = 0 { Helper { id: 4202; stateno: 9422; } }

            [Statedef 9422; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            if Time = 0 {
                if PrevStateNo = 0 { Var(41) := 711; } else { Var(41) := 722; }
            }
            if GameTime = 12 { ChangeState { value: 9424; } }

            [Statedef 9424; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            if GameTime = 15 { DestroySelf {} }
            """);

        var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini", matchWins: 1).Start(783);
        var initial = At(match, 9);
        Check(initial.Player1, "5900:0");
        Check(initial.Player2, "5900:0");
        var parent = Find(initial, 4201);
        var child = Find(initial, 4202);
        Check(parent.Fighter, "0:9421:0:0");
        Check(child.Fighter, "0:9422:0:711");
        Check(Find(initial, 4203).Fighter, "0:0:1:0");
        if (child.ParentId != parent.Id) throw new InvalidOperationException("Missing nested helper.");
        var snapshot = match.CaptureSnapshot();
        int replacement = Continue(match, child.Id);
        if (Continue(snapshot.Restore(), child.Id) != replacement)
            throw new InvalidOperationException("Helper identity diverged after restore.");
        Console.WriteLine("PASS helper creation, first and later PrevStateNo, State 0, replacement and restore");
    }

    private static int Continue(FightingMatch match, int initialId)
    {
        var entered = Find(At(match, 13), 4202);
        Check(entered.Fighter, "9422:9424:0:711");
        if (entered.Id != initialId || At(match, 16).Helpers!.Any(h => h.HelperId == 4202))
            throw new InvalidOperationException("The original helper did not change state and retire.");
        var replacement = Find(At(match, 19), 4202);
        if (replacement.Id == initialId) throw new InvalidOperationException("Expected a fresh helper.");
        Check(replacement.Fighter, "0:9422:0:711");
        return replacement.Id;
    }

    private static CombatFrame At(FightingMatch match, int time)
    {
        while (match.NextFrame < 32)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            if (frame.ScriptGameTime == time) return frame;
        }
        throw new InvalidOperationException($"Missing helper observation at {time}.");
    }

    private static HelperFrame Find(CombatFrame frame, int id) =>
        frame.Helpers!.Single(h => h.HelperId == id);

    private static void Check(FighterFrame fighter, string expected)
    {
        if (fighter.DebugClipboard is not [var actual] || actual != expected)
            throw new InvalidOperationException($"Expected {expected}, got {fighter.DebugClipboard?.FirstOrDefault()}.");
    }
}
