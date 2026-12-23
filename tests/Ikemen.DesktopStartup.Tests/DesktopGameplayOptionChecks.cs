using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Replay;
using System.IO.Compression;

internal static class DesktopGameplayOptionChecks
{
    public static void Run()
    {
        using var game = new FixtureDirectory();
        using (var fixture = ZipFile.OpenRead(Path.Combine(AppContext.BaseDirectory, "duel.zip")))
        {
            foreach (var entry in fixture.Entries.Where(entry => !entry.FullName.EndsWith(".lua", StringComparison.Ordinal)))
            {
                string path = Path.Combine(game.Path, entry.FullName);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                entry.ExtractToFile(path);
            }
        }

        const string physicalConfig = "save/Gameplay.ini";
        string duelConfig = File.ReadAllText(Path.Combine(game.Path, "reference/config.ini"));
        string settings = duelConfig.Replace("Time = 99",
            "Time = 0\nDifficulty = 7\nMatch.Wins = 2\nMatch.MaxDrawGames = 0\nLife = 19.25\nCredits = 1\nQuickContinue = true\nGameSpeedStep = 7",
            StringComparison.Ordinal) + """

            [options]
            TIME = 0
            match.wins = 2
            [custom]
            caption = Keep this setting
            """;
        game.Write(physicalConfig, settings);
        string file = Path.Combine(game.Path, physicalConfig);
        var oldBytes = File.ReadAllBytes(file);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", plan => plan);
        CheckPlayerProfiles(game, duelConfig, modes);
        CheckStartupDifficulty(game, modes, physicalConfig, oldBytes);
        CheckStartupFramerate(game, modes, duelConfig);
        CheckStartupSpeed(game, modes);
        CheckStartupVideoSave(game, modes);
        CheckStartupAudioSave(game, modes);
        CheckOutOfRangeOptionReads(game, modes, duelConfig);
        string[] args = ["-config", physicalConfig, "-p1", "hit-confirm/robot", "-p2", "hit-confirm/robot",
            "-s", "robot-duel"];
        var startup = modes.Open(game.Path, args, persist: false);
        var options = new DesktopGameplayOptions(startup);
        var independent = new DesktopGameplayOptions(modes.Open(game.Path, args, persist: false));
        var originalResolution = options.Resolution;
        options.SetResolution(900, 500);
        options.SetFightAspect(5, 4);
        if (options.Resolution != (900, 500) || independent.Resolution != originalResolution
            || (startup.Video.GameWidth, startup.Video.GameHeight) != originalResolution)
            throw new Exception("Pending resolution must not change the running or independent game's video settings.");
        if (!startup.Video.StageModelsEnabled || !options.Adjust(DesktopGameplayOption.EnableModel, -1)
            || options.Get(DesktopGameplayOption.EnableModel) != 0 || !startup.Video.StageModelsEnabled
            || independent.Get(DesktopGameplayOption.EnableModel) != 1)
            throw new Exception("Editing Enable Model must leave the running and independent render settings intact.");

        if (!options.Adjust(DesktopGameplayOption.Difficulty, 1) || options.Adjust(DesktopGameplayOption.Difficulty, 1)
            || !options.Adjust(DesktopGameplayOption.RoundTime, -1) || options.Adjust(DesktopGameplayOption.RoundTime, -1)
            || !options.Adjust(DesktopGameplayOption.MatchWins, 1)
            || options.Adjust(DesktopGameplayOption.MaxDrawGames, -1) || !options.Adjust(DesktopGameplayOption.MaxDrawGames, 1)
            || !options.Adjust(DesktopGameplayOption.Life, -1) || options.Adjust(DesktopGameplayOption.Life, -1))
            throw new Exception("Menu increments and bounds must match the engine options.");

        AssertOptions(options, 8, -1, 3, 1);
        AssertOptions(independent, 7, 0, 2, 0);
        CheckContinuationOptions(options, independent);
        CheckGameSpeed(options, independent);
        CheckBgm(startup, options);
        if (options.Display(DesktopGameplayOption.Life) != "9.25%" || independent.Display(DesktopGameplayOption.Life) != "19.25%")
            throw new Exception("Life must display the effective percentage, including a legacy fractional value.");
        if (startup.Configuration.GetValue("options", "MATCH.WINS") != "3" || !File.ReadAllBytes(file).SequenceEqual(oldBytes))
            throw new Exception("The active game must see pending edits without persisting them.");

        var activeMatch = QuickVersusMatch.Load(startup);
        CheckFightAspect(options, independent, activeMatch.Definition.Stage);
        AssertLife(activeMatch.Definition, 12);
        AssertLife(activeMatch.Definition.Setup.Load(game.Path), 12);
        AssertLife(QuickVersusMatch.Load(modes.Open(game.Path, args, persist: false)).Definition, 25);
        AssertMatch(activeMatch, -1, 3, 1, 0);
        var overrides = new Dictionary<string, string>(startup.CommandLine)
        {
            ["-time"] = "4", ["-rounds"] = "1", ["-draws"] = "0", ["-p1.ai"] = "3",
        };
        AssertMatch(QuickVersusMatch.Load(startup, overrides), 240, 1, 0, 3);
        var replaySettings = ReplaySessionSettings.Create(startup.Configuration, new PublicReplayHeader(host:
            [new("Options.Time", "7"), new("Config.LegacyTime", "1")]));
        var replayMatch = QuickVersusMatch.Load(startup with { Configuration = replaySettings.Configuration });
        if (replayMatch.Definition.Setup.RoundTimeTicks != 479 ||
            QuickVersusMatch.Load(startup).Definition.Setup.RoundTimeTicks != -1)
            throw new Exception("A public replay must use its temporary LegacyTime rule and restore the local timer.");

        options.Save();
        var reloaded = modes.Open(game.Path, args, persist: false);
        var reloadedOptions = new DesktopGameplayOptions(reloaded);
        AssertOptions(reloadedOptions, 8, -1, 3, 1);
        if (reloadedOptions.Get(DesktopGameplayOption.Credits) != 99
            || reloadedOptions.Get(DesktopGameplayOption.QuickContinue) != 0)
            throw new Exception("The Arcade continuation options must survive save and restart.");
        if (reloadedOptions.Get(DesktopGameplayOption.BgmVolume) != 76)
            throw new Exception("The adjusted BGM level must survive explicit save and reopening.");
        if (reloadedOptions.Get(DesktopGameplayOption.GameSpeed) != 9 || reloadedOptions.MatchTicksPerSecond != 123)
            throw new Exception("The game speed and its authored step must survive save and restart.");
        if (reloadedOptions.FightAspect != (5, 4))
            throw new Exception("The configured matchup aspect must survive explicit save and restart.");
        if (reloadedOptions.Resolution != (900, 500)
            || (reloaded.Video.GameWidth, reloaded.Video.GameHeight) != (900, 500))
            throw new Exception("A restarted game must apply the explicitly saved resolution.");
        if (reloadedOptions.Get(DesktopGameplayOption.EnableModel) != 0 || reloaded.Video.StageModelsEnabled)
            throw new Exception("A restarted game must use the saved stage-model visibility setting.");
        var forcedWidth = modes.Open(game.Path, [..args, "-width", "1280"], persist: false);
        if (forcedWidth.Video.GameWidth != 1280 || new DesktopGameplayOptions(forcedWidth).Resolution != (900, 500))
            throw new Exception("A temporary launch override must not become the persisted resolution shown in Options.");
        AssertLife(QuickVersusMatch.Load(reloaded).Definition, 12);
        AssertMatch(QuickVersusMatch.Load(reloaded), -1, 3, 1, 0);
        if (Directory.EnumerateFiles(Path.GetDirectoryName(file)!).Count() != 1
            || reloaded.Configuration.GetValue("custom", "caption") != "Keep this setting")
            throw new Exception("Saving must update the selected file and retain other sections.");
        CheckFailedSave(game, startup);

        game.Write(physicalConfig, settings.Replace("Match.Wins = 2", "Match.Wins = 2147483647", StringComparison.Ordinal)
            .Replace("match.wins = 2", "match.wins = 2147483647", StringComparison.Ordinal));
        var legacy = new DesktopGameplayOptions(modes.Open(game.Path, args, persist: false));
        if (legacy.Get(DesktopGameplayOption.MatchWins) != int.MaxValue
            || legacy.Adjust(DesktopGameplayOption.MatchWins, 1) || !legacy.Adjust(DesktopGameplayOption.MatchWins, -1)
            || legacy.Get(DesktopGameplayOption.MatchWins) != int.MaxValue - 1)
            throw new Exception("A legacy value above the menu limit must decrease one step toward the range.");
        Console.WriteLine("PASS gameplay options update the active match, preserve CLI precedence and survive a selected INI save");
        CheckAutoGuard(game, modes, physicalConfig, settings, args);
        CheckSingleVsTeamLife(game, modes, physicalConfig, settings, args);
        CheckPointMeters(game, modes, physicalConfig, settings, args);
        CheckLanguageOption(game, modes, startup.MotifPath, physicalConfig, args);
        CheckNetplayOptions(game, modes, physicalConfig, settings, args);
        CheckTeamModeRules(game, modes, physicalConfig, settings, args);
    }

    private static void CheckStartupAudioSave(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes)
    {
        const string config = "timing/audio.ini";
        game.Write(config, """
            [Config]
            System = reference/match.lua
            Motif = reference/system.def
            [Sound]
            MasterVolume = 80
            """);
        string file = Path.Combine(game.Path, config);
        byte[] before = File.ReadAllBytes(file);
        DesktopGameplayOptions Options(params string[] args)
        {
            var options = new DesktopGameplayOptions(modes.Open(game.Path, ["-config", config, ..args], persist: false));
            options.ApplyStartupAudioOptions();
            return options;
        }
        string[][] bad = [["-setvolume"], ["-setvolume", "25.0"], ["-setvolume", "9223372036854775808"]];
        foreach (var args in bad)
        {
            bool caught = false;
            try { Options(args); }
            catch (InvalidDesktopLaunchOptionException error) when (error.Message.Contains("-setvolume", StringComparison.Ordinal))
            { caught = true; }
            if (!caught || !File.ReadAllBytes(file).SequenceEqual(before))
                throw new Exception($"Invalid startup volume {string.Join(' ', args)} must fail without saving.");
        }
        if (Options("-nosound", "-setvolume", "broken").Get(DesktopGameplayOption.MasterVolume) != 0 ||
            Options("-setvolume", "-nosound").Get(DesktopGameplayOption.MasterVolume) != 0 ||
            Options("-setvolume", " +25 ").Get(DesktopGameplayOption.MasterVolume) != 25 ||
            Options("-setvolume", "-unused", "ignored").Get(DesktopGameplayOption.MasterVolume) != 80)
            throw new Exception("Mute must win over invalid volume, and signed integers must remain valid.");
        var loud = Options("-setvolume", "125");
        if (loud.Get(DesktopGameplayOption.MasterVolume) != 125 || !File.ReadAllBytes(file).SequenceEqual(before))
            throw new Exception("Valid volume takes effect before an explicit save, without touching the initial disk state.");
        loud.Save();
        if (Options().Get(DesktopGameplayOption.MasterVolume) != 125)
            throw new Exception("An explicitly saved volume override must survive a flag-free relaunch.");
        var blank = Options("-setvolume", "");
        if (blank.Get(DesktopGameplayOption.MasterVolume) != 125)
            throw new Exception("Blank scalar options must leave the live volume untouched.");
        blank.Save();
        if (Options().Get(DesktopGameplayOption.MasterVolume) != 100)
            throw new Exception("An explicitly saved blank must fall back to the authored default on reload.");
        Console.WriteLine("PASS signed startup volume grammar, mute precedence, blank values and explicit save");
    }

    private static void CheckStartupVideoSave(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes)
    {
        const string config = "timing/video.ini";
        string file = Path.Combine(game.Path, config);
        game.Write(config, """
            [Config]
            System = reference/match.lua
            Motif = reference/system.def
            [Options]
            Time = 99
            [Video]
            GameWidth = 640
            GameHeight = 480
            WindowWidth = 800
            WindowHeight = 600
            Fullscreen = 1
            """);
        DesktopStartupPlan Open(params string[] args) =>
            modes.Open(game.Path, ["-config", config, ..args], persist: false);
        byte[] before = File.ReadAllBytes(file);
        string[][] rejected = [["-width"], ["-height", "0x180"], ["-width", "704.0"],
            ["-height", "9223372036854775808"]];
        foreach (var args in rejected)
        {
            bool caught = false;
            try { new DesktopGameplayOptions(Open(args)).ApplyStartupVideoOptions(); }
            catch (InvalidDesktopLaunchOptionException error) when (error.Message.Contains(args[0], StringComparison.Ordinal))
            { caught = true; }
            if (!caught || !File.ReadAllBytes(file).SequenceEqual(before))
                throw new Exception($"Invalid startup dimension {string.Join(' ', args)} must fail without saving.");
        }
        var plan = Open("-width", "+704", "-height", "396", "-windowed");
        var options = new DesktopGameplayOptions(plan);
        options.ApplyStartupVideoOptions();
        if (options.Resolution != (704, 396) || options.Get(DesktopGameplayOption.Fullscreen) != 0 ||
            (plan.Video.WindowWidth, plan.Video.WindowHeight) != (800, 600) ||
            !File.ReadAllBytes(file).SequenceEqual(before))
            throw new Exception("Live logical dimensions and fullscreen must not modify the startup save or physical sizing.");
        if (!options.Adjust(DesktopGameplayOption.RoundTime, -1))
            throw new Exception("The unrelated option should change.");
        options.Save();
        var reloaded = Open();
        if (reloaded.Configuration.GetValue("Video", "GameWidth") != "+704" ||
            (reloaded.Video.GameWidth, reloaded.Video.GameHeight) != (704, 396) ||
            (reloaded.Video.WindowWidth, reloaded.Video.WindowHeight) != (800, 600) ||
            reloaded.Video.Fullscreen ||
            new DesktopGameplayOptions(reloaded).Get(DesktopGameplayOption.RoundTime) != 98)
            throw new Exception("An explicit save must retain the stock live video overrides and formatting.");
        Console.WriteLine("PASS formal startup video overrides validate and persist only on explicit Options save");
    }

    private static void CheckStartupSpeed(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes)
    {
        const string config = "timing/speed.ini";
        game.Write(config, """
            [Config]
            System = reference/match.lua
            Motif = reference/system.def

            [Options]
            GameSpeed = 1
            GameSpeedStep = 5
            Time = 99

            [Debug]
            SpeedTest = 2
            """);
        DesktopGameplayOptions Open(params string[] args)
        {
            var options = new DesktopGameplayOptions(modes.Open(game.Path, ["-config", config, ..args], persist: false));
            options.ApplyStartupSpeed();
            return options;
        }

        var baseline = Open();
        if (baseline.GameSpeedLevel != 1 || baseline.MatchTicksPerSecond != 65)
            throw new Exception("The configured game speed must apply with no CLI flags.");
        var negative = Open("-speed", "-2");
        if (negative.GameSpeedLevel != -5 || negative.MatchTicksPerSecond != 35)
            throw new Exception("The stock negative speed flag maps through Lua before integer truncation.");
        if (!negative.Adjust(DesktopGameplayOption.RoundTime, -1)) throw new Exception("Could not reduce the round time.");
        negative.Save();
        var reloaded = Open();
        if (negative.MatchTicksPerSecond != 35 || reloaded.GameSpeedLevel != 1 ||
            reloaded.Get(DesktopGameplayOption.RoundTime) != 98)
            throw new Exception("Saving another option must not serialize a runtime-only game speed.");

        var speedtest = Open("-speedtest", "2", "-speed", "-2");
        if (speedtest.GameSpeedLevel != 12 || speedtest.MatchTicksPerSecond != 120 ||
            Open("-speed", "4", "-speedtest").GameSpeedLevel != 12 ||
            Open("-speed", "-.75").GameSpeedLevel != -3 ||
            Open("-speed", "10").GameSpeedLevel != 1)
            throw new Exception("The stock speedtest takes precedence, even when falling back to INI.");
        if (speedtest.Adjust(DesktopGameplayOption.GameSpeed, 1) ||
            !speedtest.Adjust(DesktopGameplayOption.GameSpeed, -1) || speedtest.GameSpeedLevel != 11)
            throw new Exception("A live level above 9 may move down but cannot move further up.");
        if (!negative.Adjust(DesktopGameplayOption.GameSpeed, 1) || negative.GameSpeedLevel != -4)
            throw new Exception("Editing Game Speed must start from the live override.");
        negative.Save();
        if (Open().GameSpeedLevel != -4) throw new Exception("Editing the same option must persist it.");
        Console.WriteLine("PASS launch speed precedence, live-only overrides and explicit Game Speed saves");
    }

    private static void CheckStartupFramerate(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes, string duelConfig)
    {
        const string configuration = "timing/Framerate.ini";
        game.Write(configuration, duelConfig.Replace("Framerate = 60", "Framerate = 75", StringComparison.Ordinal));
        string file = Path.Combine(game.Path, configuration);
        byte[] before = File.ReadAllBytes(file);
        (string? Value, int? Expected)[] cases =
        [
            (null, 75), ("", 75), ("water", 75), ("0", 75), ("-3", 75), ("120", 120), ("841", 841),
            ("1e2", 75), ("1.0e2", 100), ("0x78", 120), ("59.5", null),
            ("2147483648", 1), ("4294967416", 120), ("9223372036854775807", null)
        ];
        foreach (var (value, expected) in cases)
        {
            List<string> args = ["-config", configuration];
            if (value is not null)
            {
                args.Add("-framerate");
                if (value.Length > 0) args.Add(value);
            }

            var plan = modes.Open(game.Path, args, persist: false);
            var options = new DesktopGameplayOptions(plan);
            int baseLogicRate = options.MatchTicksPerSecond;
            int? actual;
            try
            {
                options.ApplyStartupFramerate();
                actual = options.MatchRenderFramerate();
            }
            catch (InvalidDesktopLaunchOptionException error) when (error.Message.Contains("-framerate"))
            {
                actual = null;
            }
            if (actual != expected || plan.Video.RenderFramerate != 75 || !File.ReadAllBytes(file).SequenceEqual(before)
                || options.MatchRenderFramerate(publicReplay: true) != 60 || options.MatchRenderFramerate(rollback: true) != 60
                || options.MatchTicksPerSecond != baseLogicRate)
                throw new Exception($"-framerate '{value}' leaked into the save, sync, or logic rate, or yielded {actual} instead of {expected}.");
        }
        Console.WriteLine($"PASS {cases.Length} stock render overrides use live battle presentation only");
    }

    private static void CheckStartupDifficulty(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes,
        string configuration, byte[] before)
    {
        (string? Value, int? Expected)[] cases =
        [
            (null, 7), ("4", 4), ("-8", 1), ("99", 8), ("4.5", null), ("", null), ("sand", null),
            ("4e0", null), ("0x4", 4), ("Inf", null), ("NaN", null), ("-0x4", null), ("0x1p2", null),
            (".5", 1), ("4.", 4), ("4.0e0", 4), ("010", 8), ("08", 8), ("0b100", null),
            ("+4", 4), (" 4 ", 4), ("1_0", null), ("999999999999999999999", null),
            ("+0x4", null), ("0.3", 1), ("8.1", 8), ("-.3", 1), ("0X-4", 1),
            ("0x1.0p2", 4), ("0x1.2p2", null), ("0x.1p-900", 1), ("4.0e999", null)
        ];
        foreach (var (value, expected) in cases)
        {
            List<string> args = ["-config", configuration];
            if (value is not null)
            {
                args.Add("-ailevel");
                if (value.Length > 0) args.Add(value);
            }

            var plan = modes.Open(game.Path, args, persist: false);
            var options = new DesktopGameplayOptions(plan);
            int? actual;
            try
            {
                options.ApplyStartupDifficulty();
                actual = options.Get(DesktopGameplayOption.Difficulty);
            }
            catch (InvalidDesktopLaunchOptionException error) when (error.Message.Contains("-ailevel"))
            {
                actual = null;
            }
            if (actual != expected)
                throw new Exception($"-ailevel '{value}': expected {expected}, got {actual}.");
            var unchanged = modes.Open(game.Path, ["-config", configuration], persist: false);
            if (new DesktopGameplayOptions(unchanged).Get(DesktopGameplayOption.Difficulty) != 7
                || !File.ReadAllBytes(Path.Combine(game.Path, configuration)).SequenceEqual(before))
                throw new Exception("-ailevel must not silently write the selected configuration.");
        }
        Console.WriteLine($"PASS {cases.Length} stock difficulty flag values, diagnostics and session-only changes");
    }

    private static void CheckPlayerProfiles(FixtureDirectory game, string duelConfig, DesktopGameModes<DesktopStartupPlan> modes)
    {
        const string config = "profile/Players.ini";
        game.Write(config, duelConfig.Replace("[Config]", "[Config]\nPlayers = 4", StringComparison.Ordinal) + """

            [Keys P4]
            x = F6
            [Joystick P4]
            Joystick = 7
            RumbleOn = 1
            """);
        var startup = modes.Open(game.Path, ["-config", config], persist: false);
        var options = new DesktopGameplayOptions(startup);
        if (startup.Configuration.GetValue("Keys_P4", "x") != "F6" ||
            startup.Configuration.JoypadRumbleProfile(4) != (7, true))
            throw new Exception("Space-separated input sections must reload as usable desktop profiles.");
        if (!options.Adjust(DesktopGameplayOption.Players, -1) || !options.Adjust(DesktopGameplayOption.Players, 1))
            throw new Exception("Players must allow both directions at the corresponding bounds.");
        options.Save();
        var restarted = modes.Open(game.Path, ["-config", config], persist: false);
        if (restarted.Configuration.GetValue("Keys_P4", "x") != "Not used" ||
            restarted.Configuration.JoypadRumbleProfile(4) != (3, false))
            throw new Exception("Reactivating a removed player must persist and reload their default mappings.");
        Console.WriteLine("PASS Players reads native spaced input sections and reloads regenerated mappings");
    }

    private static void CheckTeamModeRules(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes,
        string configPath, string initialSettings, string[] args)
    {
        string config = initialSettings.Replace("Time = 0", "Time = 7", StringComparison.Ordinal)
            .Replace("TIME = 0", "TIME = 7", StringComparison.Ordinal)
            .Replace("Match.Wins = 2", "Match.Wins = 5", StringComparison.Ordinal)
            .Replace("match.wins = 2", "match.wins = 5", StringComparison.Ordinal);
        game.Write(configPath, config + """

            [Options]
            Simul.Match.Wins = 3
            Tag.Match.Wins = 6
            Tag.TimeScaling = 0.25
            """);
        const string motifPath = "reference/system.def";
        game.Write(motifPath, File.ReadAllText(Path.Combine(game.Path, motifPath)) +
            "\n[Select Info]\nteammenu.itemname.order = single, simul, tag, turns\n");
        var startup = modes.Open(game.Path, args, persist: false);
        const string fighter = "chars/hit-confirm/robot.def";
        var menu = new MatchModeContext(1, 2) { Name = "freebattle" };
        var flags = new Dictionary<string, string>(startup.CommandLine);
        AssertRules(QuickVersusMatch.LoadSelected(startup, flags, default, menu, null, null,
            firstSimulPartners: [new(fighter, 1)], secondTagPartners: [new(fighter, 1), new(fighter, 2)]),
            firstWins: 6, secondWins: 3, framesPerCount: 90, timer: 630);

        var options = new DesktopGameplayOptions(startup);
        if (!options.Adjust(DesktopGameplayOption.SimulMatchWins, 1) ||
            !options.Adjust(DesktopGameplayOption.TagMatchWins, -1))
            throw new Exception("The authored default team win counts must adjust independently.");
        AssertRules(QuickVersusMatch.LoadSelected(startup, flags, default, menu, null, null,
            firstSimulPartners: [new(fighter, 1)], secondTagPartners: [new(fighter, 1), new(fighter, 2)]),
            firstWins: 5, secondWins: 4, framesPerCount: 90, timer: 630);
        AssertRules(QuickVersusMatch.LoadSelected(startup, flags, default, menu, null, null,
            secondSimulPartners: [new(fighter, 1)]),
            firstWins: 4, secondWins: 5, framesPerCount: 60, timer: 420);

        flags["-rounds"] = "4";
        flags["-time"] = "3";
        AssertRules(QuickVersusMatch.LoadSelected(startup, flags, default, menu, [new(fighter, 1)], null,
            secondTagPartners: [new(fighter, 1), new(fighter, 2)]),
            firstWins: 4, secondWins: 2, framesPerCount: 90, timer: 270);
        AssertRules(QuickVersusMatch.LoadSelected(startup, flags, default, null, [new(fighter, 1)], null,
            secondTagPartners: [new(fighter, 1), new(fighter, 2)]),
            firstWins: 4, secondWins: 2, framesPerCount: 180, timer: 540);
        Console.WriteLine("PASS team menu rules follow the opposing format, preserve round overrides, and apply the authored Tag clock");
        CheckKnockoutSettings(game, startup, options, menu, fighter);
        CheckTagTimeScalingConfig(game, modes, initialSettings, args, menu, fighter);
        CheckTeamSelectionBounds(startup, options);

        static void AssertRules(QuickVersusMatch match, int firstWins, int secondWins, int framesPerCount, int timer)
        {
            var opening = match.Definition.StartLive(783).StepIntro();
            if (opening.Round.WinIcons is not { } icons ||
                icons.Player1.RequiredWins != firstWins || icons.Player2.RequiredWins != secondWins ||
                match.Definition.Timing.FramesPerCount != framesPerCount || match.Definition.Timing.TimeLimit != timer)
                throw new Exception($"Expected team wins {firstWins}/{secondWins}, {framesPerCount} ticks per count, " +
                    $"timer {timer}; observed {opening.Round.WinIcons?.Player1.RequiredWins}/{opening.Round.WinIcons?.Player2.RequiredWins}, " +
                    $"{match.Definition.Timing.FramesPerCount} ticks per count, timer {match.Definition.Timing.TimeLimit}.");
        }
    }

    private static void CheckTagTimeScalingConfig(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes,
        string initialSettings, string[] args, MatchModeContext menu, string fighter)
    {
        const string configPath = "reference/tag-clock-scale.ini";
        foreach (var (factor, expected) in new[] { ("0", 60), ("0.5", 90), ("1", 120) })
        {
            game.Write(configPath, initialSettings + $"\n[Options]\nTag.TimeScaling = {factor}\n");
            var startup = modes.Open(game.Path, [..args, "-config", configPath], persist: false);
            var flags = new Dictionary<string, string>(startup.CommandLine) { ["-time"] = "1" };
            var selected = QuickVersusMatch.LoadSelected(startup, flags, default, menu,
                null, null, firstTagPartners: [new(fighter, 1)]);
            if (selected.Definition.Timing.FramesPerCount != expected ||
                selected.Definition.Timing.TimeLimit != expected)
                throw new Exception($"Menu Tag scale {factor} should give {expected} ticks for one count.");
            Console.WriteLine($"T37 TAG MENU|{factor}|{selected.Definition.Timing.FramesPerCount}|{selected.Definition.Timing.TimeLimit}");
        }
    }

    private static void CheckKnockoutSettings(FixtureDirectory game, DesktopStartupPlan startup,
        DesktopGameplayOptions options, MatchModeContext menu, string fighter)
    {
        const string directory = "chars/hit-confirm/";
        const string probe = directory + "team-option-ko.def";
        game.Write(probe, File.ReadAllText(Path.Combine(game.Path, fighter))
            .Replace("st = moves.cns", "st = team-option-ko.cns", StringComparison.Ordinal));
        game.Write(directory + "team-option-ko.cns", File.ReadAllText(Path.Combine(game.Path, directory + "moves.cns")) + """

            [Statedef -2]
            [State -2, Knock out only the selected leader]
            type = LifeSet
            trigger1 = RoundState = 2
            value = 0
            """);
        var flags = new Dictionary<string, string>(startup.CommandLine) { ["-p1"] = probe };
        AssertLoss(tag: false, expected: true);
        AssertLoss(tag: true, expected: false);
        if (!options.Adjust(DesktopGameplayOption.SimulLoseOnKo, -1) ||
            !options.Adjust(DesktopGameplayOption.TagLoseOnKo, 1))
            throw new Exception("Both KO toggles must update their respective team rules.");
        AssertLoss(tag: false, expected: false);
        AssertLoss(tag: true, expected: true);
        Console.WriteLine("PASS live Simul and Tag KO toggles determine whether losing one member ends the round");

        void AssertLoss(bool tag, bool expected)
        {
            var definition = QuickVersusMatch.LoadSelected(startup, flags, default, menu, null, null,
                firstSimulPartners: tag ? null : [new(fighter, 1)], firstTagPartners: tag ? [new(fighter, 1)] : null).Definition;
            var match = definition.Start(783);
            bool defeated = false, settled = false;
            for (int frame = 0; frame < 20; frame++)
            {
                var state = match.Step(new(frame, InputBits.None, InputBits.None));
                defeated |= state.Player1.Life == 0 && state.Partners is [{ Life: > 0 }];
                settled |= state.Round.Finish == RoundFinish.Knockout;
            }
            if (!defeated || settled != expected)
                throw new Exception($"{(tag ? "Tag" : "Simul")} should {(expected ? "end" : "continue")} after its leader falls (leader defeated = {defeated}, round settled = {settled}).");
        }
    }

    private static void CheckTeamSelectionBounds(DesktopStartupPlan startup, DesktopGameplayOptions options)
    {
        Check("simul", DesktopGameplayOption.SimulMinimum, DesktopGameplayOption.SimulMaximum, 2, 4);
        Check("tag", DesktopGameplayOption.TagMinimum, DesktopGameplayOption.TagMaximum, 2, 4);
        Check("turns", DesktopGameplayOption.TurnsMinimum, DesktopGameplayOption.TurnsMaximum, 1, 8);
        Console.WriteLine("PASS team-size settings respect absolute bounds and each other and update the next selection");

        void Check(string id, DesktopGameplayOption minimum, DesktopGameplayOption maximum, int floor, int ceiling)
        {
            while (options.Get(minimum) > floor)
                if (!options.Adjust(minimum, -1)) throw new Exception($"Cannot decrease the {id} minimum toward {floor}.");
            while (options.Get(maximum) < ceiling)
                if (!options.Adjust(maximum, 1)) throw new Exception($"Cannot increase the {id} maximum toward {ceiling}.");
            if (options.Adjust(minimum, -1) || options.Adjust(maximum, 1))
                throw new Exception($"The {id} team size crossed its authored bounds.");
            var allowed = ScreenpackTeamMenu.Load(startup, "freebattle", 1).Modes.Single(mode => mode.Id == id);
            if (allowed.Minimum != floor || allowed.Maximum != ceiling)
                throw new Exception($"The next {id} selection must see the current team size.");
            while (options.Get(minimum) < ceiling)
                if (!options.Adjust(minimum, 1)) throw new Exception($"Cannot raise the {id} minimum to its maximum.");
            if (options.Adjust(minimum, 1) || options.Adjust(maximum, -1))
                throw new Exception($"The {id} team size crossed the opposing limit.");
        }
    }

    private static void CheckNetplayOptions(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes,
        string configPath, string initialSettings, string[] args)
    {
        game.Write(configPath, initialSettings + "\n[Netplay]\nListenPort = 7500\nRollbackNetcode = true\nRollback.FrameDelay = 11\n");
        string file = Path.Combine(game.Path, configPath);
        var original = File.ReadAllBytes(file);
        const DesktopGameplayOption delay = DesktopGameplayOption.RollbackFrameDelay;
        const DesktopGameplayOption mode = DesktopGameplayOption.RollbackNetcode;
        DesktopGameplayOptions Open() => new(modes.Open(game.Path, args, persist: false));
        var live = Open();
        if (live.ListenPort != 7500 || live.TrySetListenPort(0) || live.TrySetListenPort(65536)
            || live.ListenPort != 7500 || !live.TrySetListenPort(65535))
            throw new Exception("The netplay port must accept only ports from 1 through 65535.");
        if (live.Get(delay) != 11 || live.Adjust(delay, 1) || !live.Adjust(delay, -1) || live.Get(delay) != 10
            || live.Adjust(delay, 1))
            throw new Exception("A loaded delay above 10 can step down but cannot increase.");
        for (int i = 0; i < 10; i++)
            if (!live.Adjust(delay, -1))
                throw new Exception("Rollback delay must allow every decrement into the supported range.");
        if (live.Get(delay) != 0 || live.Adjust(delay, -1) || !live.Adjust(mode, -1) || live.Get(mode) != 0)
            throw new Exception("The delay floor and the netcode toggle must work independently.");

        var reopened = Open();
        if (reopened.ListenPort != 7500 || reopened.Get(delay) != 11 || reopened.Get(mode) != 1
            || !File.ReadAllBytes(file).SequenceEqual(original))
            throw new Exception("Netplay changes must remain in this running game until they are saved.");
        live.Save();
        reopened = Open();
        if (reopened.ListenPort != 65535 || reopened.Get(delay) != 0 || reopened.Get(mode) != 0)
            throw new Exception("The saved port, delay and netcode must reload together.");
        Console.WriteLine("PASS netplay settings preserve native bounds, live edits and explicit persistence");
    }

    private static void CheckSingleVsTeamLife(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes,
        string configPath, string initialSettings, string[] args)
    {
        const DesktopGameplayOption option = DesktopGameplayOption.SingleVsTeamLife;
        game.Write(configPath, initialSettings + "\n[Options]\nTeam.SingleVsTeamLife = 299.25\n");
        string file = Path.Combine(game.Path, configPath);
        var original = File.ReadAllBytes(file);
        var startup = modes.Open(game.Path, args, persist: false);
        var options = new DesktopGameplayOptions(startup);
        if (options.Display(option) != "299.25%" || !options.Adjust(option, 1)
            || options.Display(option) != "309.25%" || options.Adjust(option, 1))
            throw new Exception("Single VS Team Life must preserve a fractional value and check the upper bound before stepping.");

        AssertLife(QuickVersusMatch.Load(startup).Definition, 25);
        for (int step = 0; step < 30; step++)
            if (!options.Adjust(option, -1))
                throw new Exception("Single VS Team Life must step down toward the lower bound.");
        if (options.Display(option) != "9.25%" || options.Adjust(option, -1))
            throw new Exception("Single VS Team Life must stop decreasing after crossing the lower bound.");

        if (!File.ReadAllBytes(file).SequenceEqual(original)
            || new DesktopGameplayOptions(modes.Open(game.Path, args, persist: false)).Display(option) != "299.25%")
            throw new Exception("A fresh game must read the saved Single VS Team Life until the session explicitly saves.");
        options.Save();
        var restarted = modes.Open(game.Path, args, persist: false);
        if (new DesktopGameplayOptions(restarted).Display(option) != "9.25%")
            throw new Exception("The selected Single VS Team Life fraction must survive save and restart.");
        AssertLife(QuickVersusMatch.Load(restarted).Definition, 25);
        Console.WriteLine("PASS Single VS Team Life preserves fractional steps and saves explicitly without changing Single vs Single life");
    }

    private static void CheckAutoGuard(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes,
        string configPath, string initialSettings, string[] args)
    {
        game.Write(configPath, initialSettings.Replace("Credits = 1", "Credits = 1\nAutoGuard = 0", StringComparison.Ordinal));
        string stage = Path.Combine(game.Path, "stages/robot-duel.def");
        File.WriteAllText(stage, File.ReadAllText(stage)
            .Replace("p1startx = -52", "p1startx = -17", StringComparison.Ordinal)
            .Replace("p2startx = 52", "p2startx = 17", StringComparison.Ordinal));
        var startup = modes.Open(game.Path, [..args, "-time", "99"], persist: false);
        var options = new DesktopGameplayOptions(startup);
        var input = Enumerable.Range(0, 20)
            .Select(tick => new TwoPlayerInputFrame(tick, tick == 3 ? InputBits.A : InputBits.None, InputBits.None))
            .ToArray();
        bool Guarded(MatchDefinition definition)
        {
            var match = definition.Start(783);
            return input.SelectMany(frame => match.Step(frame).Contacts).First().Guarded;
        }

        string file = Path.Combine(game.Path, configPath);
        var original = File.ReadAllBytes(file);
        if (Guarded(QuickVersusMatch.Load(startup).Definition) || !options.Adjust(DesktopGameplayOption.AutoGuard, 1))
            throw new Exception("The neutral defender must take the hit with Auto-Guard disabled.");
        var enabled = QuickVersusMatch.Load(startup).Definition;
        if (!Guarded(enabled) || !original.SequenceEqual(File.ReadAllBytes(file)))
            throw new Exception("The next match must use session Auto-Guard before its INI is saved.");

        string recording = Path.Combine(game.Path, "auto-guard.replay.json");
        DiagnosticReplay.Write(recording, enabled, 783, input);
        if (!Guarded(DiagnosticReplay.Read(recording).LoadDefinition(game.Path)))
            throw new Exception("Replaying a match must retain its session Auto-Guard choice.");
        options.Save();
        if (!Guarded(QuickVersusMatch.Load(modes.Open(game.Path, [..args, "-time", "99"], persist: false)).Definition))
            throw new Exception("Saving and reopening the game must retain Auto-Guard.");
        Console.WriteLine("PASS active Auto-Guard changes neutral hit results before save and survives replay and restart");
    }

    private static void CheckPointMeters(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes,
        string configPath, string initialSettings, string[] args)
    {
        game.Write(configPath, initialSettings.Replace("Credits = 1", "Credits = 1\nDizzy = 0\nGuardBreak = 0",
            StringComparison.Ordinal));
        string fighter = Path.Combine(game.Path, "chars/hit-confirm/fighter.cmd");
        File.AppendAllText(fighter, """

            [Statedef -2]
            [State -2, Apply authored dizziness]
            type = DizzyPointsSet
            trigger1 = RoundState = 2
            value = 48
            [State -2, Apply authored guard damage]
            type = GuardPointsSet
            trigger1 = RoundState = 2
            value = 32
            """);
        var startup = modes.Open(game.Path, [..args, "-time", "99"], persist: false);
        var options = new DesktopGameplayOptions(startup);
        var input = new TwoPlayerInputFrame(0, InputBits.None, InputBits.None);
        var config = Path.Combine(game.Path, configPath);
        var original = File.ReadAllBytes(config);

        void Check(MatchDefinition definition, bool dizzy, bool guard)
        {
            var fighter = definition.Start(783).Step(input).Player1;
            if (dizzy ? fighter.StunMeter is not { Points: 48 } : fighter.StunMeter is not null || fighter.Hit.DizzyPoints <= 48)
                throw new Exception("Dizzy must independently govern both the points and the visible meter.");
            if (guard ? fighter.GuardMeter is not { Points: 32 } : fighter.GuardMeter is not null || fighter.Hit.GuardPoints <= 32)
                throw new Exception("Guard Break must independently govern both the points and the visible meter.");
        }

        Check(QuickVersusMatch.Load(startup).Definition, dizzy: false, guard: false);
        options.Adjust(DesktopGameplayOption.Dizzy, 1);
        Check(QuickVersusMatch.Load(startup).Definition, dizzy: true, guard: false);
        options.Adjust(DesktopGameplayOption.Dizzy, 1);
        options.Adjust(DesktopGameplayOption.GuardBreak, -1);
        Check(QuickVersusMatch.Load(startup).Definition, dizzy: false, guard: true);
        options.Adjust(DesktopGameplayOption.Dizzy, 1);
        var enabled = QuickVersusMatch.Load(startup).Definition;
        Check(enabled, dizzy: true, guard: true);
        if (!original.SequenceEqual(File.ReadAllBytes(config)))
            throw new Exception("Changing either meter before Save and Return touched the INI.");

        string recording = Path.Combine(game.Path, "point-meters.replay.json");
        DiagnosticReplay.Write(recording, enabled, 783, [input]);
        Check(DiagnosticReplay.Read(recording).LoadDefinition(game.Path), dizzy: true, guard: true);
        options.Save();
        var reloaded = modes.Open(game.Path, [..args, "-time", "99"], persist: false);
        Check(QuickVersusMatch.Load(reloaded).Definition, dizzy: true, guard: true);
        Console.WriteLine("PASS active Dizzy and Guard Break are independent and survive diagnostic replay and restart");
    }

    private static void CheckGameSpeed(DesktopGameplayOptions options, DesktopGameplayOptions independent)
    {
        const DesktopGameplayOption speed = DesktopGameplayOption.GameSpeed;
        for (int i = 0; i < 9; i++)
            if (!options.Adjust(speed, -1)) throw new Exception("Game Speed could not reach Slow 9.");
        if (options.Adjust(speed, -1) || options.MatchTicksPerSecond != 1)
            throw new Exception("Game Speed must honor its lower bound and one-tick rate floor.");
        for (int i = 0; i < 18; i++)
            if (!options.Adjust(speed, 1)) throw new Exception("Game Speed could not reach Fast 9.");
        if (options.Adjust(speed, 1) || options.MatchTicksPerSecond != 123 || independent.MatchTicksPerSecond != 60)
            throw new Exception("Game Speed must use the configured step and leave an independent game unchanged.");

        // Logical step counts from the pinned System.tickFrame and System.addFrameTime, on a 60 Hz host.
        CheckClock(15, 60, [1, 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0]);
        CheckClock(60, 60, [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1]);
        CheckClock(105, 60, [1, 1, 1, 2, 2, 2, 1, 2, 2, 2, 1, 2]);
        CheckClock(1, 60, [1, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);
        CheckClock(60, 30, [1, 0, 1, 0, 2, 0, 2, 0, 2, 0, 2, 0]);
        CheckClock(60, 120, [1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1]);
        CheckClock(123, 72, [1, 1, 1, 2, 2, 3, 2, 1, 2, 2, 3, 2]);
        Console.WriteLine("PASS original Game Speed bounds, authored step, and logical pacing across presentation rates");
    }

    private static void CheckOutOfRangeOptionReads(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes, string duelConfig)
    {
        const string configPath = "overflow-options.ini";
        try
        {
            string large = duelConfig + "\n[Sound]\nMasterVolume = 3000000000\n[Options]\nLife = 1000000000000\n";
            game.Write(configPath, large);
            var options = new DesktopGameplayOptions(modes.Open(game.Path, ["-config", configPath], persist: false));
            if (options.Get(DesktopGameplayOption.MasterVolume) != int.MaxValue ||
                options.Get(DesktopGameplayOption.Life) != int.MaxValue)
                throw new Exception("Out-of-range finite gameplay options must clamp to Int32 bounds instead of throwing OverflowException.");

            string negative = duelConfig + "\n[Sound]\nMasterVolume = -3000000000\n[Options]\nLife = -1000000000000\n";
            game.Write(configPath, negative);
            var negOptions = new DesktopGameplayOptions(modes.Open(game.Path, ["-config", configPath], persist: false));
            if (negOptions.Get(DesktopGameplayOption.MasterVolume) != int.MinValue ||
                negOptions.Get(DesktopGameplayOption.Life) != int.MinValue)
                throw new Exception("Negative out-of-range finite gameplay options must clamp to int.MinValue.");

            string normal = duelConfig + "\n[Sound]\nMasterVolume = 125\n[Options]\nLife = 150\n";
            game.Write(configPath, normal);
            var normalOptions = new DesktopGameplayOptions(modes.Open(game.Path, ["-config", configPath], persist: false));
            if (normalOptions.Get(DesktopGameplayOption.MasterVolume) != 125 ||
                normalOptions.Get(DesktopGameplayOption.Life) != 150)
                throw new Exception("In-range gameplay options must keep their exact values.");
            Console.WriteLine("PASS FC-05 DesktopGameplayOptions.Get clamps out-of-range values and preserves in-range values");
        }
        finally
        {
            string path = Path.Combine(game.Path, configPath);
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static void CheckClock(int logicRate, int presentationRate, int[] expected)
    {
        var clock = new DesktopMatchClock(logicRate, presentationRate);
        foreach (int wanted in expected)
        {
            int ticks = 0;
            int presentations = clock.BeginHostTick(60);
            for (int i = 0; i < presentations; i++)
            {
                do { if (clock.LogicPending) ticks++; }
                while (!clock.EndPass());
            }
            if (ticks != wanted)
                throw new Exception($"Game Speed clock {logicRate}:{presentationRate} wanted {wanted} ticks, got {ticks}.");
        }
    }

    private static void CheckBgm(DesktopStartupPlan startup, DesktopGameplayOptions options)
    {
        const DesktopGameplayOption bgm = DesktopGameplayOption.BgmVolume;
        var configuration = startup.Configuration;
        if (options.Display(bgm) != "75%" ||
            Math.Abs(configuration.BackgroundMusicGain(50) - Math.Pow(2, -2.75)) > 1e-12 ||
            configuration.BackgroundMusicGain(-10) != 0 ||
            configuration.BackgroundMusicGain(0) != 0 ||
            configuration.BackgroundMusicGain(300) != configuration.BackgroundMusicGain(100))
            throw new Exception("Original BGM gain uses its signed file volume and authored cap.");
        for (int step = 0; step < 75; step++)
            if (!options.Adjust(bgm, -1)) throw new Exception("BGM could not reach zero.");
        if (options.Adjust(bgm, -1) || configuration.BackgroundMusicGain(100) != 0)
            throw new Exception("Zero BGM sets exact silence at the lower menu bound.");
        for (int step = 0; step < 100; step++)
            if (!options.Adjust(bgm, 1)) throw new Exception("BGM could not reach full volume.");
        if (options.Adjust(bgm, 1) || configuration.BackgroundMusicGain(100) != 2)
            throw new Exception("BGM gain retains the original upper exponent clamp.");
        for (int step = 0; step < 24; step++) options.Adjust(bgm, -1);
        if (options.Display(bgm) != "76%") throw new Exception("The BGM row reports its pending value.");
        Console.WriteLine("PASS original BGM volume bounds, file cap, signed silence, and exponential gain");
    }

    private static void CheckLanguageOption(FixtureDirectory game, DesktopGameModes<DesktopStartupPlan> modes,
        string motifPath, string configPath, string[] args)
    {
        var stock = new ScreenpackLanguageOption(modes.Open(game.Path, args, persist: false));
        if (stock.Display != "English" || stock.Adjust(1) || stock.Adjust(-1))
            throw new Exception("English is the only choice when the Screenpack declares no extra languages.");

        File.AppendAllText(Path.Combine(game.Path, motifPath), "\n[Languages]\npt = Português\nfr = Français\n"
            + "[fr.Languages]\nfr = Français (France)\n");
        game.Write(configPath, $"[Config]\nSystem = reference/match.lua\nMotif = {motifPath}\nLanguage = system\n");
        var startup = modes.Open(game.Path, args, persist: false, systemLocale: "en-US");
        var menu = new ScreenpackLanguageOption(startup);
        if (menu.Display != "system" || !menu.Adjust(-1) || menu.Display != "Português"
            || !menu.Adjust(1) || menu.Display != "English" || !menu.Adjust(1) || menu.Display != "Français")
            throw new Exception("Language choices must use ordered, wrapped codes and Screenpack display names.");
        string file = Path.Combine(game.Path, configPath);
        if (startup.Language != "en" || !File.ReadAllText(file).Contains("Language = system", StringComparison.Ordinal))
            throw new Exception("A pending language should leave the loaded theme and saved file in their startup states.");

        new DesktopGameplayOptions(startup).Save();
        var reloaded = modes.Open(game.Path, args, persist: false, systemLocale: "en-US");
        if (reloaded.Language != "fr" || new ScreenpackLanguageOption(reloaded).Display != "Français (France)")
            throw new Exception("Restart must load the saved language and its localized Screenpack names.");
        Console.WriteLine("PASS Screenpack language options wrap, load localized labels and apply after saving and reopening");
    }

    private static void CheckFightAspect(DesktopGameplayOptions options, DesktopGameplayOptions independent, MatchStage originalStage)
    {
        if (options.FightAspect != (5, 4) || independent.FightAspect == options.FightAspect)
            throw new Exception("The next match must see its own pending aspect without changing an independent game.");
        var temple = originalStage with { Width = 320, Height = 240, GroundLine = 200, OverdrawLow = 0, CutHigh = 35, CutLow = 25 };
        if (FightAspect.Resolve((-1, -1), 16f / 9, temple) != new FightAspect(4f / 3, 0)
            || FightAspect.Resolve((0, 0), 16f / 9, temple) != new FightAspect(16f / 9, 34.500004f)
            || FightAspect.Resolve(options.FightAspect, 16f / 9, temple) != new FightAspect(1.25f, -16f))
            throw new Exception("Stage, Default, and Custom must use the reference viewport ratio and vertical camera correction.");
    }

    private static void CheckContinuationOptions(DesktopGameplayOptions options, DesktopGameplayOptions independent)
    {
        if (options.Get(DesktopGameplayOption.Credits) != 1 || options.Get(DesktopGameplayOption.QuickContinue) != 1
            || !options.Adjust(DesktopGameplayOption.Credits, -1) || options.Adjust(DesktopGameplayOption.Credits, -1)
            || options.Get(DesktopGameplayOption.Credits) != 0 || !options.Adjust(DesktopGameplayOption.QuickContinue, -1)
            || options.Get(DesktopGameplayOption.QuickContinue) != 0 || independent.Get(DesktopGameplayOption.QuickContinue) != 1)
            throw new Exception("The current game must read boolean Quick Continue and accept zero Credits.");
        for (int step = 0; step < 99; step++)
            if (!options.Adjust(DesktopGameplayOption.Credits, 1))
                throw new Exception("Credits must increase one at a time through 99.");
        if (options.Get(DesktopGameplayOption.Credits) != 99 || options.Adjust(DesktopGameplayOption.Credits, 1))
            throw new Exception("Credits must stop increasing at the original upper bound.");
    }

    private static void AssertLife(MatchDefinition definition, int expected)
    {
        var frame = definition.StartLive(1).StepIntro();
        if (frame.Player1.Life != expected || frame.Player1.MaximumLife != expected
            || frame.Player2.Life != expected || frame.Player2.MaximumLife != expected)
            throw new Exception($"Expected {expected}/{expected} life for both fighters, got " +
                $"{frame.Player1.Life}/{frame.Player1.MaximumLife} and {frame.Player2.Life}/{frame.Player2.MaximumLife}.");
    }

    private static void CheckFailedSave(FixtureDirectory game, DesktopStartupPlan startup)
    {
        const string blocked = "occupied.ini";
        game.Write(blocked + "/marker", "keep");
        var entries = Directory.EnumerateFileSystemEntries(game.Path).ToHashSet();
        try
        {
            new DesktopGameplayOptions(startup with { ConfigPath = blocked }).Save();
            throw new Exception("A failed settings save must be reported to the caller.");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!entries.SetEquals(Directory.EnumerateFileSystemEntries(game.Path))
                || File.ReadAllText(Path.Combine(game.Path, blocked, "marker")) != "keep")
                throw new Exception("A failed settings save must retain existing data and clean up its temporary file.");
        }
    }

    private static void AssertOptions(DesktopGameplayOptions options, int difficulty, int time, int wins, int draws)
    {
        if (options.Get(DesktopGameplayOption.Difficulty) != difficulty || options.Get(DesktopGameplayOption.RoundTime) != time
            || options.Get(DesktopGameplayOption.MatchWins) != wins || options.Get(DesktopGameplayOption.MaxDrawGames) != draws)
            throw new Exception("Unexpected effective gameplay options.");
    }

    private static void AssertMatch(QuickVersusMatch match, int time, int wins, int draws, float player1Ai)
    {
        if (match.Definition.Timing.TimeLimit != time || match.Definition.Setup.MatchWins != wins
            || match.Definition.Setup.MaxDraws != draws || match.Player1.AiLevel != player1Ai)
            throw new Exception("Quick Versus did not use the effective gameplay settings.");
    }
}
