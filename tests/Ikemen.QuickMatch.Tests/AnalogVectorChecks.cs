using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class AnalogVectorChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/analog-vector-probe.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = analog-vector-probe.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/analog-vector-probe.zss"), """
            [StateDef -4]
            if Analog(LeftX) = -0.5 {
                AssertAnalogVector { redirectid: 900001; leftx: Random; }
                ShiftInput { redirectid: 900002; input: a; output: z; }
                AssertAnalogVector {
                    redirectid: (P2, ID);
                    leftx: Analog(LeftX) + 0.62345;
                    lefty: -2;
                    rightx: 2;
                    lefttrigger: -0.25;
                    righttrigger: 2;
                }
                DisplayToClipboard {
                    text: "%d %d %d %d %d %d %d";
                    params: Analog(LeftX) = -0.5, Abs((P2, Analog(LeftX)) - 0.12345) < 0.00001,
                        (P2, Analog(LeftY)) = -1, (P2, Analog(RightX)) = 1, (P2, Analog(RightY)) = 0,
                        (P2, Analog(LeftTrigger)) = 0, (P2, Analog(RightTrigger)) = 1;
                }
                Map(AnalogVectorChecked) := 1;
            } else if Map(AnalogVectorChecked) = 1 {
                DisplayToClipboard {
                    text: "%d";
                    params: (P2, Analog(LeftX)) = 1 && (P2, Analog(RightY)) = -0.5;
                }
            }
            """);

        var match = (original with { Player1 = probe }).Load(game).Start(783);
        using var diagnostics = new StringWriter();
        var originalOutput = Console.Out;
        CombatFrame first;
        try
        {
            Console.SetOut(diagnostics);
            first = match.Step(new(match.NextFrame, default, default)
            {
                Analog1 = new(-64, 0, 0, 0, 0, 0),
                Analog2 = new(127, 0, 0, -64, 0, 0)
            });
        }
        finally { Console.SetOut(originalOutput); }
        if (first.Player1.DebugClipboard is not ["1 1 1 1 1 1 1"])
            throw new Exception($"Incorrect assertion-frame axes: {first.Player1.DebugClipboard?.FirstOrDefault()}.");
        string[] messages = diagnostics.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        if (messages.Length != 2 ||
            !messages[0].EndsWith("invalid RedirectID for AssertAnalogVector: 900001", StringComparison.Ordinal) ||
            !messages[1].EndsWith("invalid RedirectID for ShiftInput: 900002", StringComparison.Ordinal))
            throw new Exception($"Expected the two rejected input redirects to report diagnostics: {diagnostics}.");

        var second = match.Step(new(match.NextFrame, default, default) { Analog2 = new(127, 0, 0, -64, 0, 0) });
        if (second.Player1.DebugClipboard is not ["1"])
            throw new Exception($"The subsequent input sample did not replace the asserted axes: {second.Player1.DebugClipboard?.FirstOrDefault()}.");
        Console.WriteLine("PASS AssertAnalogVector redirects a full-precision clamped vector until the next sample");
    }
}
