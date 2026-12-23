using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SelfCommandChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string folder = "chars/hit-confirm";
        const string author = folder + "/self-command-author.def";
        const string subject = folder + "/self-command-subject.def";
        string definition = File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0.0");
        File.WriteAllText(Path.Combine(game, author), definition
            .Replace("cmd = fighter.cmd", "cmd = self-command-author.cmd")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = self-command.zss"));
        File.WriteAllText(Path.Combine(game, subject), definition.Replace("cmd = fighter.cmd", "cmd = self-command-subject.cmd"));
        string baseCommands = File.ReadAllText(Path.Combine(game, folder, "fighter.cmd"));
        WriteCommand("self-command-author", "x, z");
        WriteCommand("self-command-subject", "y");
        File.WriteAllText(Path.Combine(game, folder, "self-command.zss"), """
            [Statedef -4]
            if GameTime = 8 {
                TargetAdd { playerid: (P2, ID); }
                TargetState { value: 7160; }
            }

            [Statedef 7160; type: S; movetype: I; physics: N;]
            DisplayToClipboard { text: "%d %d %d"; params: SelfCommand = "bank_probe",
                SelfCommand != "bank_probe", Command = "bank_probe"; }
            """);

        var match = (original with { Player1 = author, Player2 = subject }).Load(game).StartLive(783);
        for (int tick = 0; tick < 7; tick++) Step(match);
        Step(match, InputBits.X);
        var midpoint = match.CaptureSnapshot();
        Check(Step(match, InputBits.Z), "1 0 0");
        Check(Step(midpoint.Restore(), InputBits.Y), "0 1 1");
        Check(Step(midpoint.Restore(), InputBits.Z), "1 0 0");
        Check(Step(match), "0 1 0");
        Console.WriteLine("PASS SelfCommand samples the subject with the executing state's command table and restores partial sequences independently");

        void WriteCommand(string basename, string keys) =>
            File.WriteAllText(Path.Combine(game, folder, basename + ".cmd"),
                baseCommands + $"\n[Command]\nname = \"bank_probe\"\ncommand = {keys}\ntime = 8\nbuffer.time = 1\n");
    }

    private static CombatFrame Step(FightingMatch match, InputBits second = InputBits.None) =>
        match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, InputBits.None, second));

    private static void Check(CombatFrame frame, string expected)
    {
        if (frame.Player2.State != 7160 || frame.Player2.DebugClipboard is not [var result] || result != expected)
            throw new Exception($"SelfCommand state {frame.Player2.State}, expected '{expected}', got " +
                $"'{frame.Player2.DebugClipboard?.FirstOrDefault()}'.");
    }
}
