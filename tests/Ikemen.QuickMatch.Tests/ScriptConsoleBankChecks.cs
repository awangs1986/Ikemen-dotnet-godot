using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ScriptConsoleBankChecks
{
    internal static void Run(string game, string fighter)
    {
        const string home = "chars/hit-confirm/console-bank-home.def";
        const string donor = "chars/hit-confirm/console-bank-donor.def";
        string template = File.ReadAllText(Path.Combine(game, fighter));
        const string isolated = """
            [Info]
            name = "Console Bank Fixture"
            mugenversion = 1.0
            localcoord = 320,240

            [Files]
            cmd = console-bank.cmd
            cns = body.cns
            st = console-bank-idle.cns
            stcommon = common.cns
            anim = robot.air
            sprite = robot.sff
            """;
        string commands = File.ReadAllText(Path.Combine(game, "chars/hit-confirm/fighter.cmd"));
        int statesStart = commands.IndexOf("[Statedef -1]", StringComparison.OrdinalIgnoreCase);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/console-bank.cmd"), commands[..statesStart]);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/console-bank-idle.cns"), """
            [Statedef 0]
            type = S
            movetype = I
            physics = N
            anim = 0
            ctrl = 1
            velset = 0,0
            """);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/console-bank-donor.zss"), """
            [Statedef 4880; type: S; movetype: I; physics: N; ctrl: 0;]
            if Time = 1 {
                PrintToConsole { text: "donor"; }
                SelfState { value: 4881; continue: 1; }
                PrintToConsole { text: "obsolete caller %d"; params: (Var(13) := Var(13) + 53); }
                LifeSet { value: Var(13); }
            }
            """);

        // A command definition alone contributes no string. Robot's later CMD states
        // contribute their trigger strings, so the same authored index resolves to tap_a.
        (string Name, string Definition, bool HasDestinationText, string[] Expected)[] cases =
        [
            ("unallocated index", isolated, false, ["donor", "home"]),
            ("clipboard text index", isolated, true, ["donor", "home", "active bank 53"]),
            ("command trigger index", template, false, ["donor", "home", "tap_a"]),
        ];
        foreach (var (name, definition, hasDestinationText, expected) in cases)
        {
            File.WriteAllText(Path.Combine(game, home),
                definition.Replace("stcommon = common.cns", "st5 = console-bank-home.zss\nstcommon = common.cns"));
            File.WriteAllText(Path.Combine(game, donor),
                definition.Replace("stcommon = common.cns", "st5 = console-bank-donor.zss\nstcommon = common.cns"));
            string filler = hasDestinationText
                ? "if 0 { DisplayToClipboard { text: \"active bank %d\"; params: 0; } }"
                : "";
            File.WriteAllText(Path.Combine(game, "chars/hit-confirm/console-bank-home.zss"), $$"""
                [Statedef -4]
                if InputTime(a) = 1 { SelfState { value: 4880; readplayerid: (P2, ID); } }

                [Statedef 4881; type: S; movetype: I; physics: N; ctrl: 0;]
                if Time = 0 { PrintToConsole { text: "home"; } }
                {{filler}}
                """);
            var match = MatchDefinition.Load(game, home, donor, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            using var console = new StringWriter();
            var previous = Console.Out;
            CombatFrame frame;
            try
            {
                Console.SetOut(console);
                for (int tick = 0; tick < 2; tick++)
                    match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                match.Step(new(match.NextFrame, InputBits.A, InputBits.None));
                frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                for (int tick = 0; tick < 4 && frame.Player1.Life != 53; tick++)
                    frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            }
            finally { Console.SetOut(previous); }

            string[] observed = console.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
            if (!observed.SequenceEqual(expected) || frame.Player1.Life != 53 || frame.Player1.State != 4881)
                throw new InvalidOperationException($"Console state ownership ({name}) expected [{string.Join(", ", expected)}], " +
                    $"got [{string.Join(", ", observed)}], life {frame.Player1.Life}, state {frame.Player1.State}.");
        }
        Console.WriteLine("PASS PrintToConsole uses the active state's string bank after a continued SelfState");
    }
}
