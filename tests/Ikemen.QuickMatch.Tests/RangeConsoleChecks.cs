using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class RangeConsoleChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/range-console.def";
        const string config = "reference/range-console.ini";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = range-console.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/range-console.zss"), """
            [Statedef -4]
            if !IsHelper && PlayerNo = 1 && RoundState = 2 {
                if InputTime(w) > 0 {
                    DisplayToClipboard {
                        text: "%d:%d:%d:%d:%d";
                        params: RoundTime, ID, StateNo, (Player(2), ID), (Player(2), StateNo);
                    }
                }
                if InputTime(w) = 1 {
                    SaveState {}
                    Var(2700) := 91;
                    VarRangeSet { first: 200; last: 2698; value: 21; }
                    PrintToConsole { text: "SHORT:%d:%d:%d"; params: Var(2698), Var(2699), Var(2700); }
                }
                if InputTime(w) = 2 {
                    VarRangeSet { first: 200; last: 2699; value: 22; }
                    PrintToConsole { text: "EXACT:%d:%d"; params: Var(2699), Var(2700); }
                }
                if InputTime(w) = 3 {
                    VarRangeSet { first: 200; last: 2700; value: 0; }
                    PrintToConsole { text: "ERASE:%d:%d"; params: Var(2699), Var(2700); }
                }
                if InputTime(w) = 4 {
                    VarRangeSet { first: 200; last: 2700; value: 0; }
                    PrintToConsole { text: "SPARSE:%d"; params: Var(2700); }
                }
                if InputTime(w) = 5 {
                    VarRangeSet { redirectid: (Player(2), ID); first: 300; last: 2800; fvalue: 3.25; }
                    PrintToConsole { text: "REDIRECT:%.2f:%.2f"; params: (Player(2), FVar(2799)), (Player(2), FVar(2800)); }
                }
                if InputTime(w) = 6 {
                    VarRangeSet { redirectid: (Player(2), ID); first: 0; last: 2147483647; fvalue: 0; }
                    PrintToConsole { text: "FULL:%.2f"; params: (Player(2), FVar(2799)); }
                }
                if InputTime(m) = 1 { LoadState {} }
                if InputTime(x) > 0 { PrintToConsole { text: "TAIL:%d"; params: InputTime(x); } }
                if InputTime(y) = 1 {
                    ScoreAdd { value: 2.75; }
                    ScoreAdd { value: 1000001.5; }
                    PrintToConsole {
                        text: "%v %g %G %v %v %.9g %.2f %v";
                        params: Score, 1000000.0, -12000000.0, 999999.5, 1000000, Score, Score, 1000000000.0;
                    }
                }
            }
            """);

        foreach (int rows in new[] { 15, 2, 0 })
        {
            string initial = File.ReadAllText(Path.Combine(game, setup.Config!));
            // Also verify the default when [Debug] is absent.
            File.WriteAllText(Path.Combine(game, config), rows == 15 ? initial : initial + $"\n[Debug]\nConsoleRows = {rows}\n");
            var definition = (setup with { Player1 = actor, Player2 = setup.Player1, Config = config }).Load(game);
            var match = definition.Start(783);
            var expected = new List<string>();
            string[] markers = ["SHORT:21:0:91", "EXACT:22:91", "ERASE:0:91", "SPARSE:0", "REDIRECT:3.25:0.00", "FULL:0.00"];
            var output = Console.Out;
            using var buffer = new StringWriter();
            try
            {
                Console.SetOut(buffer);
                if (rows == 15)
                {
                    var probe = definition.Start(783);
                    probe.Step(new(probe.NextFrame, InputBits.Y, InputBits.None));
                    if (probe.ConsoleHistory is not ["1.00000425e+06 1e+06 -1.2E+07 999999.5 1000000 1000004.25 1000004.25 1e+09"])
                        throw new InvalidOperationException("Unexpected console format: " + string.Join("|", probe.ConsoleHistory));
                }
                Read(0);
                var first = match.ConsoleHistory;
                var fork = match.CaptureSnapshot().Restore();
                for (int i = 1; i < markers.Length; ++i) Read(i);
                if (!first.SequenceEqual(markers.Take(Math.Min(rows, 1))) ||
                    !fork.ConsoleHistory.SequenceEqual(first) || definition.Start(783).ConsoleHistory.Count != 0)
                    throw new InvalidOperationException("Console leaked into another instance, snapshot or saved view.");
                fork.Step(new(fork.NextFrame, InputBits.X, InputBits.None));
                if (rows > 0 && fork.ConsoleHistory.Last() != "TAIL:1")
                    throw new InvalidOperationException("Restored actor wrote into the wrong console.");
                Check();

                var request = match.Step(new(match.NextFrame, InputBits.M, InputBits.None));
                var restored = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                if (restored.Tick >= request.Tick)
                    throw new InvalidOperationException("Expected a real script checkpoint restore.");
                Check();
                for (int i = 1; i <= 16; i++)
                {
                    match.Step(new(match.NextFrame, InputBits.X, InputBits.None));
                    expected.Add($"TAIL:{i}");
                    Check();
                }
            }
            finally { Console.SetOut(output); }
            string printed = buffer.ToString();
            if (printed.Contains("VarRangeSet limit", StringComparison.Ordinal) ||
                !printed.Split(Environment.NewLine).Where(line => markers.Contains(line)).SequenceEqual(markers))
                throw new InvalidOperationException($"ConsoleRows={rows} altered script stdout or printed a range warning.");

            void Read(int index)
            {
                var frame = match.Step(new(match.NextFrame, InputBits.W, InputBits.None));
                if (frame.Player1.DebugClipboard is not [var identity] || identity.Split(':') is not [var tick, var id, var state, var peerId, var peerState])
                    throw new InvalidOperationException("Missing receiver identity at the controller tick.");
                if (index is 1 or 2 or 4)
                {
                    if (index == 4) (id, state) = (peerId, peerState);
                    expected.Add($"{tick}: WARNING: Robot Duelist ({id}) in state {state}: VarRangeSet limit reached after setting 2500 variables");
                }
                expected.Add(markers[index]);
                Check();
            }

            void Check()
            {
                if (!match.ConsoleHistory.SequenceEqual(expected.TakeLast(rows)))
                    throw new InvalidOperationException($"ConsoleRows={rows}: {string.Join(" / ", match.ConsoleHistory)}");
            }
        }
        Console.WriteLine("PASS VarRangeSet cap diagnostics, print ordering, eviction, instance and checkpoint isolation");
    }
}
