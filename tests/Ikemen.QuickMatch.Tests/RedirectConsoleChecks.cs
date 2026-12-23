using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class RedirectConsoleChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/redirect-console.def";
        const string config = "reference/redirect-console.ini";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = redirect-console.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/redirect-console.zss"), """
            [Statedef -4]
            if !IsHelper && PlayerNo = 1 && RoundState = 2 && InputTime(w) = 1 {
                DisplayToClipboard {
                    text: "%d:%d:%d:%d:%d";
                    params: RoundTime, ID, StateNo, (Player(2), ID), (Player(2), StateNo);
                }
                let h = (Player(2), Helper((Var(56) := Var(56) + 71), (Var(56) := Var(56) + 1)),
                    Var(Var(57) := Var(57) + 1));
                let p = (Parent, ID);
                let t = (Target, ID);
                let a = (EnemyNear(8), ID);
                let b = (PlayerIndex(8), ID);
                PrintToConsole {
                    text: "MISS:%T:%T:%T:%T:%T:%d:%d:%d:%d:%d:%d:%d";
                    params: $h, $p, $t, $a, $b, Var(56), Var(57), ParentExist, PlayerNoExist(4),
                        PlayerIndexExist(8), HelperIndexExist(9), P3Name = "nobody";
                }
            }
            """);
        foreach (int rows in new[] { 15, 2, 0 })
        {
            var initial = File.ReadAllText(Path.Combine(game, setup.Config!));
            File.WriteAllText(Path.Combine(game, config), initial + $"\n[Debug]\nConsoleRows = {rows}\n");
            var match = (setup with { Player1 = actor, Player2 = setup.Player1, Config = config }).Load(game).Start(783);
            var fork = match.CaptureSnapshot().Restore();
            var output = Console.Out;
            using var buffer = new StringWriter();
            const string undefined = "main.UndefinedFormatter";
            string marker = $"MISS:{undefined}:{undefined}:{undefined}:{undefined}:{undefined}:72:0:0:0:0:0:0";
            try
            {
                Console.SetOut(buffer);
                var frame = fork.Step(new(fork.NextFrame, InputBits.W, InputBits.None));
                if (frame.Player1.DebugClipboard is not [var identity] ||
                    identity.Split(':') is not [var tick, var id, var state, var peerId, var peerState])
                    throw new InvalidOperationException("Missing actor identity at controller time.");
                string prefix = $"{tick}: WARNING: Robot Duelist ({id}) in state {state}: ";
                string[] expected = [
                    $"{tick}: WARNING: Robot Duelist ({peerId}) in state {peerState}: has no helper with ID 71 and index 72",
                    prefix + "has no parent",
                    prefix + "has no target with hit ID -1 and index 0",
                    prefix + "has no nearest enemy: 8",
                    prefix + "found no player with index: 8",
                    marker
                ];
                if (!fork.ConsoleHistory.SequenceEqual(expected.TakeLast(rows)) || match.ConsoleHistory.Count != 0)
                    throw new InvalidOperationException($"ConsoleRows={rows} redirect history: {string.Join(" / ", fork.ConsoleHistory)}");
            }
            finally { Console.SetOut(output); }
            var lines = buffer.ToString().Split(Environment.NewLine);
            if (lines.Any(line => line.Contains(": WARNING:")) ||
                !lines.Where(line => line.StartsWith("MISS:", StringComparison.Ordinal)).SequenceEqual([marker]))
                throw new InvalidOperationException($"ConsoleRows={rows} unexpected redirect stdout: {buffer}");
        }
        Console.WriteLine("PASS Failed redirect diagnostics, selected actor, single evaluation, short-circuit, capacity and fork isolation");
    }
}
