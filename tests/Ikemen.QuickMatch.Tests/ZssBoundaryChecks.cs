using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class ZssBoundaryChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string fighter = "chars/hit-confirm/zss-boundary.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));

        foreach (string extension in new[] { "cns", "zss" })
        {
            bool cns = extension == "cns";
            string Script(string number, string message) => cns
                ? $"[StateDef {number}]\n[State 0, print]\ntype = DisplayToClipboard\ntrigger1 = RoundState = 2\ntext = \"{message}\"\n"
                : $"[StateDef {number}]\nif RoundState = 2 {{ DisplayToClipboard {{ text: \"{message}\"; }} }}\n";
            string Body(string number) => Script("-5", "ordinary-negative-ran") + "\n" + Script(number, "post-tick");
            Check(Load(extension, Body("-10")), "post-tick");
            Check(Load(extension, Body("+1")), "post-tick");

            string duplicate = Body("-10") + "\n" + Script("+1", "duplicate-ran");
            if (cns) Check(Load(extension, duplicate), "post-tick");
            else
            {
                try
                {
                    Load(extension, duplicate);
                    throw new InvalidOperationException("Duplicate numeric and symbolic ZSS post-state was accepted.");
                }
                catch (StateCompileException error) when (
                    error.Diagnostic.Source.EndsWith("/zss-boundary.zss", StringComparison.Ordinal) &&
                    error.Diagnostic.SourceLine == Body("-10").Count(ch => ch == '\n') + 2 &&
                    error.Message.Contains("Duplicate ZSS StateDef", StringComparison.Ordinal))
                { }
            }
        }
        Console.WriteLine("PASS CNS/ZSS -10 and +1 post-state aliases, inert -5, and format-specific duplicate handling");

        const string loop = """
            [Statedef -4]
            if RoundState = 2 && Var(59) = 0 {
                Var(59) := 1;
                for i = 1; 2502; 1 {
                    Var(51) := Var(51) + 1;
                    if $i = 2500 { continue; }
                    Var(52) := Var(52) + 1;
                }
                let cappednext = $i;
                for j = 1; 2500; 1 { Var(53) := Var(53) + 1; }
                let naturalend = $j;
                for k = 8; 7; 0 {
                    Var(54) := Var(54) + 1;
                    if Var(54) = 2500 { break; }
                }
                let brokenend = $k;
                for q = 1; 2500; -1 { Var(55) := 9999; }
                let failedstart = $q;
                while (Var(56) := Var(56) + 1) <= 2502 { Var(57) := Var(57) + 1; }
                DisplayToClipboard {
                    text: "%d %d %d %d %d %d %d %d %d %d %d";
                    params: Var(51), Var(52), $cappednext, Var(53), $naturalend, Var(54), $brokenend,
                        Var(55), $failedstart, Var(56), Var(57);
                }
            }
            """;
        using var capture = new StringWriter();
        var previous = Console.Out;
        try
        {
            Console.SetOut(capture);
            Check(Load("zss", loop), "2500 2499 2501 2500 2500 2500 8 0 1 2500 2500");
        }
        finally { Console.SetOut(previous); }
        const string cap = "loop automatically stopped after 2500 iterations";
        int count = capture.ToString().Split('\n').Count(line => line.Contains(cap, StringComparison.Ordinal));
        if (count != 2)
            throw new InvalidOperationException($"Expected one for and one while cap warning, got {count}: {capture}");
        Console.WriteLine("PASS ZSS capped loops warn; natural, break and invalid-range exits do not warn");

        const string multiFor = """
            [StateDef -4]
            if RoundState = 2 && Var(59) = 0 {
                Var(59) := 1;
                let spare, total = 7, 0;
                for i, spare, fresh = 0, (Var(50) := 9), 99; 2; 1 {
                    let total = $total + $i + 1;
                }
                DisplayToClipboard { text: "%d %d %d %d"; params: $total, $spare, $fresh, Var(50); }
            }
            """;
        Check(Load("zss", multiFor), "6 7 0 0");
        foreach (string invalid in new[]
                 {
                     multiFor.Replace("(Var(50) := 9)", "(...)"),
                     multiFor.Replace(", (Var(50) := 9), 99", ""),
                 })
        {
            try
            {
                Load("zss", invalid);
                throw new InvalidOperationException("An invalid extra for initializer was accepted.");
            }
            catch (StateCompileException error) when (error.Diagnostic.Controller == "zss" &&
                                                       error.Diagnostic.Field == "for")
            { }
        }
        Console.WriteLine("PASS ZSS for binds and validates all initializers but executes only the first");

        // The authored order is deliberately reversed, and the legacy fallback defines the same positive state.
        const string driver = "[StateDef -4]\nif RoundState = 2 && StateNo != 7010 { ChangeState { value: 7010; } }\n";
        File.WriteAllText(Path.Combine(folder, "order-driver.zss"), driver);
        File.WriteAllText(Path.Combine(folder, "order-five.zss"), OrderState("five"));
        File.WriteAllText(Path.Combine(folder, "order-ten.zss"), OrderState("ten"));
        File.WriteAllText(Path.Combine(folder, "order-common.cns"), File.ReadAllText(Path.Combine(folder, "common.cns")) + "\n" + """
            [StateDef 7010]
            [State 7010, common]
            type = DisplayToClipboard
            trigger1 = 1
            text = "common"
            """);
        foreach (var (includeFive, includeTen, label) in new[]
            { (true, true, "five"), (false, true, "ten"), (false, false, "common") })
        {
            string entries = "st4 = round.cns" + (includeTen ? "\nst10 = order-ten.zss" : "")
                + "\nst6 = order-driver.zss" + (includeFive ? "\nst5 = order-five.zss" : "");
            File.WriteAllText(Path.Combine(game, fighter), definition.Replace("st4 = round.cns", entries)
                .Replace("stcommon = common.cns", "stcommon = order-common.cns"));
            Check((setup with { Player1 = fighter }).Load(game).Start(783), label);
        }
        Console.WriteLine("PASS positive StateDef uses natural st order and then the legacy stcommon fallback");

        static string OrderState(string label) =>
            $"[StateDef 7010]\nDisplayToClipboard {{ text: \"{label}\"; }}\n";

        FightingMatch Load(string extension, string script)
        {
            File.WriteAllText(Path.Combine(game, fighter), definition.Replace("st4 = round.cns",
                $"st4 = round.cns\nst5 = zss-boundary.{extension}"));
            File.WriteAllText(Path.Combine(folder, $"zss-boundary.{extension}"), script);
            return (setup with { Player1 = fighter }).Load(game).Start(783);
        }

        static void Check(FightingMatch match, string expected)
        {
            for (int i = 0; i < 600; i++)
            {
                var frame = match.Step(new(match.NextFrame, default, default));
                string? observed = frame.Player1.DebugClipboard?.SingleOrDefault();
                if (observed is null) continue;
                if (frame.RoundState == 2 && observed == expected) return;
                throw new InvalidOperationException($"Expected '{expected}' during combat, got '{observed}'.");
            }
            throw new InvalidOperationException($"Script did not output '{expected}'.");
        }
    }
}
