using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitAttributeTriggerChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hit-attribute-triggers.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hit-attribute-triggers.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/hit-attribute-triggers.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                Var(54) := Var(54) + 1;
                if Var(54) = 2 {
                    HitBy { attr: S, NA; slot: 0; stack: 1; time: 2 }
                    HitBy { attr: A, SP; slot: 1; stack: 1; time: 2 }
                    NotHitBy { attr: C, HA; slot: 2; time: 2 }
                    ReversalDef { reversal.attr: S, NA; pausetime: 0, 0; sparkno: -1; hitsound: -1 }
                }
                DisplayToClipboard { text: "%d %d %d %d %d %d %d"; params:
                    HitByAttr(S, NA), HitByAttr(A, SP), HitByAttr(S, SP), HitByAttr(S, HA),
                    ReversalDefAttr = S, NA, ReversalDefAttr != S, SP, (P2, ReversalDefAttr = S, NA) }
            }
            """);
        var match = MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini").Start(783);
        var before = match.Step(new(0, InputBits.None, InputBits.None));
        var snapshot = match.CaptureSnapshot().Restore();
        Check(before, "1 1 1 1 0 1 0");
        for (int tick = 1; tick <= 4; tick++)
        {
            var frame = match.Step(new(tick, InputBits.None, InputBits.None));
            var restored = snapshot.Step(new(tick, InputBits.None, InputBits.None));
            if (tick <= 2)
            {
                CheckFilters(frame, "1 1 0 0");
                if (tick == 1) Check(frame, "1 1 0 0 1 1 0");
            }
            else CheckFilters(frame, "1 1 1 1");
            Check(restored, frame.Player1.DebugClipboard![0]);
        }
        Console.WriteLine("PASS HitByAttr and ReversalDefAttr reflect live stacked masks and expiry with independent snapshot replay");

        static void Check(CombatFrame frame, string expected)
        {
            if (frame.Player1.DebugClipboard is not [var actual] || actual != expected)
                throw new InvalidOperationException($"Hit attribute query expected '{expected}', got '{string.Join(", ", frame.Player1.DebugClipboard ?? [])}'.");
        }

        static void CheckFilters(CombatFrame frame, string expected)
        {
            if (frame.Player1.DebugClipboard is not [var actual] || !actual.StartsWith(expected + " ", StringComparison.Ordinal))
                throw new InvalidOperationException($"HitByAttr expected '{expected}', got '{string.Join(", ", frame.Player1.DebugClipboard ?? [])}'.");
        }
    }
}
