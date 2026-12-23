using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ModifyTextChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/modify-text-probe.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = modify-text-probe.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/modify-text-probe.zss"), """
            [StateDef -4]
            if PlayerNo = 1 {
                if GameTime = 8 {
                    Text { id: 7; text: "A%d"; params: 11; removetime: -1; }
                    Text { id: 7; text: "B%d"; params: 22; pos: 10, 40; scale: 3, 4; removetime: -1; }
                    Text { id: -2; text: "C%d"; params: 30; removetime: -1; }
                } else if GameTime = 9 {
                    ModifyText { redirectid: -999; id: (Map(Selection) := 90); text: "bad"; }
                    ModifyText {
                        id: 6 + Map(Selection); index: (Map(Selection) := Map(Selection) + 1);
                        localcoord: 640; pos: 60; scale: 4; params: 33; layerno: 65537; removetime: 1;
                        textspacing: 2, 3; color: 128, 30, 20; hidewithbars: 1; textdelay: 10; xshear: 0.25; bank: 2;
                    }
                    ModifyText { id: -2; text: "N%d"; }
                    ModifyText { id: 99; params: (Map(NoMatch) := 1); }
                    DisplayToClipboard { text: "%v %v"; params: Map(Selection), Map(NoMatch); }
                } else if GameTime = 10 {
                    ModifyText { id: 7; index: 1; removetime: 2; velocity: 4, 4; maxdist: 8, 0; friction: 1; textspacing: 5; }
                    ModifyText { redirectid: (P2, ID); id: 7; text: "R%d"; }
                } else if GameTime = 11 {
                    ModifyText { params: Floor((Map(Multiple) := Map(Multiple) + 1)); }
                    RemoveText { id: 7; index: 0; }
                    DisplayToClipboard { text: "%v"; params: Map(Multiple); }
                }
            } else if GameTime = 8 {
                Text { id: 7; params: 40; text: "Q%d"; removetime: -1; }
            }
            """);
        var match = (original with { Player1 = probe, Player2 = probe }).Load(game).StartLive(783);
        for (int tick = 0; tick < 8; tick++) Step(match);
        Expect(Step(match), ["A11", "B22", "C30", "Q40"]);
        var checkpoint = match.CaptureSnapshot();
        CheckEdits(match);
        CheckEdits(checkpoint.Restore());
        Console.WriteLine("PASS ModifyText retains omitted fields and snapshot state, filters owning slots, and mutates selected text");
    }

    private static void CheckEdits(FightingMatch match)
    {
        var frame = Step(match);
        Expect(frame, ["A11", "B33", "N30", "Q40"], "1 0");
        var b = frame.Texts![1];
        if (b is not { Layer: 1, X: 30, Y: 40, ScaleX: 2, ScaleY: 4, AbsoluteScaleX: true, AbsoluteScaleY: false })
            throw new Exception($"ModifyText changed omitted axes or failed localcoord/layer conversion: {b}.");
        if (b is not { Bank: 2, SpacingX: 2, SpacingY: 3, XShear: .25f, HideWithBars: true, VisibleCharacters: 1 } ||
            b.ColorRgba != unchecked((int)0x801e14ff))
            throw new Exception($"ModifyText did not capture display edits: {b}.");
        frame = Step(match);
        Expect(frame, ["A11", "B33", "N30", "R40"]);
        if (frame.Texts![1] is not { X: 32, Y: 42, SpacingX: 5, SpacingY: 3 })
            throw new Exception("ModifyText did not retain the coordinate width or omitted spacing Y.");
        frame = Step(match);
        Expect(frame, ["B1", "N1", "R40"], "1");
        if (frame.Texts![0] is not { X: 34, Y: 42 })
            throw new Exception("ModifyText did not clamp displacement or reset omitted friction Y.");
        Expect(Step(match), ["N1", "R40"]);
    }

    private static void Expect(CombatFrame frame, string[] expected, string? clipboard = null)
    {
        if (!expected.SequenceEqual(frame.Texts?.Select(text => text.Text) ?? []))
            throw new Exception($"ModifyText expected {string.Join(", ", expected)}, got {string.Join(", ", frame.Texts?.Select(text => text.Text) ?? [])}.");
        if (clipboard is not null && frame.Player1.DebugClipboard?.LastOrDefault() != clipboard)
            throw new Exception($"ModifyText expected clipboard '{clipboard}'.");
    }

    private static CombatFrame Step(FightingMatch match) => match.IntroPending
        ? match.StepIntro()
        : match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
}
