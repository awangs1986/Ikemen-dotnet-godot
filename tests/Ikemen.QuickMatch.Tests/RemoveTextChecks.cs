using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class RemoveTextChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/remove-text-probe.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = remove-text-probe.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/remove-text-probe.zss"), """
            [StateDef -4]
            if PlayerNo = 1 {
                if GameTime = 8 {
                    Text { id: 7; text: "A"; removetime: -1; }
                    Text { id: 9; text: "B"; removetime: -1; }
                    Text { id: 7; text: "C"; removetime: -1; }
                    Text { text: "D"; removetime: -1; }
                    Text { redirectid: (P2, ID); id: 12; text: "E"; removetime: -1; }
                } else if GameTime = 9 {
                    RemoveText { redirectid: -999; id: (Map(RemovalId) := 100); }
                    if Map(RemovalId) = 0 {
                        RemoveText { index: Map(RemovalId) - 6; id: (Map(RemovalId) := 7); }
                    }
                    RemoveText { redirectid: (P2, ID); id: Map(RemovalId) + 5; }
                    RemoveText { id: 7; index: 4; }
                } else if GameTime = 10 {
                    RemoveText { id: -2; index: 1; }
                } else if GameTime = 11 {
                    RemoveText {}
                    Text { text: "G"; }
                }
            } else if GameTime = 8 {
                Text { id: 7; text: "F"; removetime: -1; }
            }
            """);
        var match = (original with { Player1 = probe, Player2 = probe }).Load(game).StartLive(783);
        for (int tick = 0; tick < 8; tick++) Step(match);
        Expect(match, "ABCDEF");
        var checkpoint = match.CaptureSnapshot();
        CheckRemoval(match);
        CheckRemoval(checkpoint.Restore());
        Console.WriteLine("PASS RemoveText filters matching IDs and indexes by owner and preserves restored texts");
        CheckSlotOwnership(game, original);
    }

    private static void CheckRemoval(FightingMatch match)
    {
        foreach (string expected in new[] { "ABDF", "ADF", "FG", "F" }) Expect(match, expected);
    }

    private static void CheckSlotOwnership(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/slot-text-probe.def";
        const string config = "reference/slot-text-probe.ini";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = slot-text-probe.zss"));
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, original.Config!))
            .Replace("[Config]", "[Config]\nTextMax = 2"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/slot-text-probe.zss"), """
            [StateDef -4]
            if !IsHelper && PlayerNo = 1 {
                if GameTime = 8 {
                    Text { text: "B"; id: 2; removetime: -1; }
                    Helper { stateno: 8120; id: 8120; }
                } else if GameTime = 9 {
                    Map(TextProbeId) := -2;
                    Map(RootCount) := NumText;
                    Map(RootExact) := NumText(-2);
                    Map(HelperCount) := (Helper(8120), NumText(Map(TextProbeId)));
                    Map(HelperMissing) := (Helper(8120), NumText(99));
                    RemoveText { id: 2; }
                    DisplayToClipboard {
                        text: "%v %v %v %v %d %d %d %d";
                        params: Map(RootCount), Map(RootExact), Map(HelperCount), Map(HelperMissing),
                            NumText, (Helper(8120), NumText), (P2, NumText), NumText(1 / 0);
                    }
                    Text { text: "D"; id: 2; removetime: -1; }
                } else if GameTime = 10 {
                    Map(RootBeforeRemove) := NumText(2);
                    RemoveText { id: 2; }
                    Text { text: "E"; removetime: -1; }
                    DisplayToClipboard { text: "%v %d %d"; params: Map(RootBeforeRemove), NumText(2), NumText; }
                } else if GameTime = 11 {
                    RemoveText {}
                }
            } else if !IsHelper && GameTime = 8 {
                Text { text: "Q"; removetime: -1; }
            }

            [StateDef 8120; type: S; physics: N;]
            if GameTime = 8 {
                Text { text: "A"; id: -2; }
                Text { text: "C"; removetime: -1; }
            } else if GameTime = 9 {
                Text { text: "H"; id: 2; removetime: -1; }
                DestroySelf {}
            }
            """);
        var match = (original with { Player1 = probe, Player2 = probe, Config = config, MatchWins = 2 })
            .Load(game).StartLive(783);
        for (int tick = 0; tick < 8; tick++) Step(match);
        Expect(match, "BAQ", sort: false);
        Expect(match, "DHQ", sort: false, clipboard: "1 0 1 0 0 0 1 (Undefined)");
        var checkpoint = match.CaptureSnapshot();
        Expect(match, "HEQ", sort: false, clipboard: "1 0 1");
        Expect(match, "HQ", sort: false);
        var branch = checkpoint.Restore();
        Expect(branch, "HEQ", sort: false, clipboard: "1 0 1");
        Expect(branch, "HQ", sort: false);
        Console.WriteLine("PASS NumText filters by redirected owner and sees expiring entries until pruning");

        while (match.IntroPending) Step(match);
        match.SetDebugLife(0, side: 2);
        for (int tick = 0; tick < 1200; tick++)
        {
            var frame = Step(match);
            if (frame.Round.Number < 2) continue;
            if (frame.Texts is { Count: > 0 })
                throw new Exception("A slot retained text into the next round.");
            Console.WriteLine("PASS Text shares per-slot capacity and draw order across owners and clears the next round");
            return;
        }
        throw new Exception("The slot text probe did not reach the second round.");
    }

    private static CombatFrame Step(FightingMatch match) => match.IntroPending ? match.StepIntro()
        : match.Step(new(match.NextFrame, InputBits.None, InputBits.None));

    private static void Expect(FightingMatch match, string expected, bool sort = true, string? clipboard = null)
    {
        var frame = Step(match);
        var labels = (frame.Texts ?? []).Select(text => text.Text);
        string actual = string.Concat(sort ? labels.Order(StringComparer.Ordinal) : labels);
        if (actual != expected) throw new Exception($"RemoveText expected {expected}, got {actual}.");
        if (clipboard is not null && (frame.Player1.DebugClipboard is not [var message] || message != clipboard))
            throw new Exception($"NumText expected {clipboard}, got {frame.Player1.DebugClipboard?.FirstOrDefault()}.");
    }
}
