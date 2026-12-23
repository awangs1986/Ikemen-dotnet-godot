using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class CommandAuthorChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string dir = "chars/hit-confirm";
        const string author = dir + "/cmd-author.def";
        const string target = dir + "/cmd-target.def";
        string template = File.ReadAllText(Path.Combine(game, setup.Player1));
        string commands = File.ReadAllText(Path.Combine(game, dir, "fighter.cmd"));
        WriteActor(author, "Alias41", true);
        WriteActor(target, "target_only", false);

        foreach (string argument in new[] { "Alias41", "alias41", "target_only", "absent" })
        {
            File.WriteAllText(Path.Combine(game, dir, "cmd-validate.zss"), $$"""
                [Statedef -4]
                if GameTime = 7 {
                    let enabled = (Player(2), Command != "{{argument}}");
                    PrintToConsole { text: "accepted %d"; params: $enabled; }
                }
                """);
            try
            {
                var match = (setup with { Player1 = author, Player2 = target }).Load(game).Start(783);
                for (int n = 0; n < 4; n++) match.Step(new(n, default, default));
                if (argument != "Alias41" || match.ConsoleHistory is not ["accepted 1"])
                    throw new InvalidOperationException($"Unexpected command accepted or evaluated: {argument}");
            }
            catch (StateCompileException ex) when (argument != "Alias41" && ex.Diagnostic.SourceLine == 3 &&
                ex.Diagnostic.Message.Contains("Command doesn't exist: " + argument, StringComparison.Ordinal))
            {
                // Compile-time rejection, not a false value returned during execution.
            }
        }
        Console.WriteLine("PASS Command validates names case-sensitively in the author table before redirection");

        void WriteActor(string path, string name, bool script)
        {
            string cmd = Path.GetFileNameWithoutExtension(path) + ".cmd";
            File.WriteAllText(Path.Combine(game, dir, cmd), commands + $"\n[Command]\nname = \"{name}\"\ncommand = z\n");
            string def = template.Replace("cmd = fighter.cmd", "cmd = " + cmd);
            if (script) def = def.Replace("st4 = round.cns", "st4 = round.cns\nst5 = cmd-validate.zss");
            File.WriteAllText(Path.Combine(game, path), def);
        }
    }
}
