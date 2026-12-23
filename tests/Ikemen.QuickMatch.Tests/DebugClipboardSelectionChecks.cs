using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class DebugClipboardSelectionChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/clipboard-cycle.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = clipboard-cycle.zss"));
        File.WriteAllText(Path.ChangeExtension(Path.Combine(game, probe), ".zss"), """
            [Statedef -4]
            if !IsHelper && RoundState = 2 {
                DisplayToClipboard { text: "P%d"; params: PlayerNo; }
                if PlayerNo = 1 && !Var(50) {
                    Var(50) := 1;
                    Helper { id: 77; stateno: 1781; }
                    Helper { id: 77; stateno: 1782; }
                }
            }
            [Statedef 1781; type: S; movetype: I; physics: N; anim: 0;]
            DisplayToClipboard { text: "first"; }
            if Time >= 2 { DestroySelf {} }
            [Statedef 1782; type: S; movetype: I; physics: N; anim: 0;]
            DisplayToClipboard { text: "second"; }
            """);
        const string stage = "stages/clipboard-cycle.def";
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("[Info]", $"[Info]\nattachedchar = {fighter}"));
        var match = new MatchSetup(probe, probe, stage, "reference/fight.def", "reference/config.ini")
        {
            Player1SimulPartners = [new(probe, 2)]
        }.Load(game).Start(783);
        var live = match.Step(new(0, default, default));
        if (live.Helpers is not [{ HelperId: 77 } first, { HelperId: 77 } second] || first.Id >= second.Id ||
            first.Fighter.DebugClipboard is not ["first"] || second.Fighter.DebugClipboard is not ["second"] ||
            live.Partners is not [{ Slot: 3 }] || live.StageActors is not [{ Slot: 9 }])
            throw new Exception("Need two live same-slot helpers with duplicate authored IDs, P3 and stage slot 9.");

        // Deliberately invert the input collection: creation ID, not render/list order, decides selection.
        var frame = live with { Helpers = [second, first] };
        var cursor = new DesktopDebugClipboardSelection();
        Check(null);
        Next(frame.Player1);
        Next(first.Fighter);
        cursor.Toggle();
        Check(null);
        cursor.Toggle();
        Check(first.Fighter);
        Next(second.Fighter);
        Next(frame.Player2);
        Next(frame.FindPlayer(3));
        Next(frame.FindPlayer(9));
        Next(null);
        Next(frame.FindPlayer(9), true);
        Next(frame.FindPlayer(3), true);
        Next(frame.Player2, true);
        Next(second.Fighter, true);
        Next(first.Fighter, true);
        Next(frame.Player1, true);
        Next(null, true);
        cursor.Toggle();
        Check(frame.Player1);
        cursor.Toggle();
        Next(frame.Player1);
        Next(first.Fighter);
        for (int i = 1; i <= 4; i++) frame = match.Step(new(i, default, default));
        if (frame.Helpers is not [var remaining] || remaining.Id != second.Id ||
            !cursor.Visible || cursor.Current(frame) is not null)
            throw new Exception("Removing the selected helper must not silently select its same-ID sibling.");
        Next(remaining.Fighter);
        Next(frame.Player1, true);
        // Model a Turns replacement at the frame boundary: same physical slot, later runtime ID.
        // Draw live text but compare against the previous ID until a new keypress.
        var team = frame.Player1.Team!.Value;
        frame = frame with
        {
            Helpers = null,
            Player1 = frame.Player1 with { Team = team with { CharacterId = second.Id + 1 } }
        };
        Check(frame.Player1);
        Next(frame.Player1);
        Next(frame.Player2);
        // Recreating the presentation (including a stage asset reload) starts off, not on the old root.
        cursor = new DesktopDebugClipboardSelection();
        Check(null);
        Next(frame.FindPlayer(9), true);
        Console.WriteLine("PASS desktop debug clipboard follows slot and runtime identity, deletion, visibility and both off edges");

        void Next(FighterFrame? expected, bool reverse = false)
        {
            cursor.Cycle(frame, reverse);
            Check(expected);
        }

        void Check(FighterFrame? expected)
        {
            if (cursor.Visible != (expected is not null) || !ReferenceEquals(cursor.Current(frame), expected))
                throw new Exception($"Unexpected clipboard cursor: expected slot {expected?.Slot}, got {cursor.Current(frame)?.Slot}.");
        }
    }
}
