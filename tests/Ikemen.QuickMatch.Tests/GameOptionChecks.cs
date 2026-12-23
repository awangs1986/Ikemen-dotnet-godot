using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Replay;

internal static class GameOptionChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string config = "reference/game-option.ini";
        const string probe = "chars/hit-confirm/game-option.def";
        string settings = File.ReadAllText(Path.Combine(game, "reference/config.ini"))
            .Replace("[Options]", "[Options]\nDifficulty = 32\nTeam.PowerShare = 1\nTurns.Recovery.Bonus = 17.25\nBogus = 51")
            .Replace("[Config]", "[Config]\nWindowTitle = 1234")
            .Replace("BootLoadingMode = 0", "BootLoadingMode = 2");
        File.WriteAllText(Path.Combine(game, config), settings + """

            [Sound]
            SampleRate = 123
            PanningRange = 83.5

            [Input]
            ControllerStickSensitivity = 0.25

            [Joystick_P2]
            Joystick = 5
            RumbleOn = 1
            """);
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = game-option.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/game-option.zss"), """
            [StateDef -4]
            DisplayToClipboard {
                text: "%d:%d:%d:%.2f:%.2f:%.2f:%d:%d:%d:%d:%d:%d:%d:%d|%T:%T:%T|%d";
                params: GameOption(OPTIONS.Difficulty), GameOption(Options.GameSpeed),
                    (Player(2), GameOption(Options.Team.PowerShare)), GameOption(Options.Turns.Recovery.Bonus),
                    GameOption(Sound.PanningRange), GameOption(Input.ControllerStickSensitivity),
                    GameOption(Sound.SampleRate), GameOption(Video.GameWidth), GameOption(Joystick_P2.Joystick),
                    GameOption(joystick_p2.rumbleon), GameOption(Config.WindowTitle), GameOption(Options.Bogus),
                    GameOption(Arcade.arcade.AIramp.start), GameOption(Common.States),
                    GameOption(Options.Time), GameOption(Options.Team.PowerShare), GameOption(Sound.PanningRange),
                    GameOption(Config.BootLoadingMode);
            }
            """);

        var standalone = (setup with { Player1 = probe, Config = config }).Load(game);
        Check(standalone, "8:0:1:17.25", 2);

        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", startup => startup);
        var plan = modes.Open(game, ["-config", config, "-s", setup.Stage, "-p1", "hit-confirm/game-option.def",
            "-p2", "hit-confirm/robot.def", "-speed", "3", "-ailevel", "4"], persist: false);
        var options = new DesktopGameplayOptions(plan);
        options.ApplyStartupDifficulty();
        options.ApplyStartupSpeed();
        var desktop = QuickVersusMatch.Load(plan).Definition;

        // Host fields override the saved INI. Local-only Sound/Video fields are
        // visible to the script but the replay must not be allowed to overwrite them.
        var session = ReplaySessionSettings.Create(plan.Configuration, new PublicReplayHeader(host:
            [new("Options.Team.PowerShare", "0"), new("Options.Turns.Recovery.Bonus", "11.5"),
             new("Options.Difficulty", "6"), new("Config.BootLoadingMode", "1"), new("Sound.PanningRange", "1")]));
        if (session.HostSettingIssues is not [{ Kind: ReplayHostSettingIssueKind.UnknownPath,
                Setting.Path: "Sound.PanningRange" }])
            throw new InvalidOperationException("GameOption changed the public replay host field set.");
        var replayPlan = plan with { Configuration = session.Configuration };
        var replay = QuickVersusMatch.Load(replayPlan).Definition;
        options.Adjust(DesktopGameplayOption.Difficulty, 1);
        Check(desktop, "4:3:1:17.25", 0);
        Check(replay, "6:3:0:11.50", 1);
        Check(QuickVersusMatch.Load(plan).Definition, "5:3:1:17.25", 0);
        if (plan.BootLoadingMode != 2 || replayPlan.BootLoadingMode != 1 ||
            !File.ReadAllText(Path.Combine(game, config)).Contains("BootLoadingMode = 2"))
            throw new InvalidOperationException("CLI loading policy leaked into startup, replay or persistent configuration.");
        Console.WriteLine("PASS GameOption typed script queries, normalization, redirected lookup and session isolation");

        static void Check(MatchDefinition definition, string prefix, int bootMode)
        {
            var match = definition.Start(783);
            var saved = match.CaptureSnapshot();
            foreach (var instance in new[] { match, saved.Restore() })
            {
                var frame = instance.Step(new(instance.NextFrame, default, default));
                string expected = prefix + $":83.50:0.25:44100:320:5:1:0:0:0:0|int32:int32:float32|{bootMode}";
                if (frame.Player1.DebugClipboard is not [var row] || row != expected)
                    throw new InvalidOperationException($"Expected {expected}, got {string.Join(", ", frame.Player1.DebugClipboard ?? [])}");
            }
        }
    }
}
