using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class OrdinaryCommandBankChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string folder = "chars/hit-confirm";
        const string author = folder + "/command-bank-author.def";
        const string subject = folder + "/command-bank-subject.def";
        string definition = File.ReadAllText(Path.Combine(game, original.Player1));
        string baseCommands = File.ReadAllText(Path.Combine(game, folder, "fighter.cmd"));
        // No SelfCommand anywhere: ordinary Command must independently opt into
        // maintaining borrowed histories, even before the transfer occurs.
        WriteCommand("author", "x, z");
        WriteCommand("subject", "b");
        File.WriteAllText(Path.Combine(game, folder, "command-bank.zss"), """
            [Statedef -4]
            if GameTime = 8 {
                TargetAdd { playerid: (P2, ID); }
                TargetState { value: 7498; }
            }

            [Statedef 7498; type: S; movetype: I; physics: N;]
            DisplayToClipboard {
                text: "%d %d %d";
                params: Command = "history41", Command != "history41", Command = "history41";
            }
            """);

        foreach (bool modern in new[] { false, true })
        {
            string actor = modern ? definition.Replace("[Info]", "[Info]\nikemenversion = 1.0.0") : definition;
            File.WriteAllText(Path.Combine(game, author), actor
                .Replace("cmd = fighter.cmd", "cmd = command-bank-author.cmd")
                .Replace("st4 = round.cns", "st4 = round.cns\nst5 = command-bank.zss"));
            File.WriteAllText(Path.Combine(game, subject), actor
                .Replace("cmd = fighter.cmd", "cmd = command-bank-subject.cmd"));
            var match = (original with { Player1 = author, Player2 = subject }).Load(game).StartLive(783);
            for (int tick = 0; tick < 7; tick++) Step(match);
            Step(match, InputBits.X);
            var midpoint = match.CaptureSnapshot();
            Check(Step(match, InputBits.Z), modern ? "0 1 0" : "1 0 1");
            Check(Step(midpoint.Restore(), InputBits.B), modern ? "1 0 1" : "0 1 0");
            Check(Step(midpoint.Restore(), InputBits.Z), modern ? "0 1 0" : "1 0 1");
            // Repeated reads in one state must not spend a buffered command;
            // the same state on the adjacent tick must not replay it either.
            Check(Step(midpoint.Restore()), "0 1 0");
            Check(Step(match), "0 1 0");
        }
        Console.WriteLine("PASS legacy Command borrows author history across TargetState and restores sequences independently of modern Command");

        void WriteCommand(string role, string keys) =>
            File.WriteAllText(Path.Combine(game, folder, $"command-bank-{role}.cmd"),
                $"[Command]\nname = \"history41\"\ncommand = {keys}\ntime = 8\nbuffer.time = 1\n\n" + baseCommands);
    }

    private static CombatFrame Step(FightingMatch match, InputBits second = InputBits.None) =>
        match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, InputBits.None, second));

    private static void Check(CombatFrame frame, string expected)
    {
        if (frame.Player2.State != 7498 || frame.Player2.DebugClipboard is not [var result] || result != expected)
            throw new Exception($"Command state {frame.Player2.State}, expected '{expected}', got " +
                $"'{frame.Player2.DebugClipboard?.FirstOrDefault()}'.");
    }
}
