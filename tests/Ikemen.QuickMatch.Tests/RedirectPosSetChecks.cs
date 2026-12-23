using Ikemen.Core.Combat;

internal static class RedirectPosSetChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        string folder = Path.GetDirectoryName(original.Player1)!;
        string source = File.ReadAllText(Path.Combine(game, original.Player1));
        string second = Path.Combine(folder, "posset-wide.def");
        File.WriteAllText(Path.Combine(game, second), source.Replace("localcoord = 320,240", "localcoord = 640,480"));
        const string checks = """
             DisplayToClipboard { text: "%.0f %.0f %.0f %.0f %d | %T:%d %T:%v %T:%v"; params: (Player(2), Pos X), (Player(2), Pos Y),
                 (Player(2), Pos Z), (Player(2), GroundLevel), Var(49), GroundAngle, Cond(GroundAngle = 0, 71, 72),
                 (Player(2), GroundAngle), (Player(2), GroundAngle), (PlayerID(99999), GroundAngle), (PlayerID(99999), GroundAngle); }
             """;
        File.WriteAllText(Path.Combine(game, folder, "posset-redirect.zss"), """
             [Statedef -4]
             GroundLevelOffset { redirectid: (Player(2), ID); value: -6; }
             PosSet { redirectid: (Player(2), ID); x: 42; y: (Player(2), Pos X) - 50; z: (Player(2), Pos Y) + 13; }
             PosSet { redirectid: 99999; x: Var(49) := 99; }
             """ + "\n" + checks);
        File.WriteAllText(Path.Combine(game, folder, "posset-redirect.cns"), """
             [Statedef -4]
             [State -4, Offset]
             type = GroundLevelOffset
             trigger1 = 1
             redirectid = (Player(2), ID)
             value = -6
             [State -4, Move]
             type = PosSet
             trigger1 = 1
             redirectid = (Player(2), ID)
             x = 42
             y = (Player(2), Pos X) - 50
             z = (Player(2), Pos Y) + 13
             [State -4, Missing]
             type = PosSet
             trigger1 = 1
             redirectid = 99999
             x = Var(49) := 99
             [State -4, Inspect]
             type = DisplayToClipboard
             trigger1 = 1
             text = "%.0f %.0f %.0f %.0f %d | %T:%d %T:%v %T:%v"
             params = (Player(2), Pos X), (Player(2), Pos Y), (Player(2), Pos Z), (Player(2), GroundLevel), Var(49), GroundAngle, Cond(GroundAngle = 0, 71, 72), (Player(2), GroundAngle), (Player(2), GroundAngle), (PlayerID(99999), GroundAngle), (PlayerID(99999), GroundAngle)
             """);
        foreach (string extension in new[] { "zss", "cns" })
        {
            string first = Path.Combine(folder, $"posset-{extension}.def");
            File.WriteAllText(Path.Combine(game, first), source.Replace("st4 = round.cns", $"st4 = round.cns\nst5 = posset-redirect.{extension}"));
            var match = (original with { Player1 = first, Player2 = second }).Load(game).Start(1907);
            var firstFrame = Step(match);
            Check(firstFrame);
            var fork = match.CaptureSnapshot().Restore();
            var next = Step(match);
            var restored = Step(fork);
            Check(next);
            Check(restored);
            if (next.Player2.Position != restored.Player2.Position || next.Player1.Position != restored.Player1.Position)
                throw new InvalidOperationException("PosSet changed after restoring the same snapshot.");
            Console.WriteLine($"PASS {extension.ToUpperInvariant()} PosSet redirect uses target local coordinates, ordered axes and missing-target short circuit");
        }
        static CombatFrame Step(FightingMatch match) => match.Step(new(match.NextFrame, default, default));
        static void Check(CombatFrame frame)
        {
            const string expected = "42 -8 5 -6 0 | float32:71 float32:0 main.UndefinedFormatter:(Undefined)";
            if (frame.Player1.DebugClipboard is not [expected] || frame.Player1.Position.X >= 0)
                throw new InvalidOperationException($"Unexpected redirected PosSet at {frame.Tick}: {string.Join(", ", frame.Player1.DebugClipboard ?? [])}");
        }
    }
}
