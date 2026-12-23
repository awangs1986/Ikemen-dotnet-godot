using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

/// <summary>Fixed compiler.go and bytecode.go bindings as observable script values, not renderer state.</summary>
internal static class DebugModeContractChecks
{
    internal static void Run(string game, string fighter)
    {
        var failures = new List<string>();
        foreach (string extension in new[] { "cns", "zss" })
        {
            foreach (string selector in new[] { "aCcEl", "ClsnDisplay", "DEBUGDISPLAY", "LifeBarHide", "RoundReset", "WireframeDisplay" })
            {
                string expression = $"dEbugMODE( {selector} )";
                string expected = selector == "aCcEl" ? "float32:1" : "int32:0";
                try
                {
                    var definition = Load(game, fighter, extension, expression);
                    var frame = definition.Start(783).Step(new(0, default, default));
                    foreach (var actor in new[] { frame.Player1, frame.Player2 })
                    {
                        if (actor.DebugClipboard is not [var reading] || reading != expected)
                            failures.Add($"{extension}:{selector} P{actor.Slot}: {string.Join(";", actor.DebugClipboard ?? [])} != {expected}");
                    }
                    Console.WriteLine($"{extension}:{selector} tick={frame.Tick} P1={frame.Player1.DebugClipboard?.FirstOrDefault()} P2={frame.Player2.DebugClipboard?.FirstOrDefault()}");
                }
                catch (StateCompileException error)
                {
                    failures.Add($"{extension}:{selector}: {error.Message}");
                }
            }

            // The Go diagnostic names one complete selector token. A substring
            // check would miss, e.g., "!" for "!=" or "M" for "missing".
            foreach (var (text, reason, column) in new[]
            {
                ("DebugMode(Missing)", "Invalid Debug trigger argument: missing", 11),
                ("DebugMode()", "Invalid Debug trigger argument: )", 11),
                ("DebugMode(Accel, 1)", "Missing ')' before ,", 16),
                ("DebugMode(Accel", "Missing ')' before ", 16),
                ("DebugMode Accel", "Missing '(' after debugmode", 11),
                ("DebugMode(42)", "Invalid Debug trigger argument: 42", 11),
                ("DebugMode( Missing, 1 )", "Invalid Debug trigger argument: missing", 12),
                ("DebugMode(12abc)", "Invalid Debug trigger argument: 12", 11),
                ("DebugMode(1.2e-3)", "Invalid Debug trigger argument: 1.2e-3", 11),
                ("DebugMode(1.2E+3)", "Invalid Debug trigger argument: 1.2e+3", 11),
                ("DebugMode(!=)", "Invalid Debug trigger argument: !=", 11),
                ("DebugMode(&&)", "Invalid Debug trigger argument: &&", 11),
                ("DebugMode(**)", "Invalid Debug trigger argument: **", 11),
                ("DebugMode(^^)", "Invalid Debug trigger argument: ^^", 11),
                ("DebugMode(||)", "Invalid Debug trigger argument: ||", 11),
                ("DebugMode(>=)", "Invalid Debug trigger argument: >=", 11),
                ("DebugMode(<=)", "Invalid Debug trigger argument: <=", 11),
                ("DebugMode(:=)", "Invalid Debug trigger argument: :=", 11),
                ("DebugMode(???)", "Invalid Debug trigger argument: ???", 11),
                ("DebugMode(bogus@key)", "Invalid Debug trigger argument: bogus@key", 11),
                ("DebugMode(Accel Missing)", "Missing ')' before missing", 17),
                ("DebugMode(Accel 1.2e-3)", "Missing ')' before 1.2e-3", 17),
                ("DebugMode(Accel != 2)", "Missing ')' before !=", 17),
                ("DebugMode(Accel && 1)", "Missing ')' before &&", 17),
                ("DebugMode(Accel(1))", "Missing ')' before (", 16),
                ("DebugMode(Accel !)", "Missing ')' before !", 17),
                ("DebugMode(3..1)", "Invalid Debug trigger argument: 3.", 11),
                ("DebugMode(Accel.2)", "Invalid Debug trigger argument: accel.2", 11),
                ("DebugMode(Absent_Flag)", "Invalid Debug trigger argument: absent_flag", 11),
                ("DebugMode(.)", "Invalid Debug trigger argument: .", 11),
                ("DebugMode(+2)", "Invalid Debug trigger argument: +", 11),
                ("DebugMode(-3)", "Invalid Debug trigger argument: -", 11),
                ("DebugMode(Accel 别名)", "Missing ')' before 别名", 17),
                ("DebugMode(未知)", "Invalid Debug trigger argument: 未知", 11),
                ("DebugMode(9e+2xx)", "Invalid Debug trigger argument: 9e+2", 11),
                ("DebugMode(", "Invalid Debug trigger argument: ", 11),
                ("DebugMode", "Missing '(' after debugmode", 10)
            })
            {
                try
                {
                    Load(game, fighter, extension, text, single: true);
                    failures.Add($"{extension}: accepted invalid selector {text}");
                }
                catch (StateCompileException error)
                {
                    var diag = error.Diagnostic;
                    Console.WriteLine($"{extension}:{text} {diag.Source}:{diag.SourceLine} {diag.Field}: {error.Message}");
                    if (!diag.Source.EndsWith($"debug-selector.{extension}", StringComparison.Ordinal)
                        || diag.SourceLine != (extension == "cns" ? 6 : 4) || diag.Field != "params"
                        || diag.ReportedLine != (extension == "cns" ? 7 : 5) || diag.Expression != text
                        || !error.Message.Contains($"debug-selector.{extension}:{diag.ReportedLine}:", StringComparison.Ordinal)
                        || !error.Message.Contains($"(field line {diag.SourceLine})", StringComparison.Ordinal)
                        || diag.Message != $"{reason} at column {column} in '{text}'")
                        failures.Add($"{extension}: wrong diagnostic for {text}: {error.Message}");
                }
            }
        }

        if (failures.Count != 0)
            throw new InvalidOperationException($"{failures.Count} DebugMode discrepancies:\n" + string.Join("\n", failures));
        Console.WriteLine("PASS six typed DebugMode selectors on both actors and 74 exact CNS/ZSS selector diagnostics");
    }

    private static MatchDefinition Load(string game, string fighter, string extension, string expression, bool single = false)
    {
        string parameters = single ? expression : $"{expression}, {expression}";
        const string probe = "chars/hit-confirm/debug-selector.def";
        string path = $"debug-selector.{extension}";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {path}"));
        string source = extension == "cns"
            ? $$"""
                [Statedef -4]
                [State -4, read debug selector]
                type = DisplayToClipboard
                trigger1 = 1
                text = "%T:%v"
                params = {{parameters}}
                """
            : $$"""
                [Statedef -4]
                DisplayToClipboard {
                    text: "%T:%v";
                    params: {{parameters}};
                }
                """;
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm", path), source);
        return new MatchSetup(probe, probe, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini").Load(game);
    }
}
