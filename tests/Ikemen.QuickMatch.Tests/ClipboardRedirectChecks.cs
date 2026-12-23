using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ClipboardRedirectChecks
{
    internal static void Run(string game, string fighter)
    {
        const string caller = "chars/hit-confirm/clipboard-redirect.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, caller))!;
        File.WriteAllText(Path.Combine(game, caller), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = clipboard-redirect.zss"));
        File.WriteAllText(Path.Combine(folder, "clipboard-redirect.zss"), """
            [Statedef -4]
            if RoundState = 2 && Map(clipboard_done) = 0 {
                DisplayToClipboard { text: "caller"; }
                DisplayToClipboard { redirectid: (P2, ID); text: "old"; }
                ClearClipboard { redirectid: (P2, ID); }
                AppendToClipboard { redirectid: (P2, ID); text: "target %d"; params: (Var(23) := 4); }
                DisplayToClipboard { redirectid: 9011; text: "%d"; params: (Var(23) := 99); }
                AppendToClipboard { redirectid: 9012; text: "%d"; params: (Var(23) := 98); }
                ClearClipboard { redirectid: 9013; }
                PrintToConsole { redirectid: (Var(23) := 9014); text: "stdout %d"; params: Var(23); }
                LifeSet { value: 50 + Var(23); }
                Map(clipboard_done) := 1;
            }
            """);
        var definition = MatchDefinition.Load(game, caller, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 2);
        var match = definition.Start(783);
        using var captured = new StringWriter();
        var output = Console.Out;
        CombatFrame frame;
        try
        {
            Console.SetOut(captured);
            frame = match.Step(new(0, InputBits.None, InputBits.None));
            for (int tick = 1; tick < 6; tick++)
                frame = match.Step(new(tick, InputBits.None, InputBits.None));
        }
        finally { Console.SetOut(output); }

        if (frame.Player1.Life != 54 || frame.Player1.DebugClipboard is not ["caller"] ||
            frame.Player2.DebugClipboard is not ["target 4"])
            throw new InvalidOperationException("Clipboard targeting changed the wrong actor or evaluated rejected arguments.");
        string[] lines = captured.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (lines.Count(line => line == "stdout 4") != 1 || lines.Any(line => line.Contains("9014", StringComparison.Ordinal)))
            throw new InvalidOperationException("PrintToConsole did not ignore its redirect expression.");
        // getRedirectedChar calls appendToConsole; only printToConsole also calls
        // fmt.Printf. Check the two destinations independently, including FIFO order.
        if (lines is not ["stdout 4"])
            throw new InvalidOperationException($"A failed clipboard redirect leaked to stdout: {captured}");
        const string prefix = "4: WARNING: Robot Duelist (56) in state 0: invalid RedirectID for ";
        string[] expected = [prefix + "DisplayToClipboard: 9011", prefix + "AppendToClipBoard: 9012",
            prefix + "ClearClipboard: 9013", "stdout 4"];
        if (!match.ConsoleHistory.SequenceEqual(expected))
            throw new InvalidOperationException("Unexpected clipboard console order: " + string.Join(" / ", match.ConsoleHistory));

        Console.WriteLine("PASS clipboard redirect targets, rejected-argument order and single diagnostics");
    }
}
