using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class MotifOverlayChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/motif-overlay.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = motif-overlay.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/motif-overlay.zss"), """
            [StateDef -4]
            DisplayToClipboard { text: "%d:%d:%d|%d:%d:%d";
                params: MotifState(challenger), MotifState(menu), MotifState(hiscore),
                    (P2, MotifState(challenger)), (P2, MotifState(menu)), (P2, MotifState(hiscore)); }
            """);
        var match = (setup with { Player1 = actor }).Load(game).Start(783);
        Step(match, "0:0:0");
        match.MotifActivity.Challenger = true;
        var branch = match.CaptureSnapshot();
        Step(match, "1:0:0");
        match.MotifActivity.Challenger = false;
        match.MotifActivity.Menu = true;
        Step(match, "0:1:0");
        // Exercise the script channel in isolation. The normal host does not
        // invent combat ticks while paused or on a detached ranking screen.
        var separate = branch.Restore();
        Step(separate, "1:0:0");
        separate.MotifActivity.Challenger = false;
        separate.MotifActivity.Hiscore = true;
        Step(separate, "0:0:1");
        Step(match, "0:1:0");
        match.MotifActivity.Menu = false;
        Step(match, "0:0:0");
        Step(branch.Restore(), "1:0:0");
        Console.WriteLine("PASS MotifState Challenger/Menu/Hiscore read live match signals across redirection and independent restores");

        static void Step(FightingMatch run, string expected)
        {
            var frame = run.Step(new(run.NextFrame, InputBits.None, InputBits.None));
            if (frame.Player1.DebugClipboard is not [var row] || row != expected + "|" + expected)
                throw new Exception($"Expected {expected} in both contexts, got {frame.Player1.DebugClipboard?.FirstOrDefault()}.");
        }
    }
}
