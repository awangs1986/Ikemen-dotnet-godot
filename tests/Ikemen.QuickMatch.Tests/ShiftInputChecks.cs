using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ShiftInputChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/shift-input-probe.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = shift-input-probe.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/shift-input-probe.zss"), """
            [StateDef -4]
            if InputTime(m) > 0 {
                AssertInput { flag: a; }
                ShiftInput { input: a; output: b; }
                ShiftInput { input: b; output: x; }
                ShiftInput { input: a; output: c; }
                ShiftInput { input: x; output: NoNe; }
                ShiftInput { input: y; output: a; redirectid: (P2, ID); }
                ShiftInput { input: z; output: none; redirectid: -999; }
                ShiftInput { input: none; output: x; }
                Map(ShiftProbe) := 1;
            } else if Map(ShiftProbe) = 1 {
                DisplayToClipboard {
                    text: "%d %d %d %d %d %d %d";
                    params: InputTime(a) > 0, InputTime(b) > 0, InputTime(c) > 0, InputTime(x) > 0,
                        InputTime(y) > 0, InputTime(z) > 0, (P2, InputTime(y)) > 0;
                }
                ShiftInput { input: x; output: none; }
                ShiftInput { input: NONE; output: none; }
                ShiftInput { input: b; output: none; }
                Map(ShiftProbe) := 2;
            } else if Map(ShiftProbe) >= 2 {
                DisplayToClipboard {
                    text: "%d %d";
                    params: InputTime(b) > 0, InputTime(x) > 0;
                }
            }
            """);
        var match = (original with { Player1 = probe }).Load(game).Start(783);
        match.Step(new(match.NextFrame, InputBits.M, default));
        var snapshot = match.CaptureSnapshot();
        CheckSequence(match);
        CheckSequence(snapshot.Restore());
        Console.WriteLine("PASS ShiftInput applies once after assertions and preserves pending mappings in snapshots");
    }

    private static void CheckSequence(FightingMatch match)
    {
        Expect(InputBits.B | InputBits.X | InputBits.Y | InputBits.Z, "1 0 1 1 0 1 1");
        Expect(InputBits.B | InputBits.X, "0 1");
        Expect(InputBits.B | InputBits.X, "1 1");

        void Expect(InputBits buttons, string expected)
        {
            var frame = match.Step(new(match.NextFrame, buttons, InputBits.Y));
            if (frame.Player1.DebugClipboard is not [var actual] || actual != expected)
                throw new Exception($"ShiftInput expected {expected}, got {frame.Player1.DebugClipboard?.FirstOrDefault()}.");
        }
    }
}
