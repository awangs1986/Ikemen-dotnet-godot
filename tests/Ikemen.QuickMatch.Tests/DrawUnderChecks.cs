using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class DrawUnderChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string first = Path.Combine(folder, "draw-under.def");
        string source = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, first),
            source.Replace("st4 = round.cns", "st4 = round.cns\nst5 = draw-under.zss"));
        File.WriteAllText(Path.Combine(game, folder, "draw-under.zss"), """
            [Statedef -4]
            if InputTime(m) = 1 {
                AfterImage { time: 12; length: 6; timegap: 1; framegap: 1; }
                AssertSpecial { flag: DrawUnder; }
            }
            if InputTime(x) = 1 {
                AssertSpecial { redirectid: (P2, ID); flag: DrawUnder; }
                AssertSpecial { flag: DrawUnder; }
                AssertSpecial { flag: DrawUnder; enabled: 0; }
            }
            DisplayToClipboard {
                text: "%d:%d";
                params: IsAsserted(DrawUnder), (P2, IsAsserted(DrawUnder));
            }
            """);

        var match = (setup with { Player1 = first }).Load(game).Start(783);
        Step(match, InputBits.M, true, false);
        var saved = match.CaptureSnapshot();
        Continue(match);
        Continue(saved.Restore());
        Console.WriteLine("PASS DrawUnder per-actor flag, query, reset, redirected application and recorded trail replay");

        static void Continue(FightingMatch session)
        {
            var second = Step(session, InputBits.None, false, false);
            var third = Step(session, InputBits.X, false, true);
            if (second.AfterImages is not [{ DrawUnder: true }, ..] ||
                third.AfterImages is not [{ DrawUnder: false }, { DrawUnder: true }, ..])
                throw new InvalidOperationException("AfterImage must retain each sample's original under pass.");
            Step(session, InputBits.None, false, false);
        }

        static FighterFrame Step(FightingMatch session, InputBits input, bool first, bool second)
        {
            var frame = session.Step(new(session.NextFrame, input, InputBits.None));
            string expected = $"{(first ? 1 : 0)}:{(second ? 1 : 0)}";
            if (frame.Player1.DrawUnder != first || frame.Player2.DrawUnder != second ||
                frame.Player1.DebugClipboard is not [var text] || text != expected)
                throw new InvalidOperationException($"DrawUnder at {frame.Tick}: expected {expected}, got " +
                    $"{frame.Player1.DrawUnder}:{frame.Player2.DrawUnder} / {string.Join(" ", frame.Player1.DebugClipboard ?? [])}.");
            return frame.Player1;
        }
    }
}
