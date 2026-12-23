using Ikemen.Core;
using Ikemen.Core.Replay;

internal static class ReplaySessionSettingsChecks
{
    private const string Config = "save/config.ini";
    private const string Motif = "data/ikemen1/system.def";
    private const string SystemScript = "external/script/main.lua";

    public static void KeepOverridesTemporary()
    {
        using var game = new FixtureDirectory();
        var plan = Open(game);
        var localOptions = new DesktopGameplayOptions(plan);
        localOptions.Adjust(DesktopGameplayOption.RoundTime, 1);
        var sourcePath = Path.Combine(game.Path, Config);
        var sourceBeforeReplay = File.ReadAllBytes(sourcePath);

        var replay = ReplaySessionSettings.Create(plan.Configuration, new PublicReplayHeader(host:
        [
            new("Options.Time", "7"),
            new("Options.Life", "127.5"),
            new("Options.AutoGuard", "True"),
            new("Input.SOCDResolution", "20"),
            new("Common.air2", "data/second.air, data/third.air"),
        ]));
        var replayPlan = plan with { Configuration = replay.Configuration };
        var options = new DesktopGameplayOptions(replayPlan);
        if (options.Get(DesktopGameplayOption.RoundTime) != 7 || options.LifePercentage != 127.5f
            || options.Get(DesktopGameplayOption.AutoGuard) != 1
            || replay.Configuration.GetValue("Input", "SOCDResolution") != "4"
            || replay.Configuration.GetValue("Common", "Air2") != "data/second.air, data/third.air"
            || replay.HostSettingIssues.Count != 0)
            throw new Exception("Replay gameplay overrides, typed values or normalization differ from the recorded settings.");

        if (localOptions.Get(DesktopGameplayOption.RoundTime) != 92 || localOptions.LifePercentage != 85
            || localOptions.Get(DesktopGameplayOption.AutoGuard) != 0
            || plan.Configuration.GetValue("Common", "Air2") != ""
            || !File.ReadAllBytes(sourcePath).SequenceEqual(sourceBeforeReplay))
            throw new Exception("A replay settings session changed live options or overwrote its INI.");

        replay.Configuration.Save(Path.Combine(game.Path, "save/export.ini"));
        var saved = DesktopStartup.Load(game.Path, ["-config", "save/export.ini"], persist: false);
        if (new DesktopGameplayOptions(saved).Get(DesktopGameplayOption.RoundTime) != 92
            || new DesktopGameplayOptions(saved).LifePercentage != 85)
            throw new Exception("Persisted settings include a replay's temporary options.");
        Console.WriteLine("PASS public replay applies temporary settings to the playback configuration and preserves live options and INI bytes");
    }

    public static void CompareStrictSettings()
    {
        using var game = new FixtureDirectory();
        var plan = Open(game);
        var live = plan.Configuration;
        ReplaySessionSettings.Create(live, new PublicReplayHeader(strict:
        [
            new("Config.Motif", Motif),
            new("Config.System", "outdated.lua"),
            new("Config.System", SystemScript),
            new("Netplay.RollbackNetcode", "0"),
            new("Video.FightAspectWidth", "-1"),
            new("Video.FightAspectHeight", "-1"),
            new("Video.GameWidth", "800"),
            new("Video.GameHeight", "600"),
            new("Future.StrictField", "x"),
        ], contentFingerprint: "opaque-fingerprint"));

        Reject(live, new PublicReplayHeader(strict: [new("Config.Motif", Motif.ToUpperInvariant())]),
            "Config.Motif", Motif, Motif.ToUpperInvariant());
        Reject(live, new PublicReplayHeader(strict: [new("Config.System", "custom.lua")]),
            "Config.System", SystemScript, "custom.lua");
        Reject(live, new PublicReplayHeader(strict: Aspect(16, 9)),
            "Video.FightAspect", "stage", "custom:16:9");
        ReplaySessionSettings.Create(live, new PublicReplayHeader(strict: [new("Video.FightAspectWidth", "16")]));

        var options = new DesktopGameplayOptions(plan);
        options.SetFightAspect(16, 9);
        ReplaySessionSettings.Create(live, new PublicReplayHeader(strict: Aspect(-32, 18)));
        Reject(live, new PublicReplayHeader(strict: Aspect(0, 0, 1920, 1080)),
            "Video.FightAspect", "custom:16:9", "resolution:16:9");

        options.SetFightAspect(0, 0);
        options.SetResolution(1280, 720);
        ReplaySessionSettings.Create(live, new PublicReplayHeader(strict: Aspect(0, 0, 1920, 1080)));
        Reject(live, new PublicReplayHeader(strict: Aspect(0, 0, 800, 600)),
            "Video.FightAspect", "resolution:16:9", "resolution:4:3");
        ReplaySessionSettings.Create(live, new PublicReplayHeader(strict: Aspect(0, 0)));
        Console.WriteLine("PASS public replay validates exact motif/system and effective fight aspect without requiring matching resolution, rollback or fingerprint");
    }

    private static IEnumerable<ReplaySetting> Aspect(int width, int height, int? gameWidth = null, int? gameHeight = null)
    {
        yield return new("Video.FightAspectWidth", width.ToString(System.Globalization.CultureInfo.InvariantCulture));
        yield return new("Video.FightAspectHeight", height.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (gameWidth.HasValue)
            yield return new("Video.GameWidth", gameWidth.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (gameHeight.HasValue)
            yield return new("Video.GameHeight", gameHeight.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    private static void Reject(DesktopConfiguration live, PublicReplayHeader header, string setting,
        string local, string recorded)
    {
        try
        {
            ReplaySessionSettings.Create(live, header);
        }
        catch (ReplayConfigurationMismatchException error) when (error.Setting == setting
            && error.LocalValue == local && error.RecordedValue == recorded)
        {
            return;
        }
        throw new Exception($"Expected replay mismatch {setting} ({local} / {recorded}).");
    }

    public static void ApplyBestEffort()
    {
        using var game = new FixtureDirectory();
        var live = Open(game).Configuration;
        var session = ReplaySessionSettings.Create(live, new PublicReplayHeader(host:
        [
            new("Options.Time", ""),
            new("Options.Life", "no"),
            new("Options.AutoGuard", "true"),
            new("Options.AutoGuard", "TrUE"),
            new("OPTIONS.GameSpeed", "19"),
            new("Options.Simul.Min", "5"),
            new("Arcade.team.AIramp.end", "16, invalid"),
            new("Arcade.arcade.AIramp.start", "8"),
            new("Common.states", ""),
            new("Future.HostOption", "1"),
        ]));
        var config = session.Configuration;
        if (config.GetValue("Options", "Time") != "91" || config.GetValue("Options", "Life") != "85"
            || config.GetValue("Options", "AutoGuard") != "1" || config.GetValue("Options", "GameSpeed") != "9"
            || config.GetValue("Options", "Simul.Max") != "5" || config.GetValue("Options", "Simul.Min") != "4"
            || config.GetValue("Arcade", "team.AIramp.end") != "16, 2"
            || config.GetValue("Arcade", "arcade.AIramp.start") != "8, 0"
            || config.GetValue("Common", "States") != "" || live.GetValue("Common", "States") == "")
            throw new Exception("Replay did not apply valid host settings and skip invalid scalar values in order.");
        if (!session.HostSettingIssues.SequenceEqual(new ReplayHostSettingIssue[]
        {
            new(new("Options.Life", "no"), ReplayHostSettingIssueKind.InvalidValue),
            new(new("Options.AutoGuard", "TrUE"), ReplayHostSettingIssueKind.InvalidValue),
            new(new("Arcade.team.AIramp.end", "16, invalid"), ReplayHostSettingIssueKind.InvalidValue),
            new(new("Future.HostOption", "1"), ReplayHostSettingIssueKind.UnknownPath),
        }))
            throw new Exception("Replay must distinguish unsupported paths from invalid known host values.");
        Console.WriteLine("PASS public replay keeps best-effort host assignments, normalization order and issue categories");
    }

    private static DesktopStartupPlan Open(FixtureDirectory game)
    {
        game.Write(Motif, "[Info]\nname = Replay test\n");
        game.Write(SystemScript, "-- fixture");
        game.Write(Config, "[Options]\nTime = 91\nLife = 85\nAutoGuard = 0\n");
        return DesktopStartup.Load(game.Path, [], persist: false);
    }
}
