using Ikemen.Core;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;

internal static class NetplaySessionSettingsChecks
{
    private const string Config = "save/config.ini";
    private const string Motif = "data/ikemen1/system.def";
    private const string SystemScript = "external/script/main.lua";

    // Captured by the original collectSyncSettings with the embedded v1.0.0 INI,
    // pinned Go revision 81c6da71d689625e20db79586815b695da00dd6d.
    private static readonly ReplaySetting[] StockStrict = ReadSettings("""
        Config.Motif=data/ikemen1/system.def
        Config.System=external/script/main.lua
        Netplay.RollbackNetcode=1
        Video.FightAspectHeight=-1
        Video.FightAspectWidth=-1
        Video.GameHeight=720
        Video.GameWidth=1280
        """);

    private static readonly ReplaySetting[] StockHost = ReadSettings("""
        Arcade.AI.Ramping=1
        Arcade.AI.RandomColor=0
        Arcade.AI.SurvivalColor=1
        Arcade.arcade.AIramp.end=4, 2
        Arcade.arcade.AIramp.start=2, 0
        Arcade.survival.AIramp.end=16, 4
        Arcade.survival.AIramp.start=0, -3
        Arcade.team.AIramp.end=3, 2
        Arcade.team.AIramp.start=1, 0
        Common.air=data/common.air
        Common.cmd=data/common.cmd
        Common.const=data/common.const
        Common.fx=data/gofx/gofx.def
        Common.lua=loop()
        Common.modules=
        Common.states=data/functions.zss, data/action.zss, data/demo.zss, data/dizzy.zss, data/guardbreak.zss, data/score.zss, data/system.zss, data/tag.zss, data/training.zss
        Config.AfterImageMax=512
        Config.BootLoadingMode=0
        Config.EscOpensMenu=1
        Config.ExplodMax=512
        Config.HelperMax=56
        Config.LegacyTime=0
        Config.PaletteMax=100
        Config.Players=4
        Config.ProjectileMax=256
        Config.TextMax=128
        Config.TurnsLoading=0
        Config.VsScreenLoading=0
        Config.ZoomActive=1
        Debug.ForceStageAutoZoom=0
        Debug.ForceStageZoomin=0
        Debug.ForceStageZoomout=0
        Input.ButtonAssist=1
        Input.PauseExitDelay=10
        Input.SOCDResolution=4
        Input.UiRepeatDelay=30
        Input.UiRepeatRate=4
        Netplay.Rollback.DesyncTest=0
        Netplay.Rollback.DesyncTestAI=0
        Netplay.Rollback.DesyncTestFrames=0
        Netplay.Rollback.DisconnectNotifyStart=1000
        Netplay.Rollback.DisconnectTimeout=3000
        Netplay.Rollback.FrameDelay=2
        Netplay.Rollback.LogsEnabled=0
        Netplay.Rollback.SaveStageData=0
        Options.AutoGuard=0
        Options.Credits=10
        Options.Difficulty=5
        Options.Dizzy=0
        Options.GameSpeed=0
        Options.GameSpeedStep=5
        Options.GuardBreak=0
        Options.Life=100
        Options.Match.MaxDrawGames=1
        Options.Match.Wins=2
        Options.QuickContinue=0
        Options.RedLife=1
        Options.Simul.LoseOnKO=1
        Options.Simul.Match.Wins=2
        Options.Simul.Max=4
        Options.Simul.Min=2
        Options.Tag.LoseOnKO=0
        Options.Tag.Match.Wins=2
        Options.Tag.Max=4
        Options.Tag.Min=2
        Options.Tag.TimeScaling=1
        Options.Team.Duplicates=1
        Options.Team.LifeShare=0
        Options.Team.PowerShare=1
        Options.Team.SingleVsTeamLife=100
        Options.Time=99
        Options.Turns.Max=4
        Options.Turns.Min=2
        Options.Turns.Recovery.Base=0
        Options.Turns.Recovery.Bonus=27.5
        """);

    private const string AuthoredIni = """
        [Common]
        Air = "data/custom.air"
        aIR2 = "data/first.air", data/second.air, ,
        Cmd1 =
        States0 = data/choice.zss
        Modules =
        NotASetting = ignored
        Lua = loop(), custom()
        [Options]
        Difficulty = 4294967302
        Life = 0.1
        Time = invalid
        Time = 45
        GameSpeed = nonsense
        GameSpeedStep = 4294967297
        AutoGuard = True
        Dizzy = TrUE
        Team.SingleVsTeamLife = 0.0000001
        Turns.Recovery.Base = 1e-10
        Turns.Recovery.Bonus = -0
        [Config]
        AfterImageMax = 4294967301
        ExplodMax = 4294967301
        LegacyTime = t
        [Arcade]
        arcade.AIramp.start = 14, bad
        team.AIramp.end = 16
        team.AIramp.start =
        [Input]
        SOCDResolution = 6
        UiRepeatRate =
        [Netplay]
        RollbackNetcode = f
        Rollback.FrameDelay = 5
        [Video]
        GameWidth = invalid
        GameHeight = 600
        FightAspectWidth = 0
        FightAspectHeight = 0
        """;

    public static void Run()
    {
        using var game = new FixtureDirectory();
        game.Write(Motif, "[Info]\nname = Stock motif fixture\n");
        game.Write(SystemScript, "-- stock script fixture");
        var plan = DesktopStartup.Load(game.Path, [], persist: false);
        AssertHeader(NetplaySessionSettings.Capture(plan), StockStrict, StockHost);

        game.Write(SystemScript, "-- changed content");
        plan = DesktopStartup.Load(game.Path, [], persist: false);
        AssertHeader(NetplaySessionSettings.Capture(plan), StockStrict, StockHost);
        Console.WriteLine("PASS legacy netplay captures the exact stock synchronization vector and omits the content fingerprint");

        game.Write(Config, AuthoredIni);
        plan = DesktopStartup.Load(game.Path, [], persist: false);
        ReplaySetting[] strict = Override(StockStrict,
        [
            "Netplay.RollbackNetcode=0",
            "Video.FightAspectHeight=0",
            "Video.FightAspectWidth=0",
            "Video.GameHeight=600",
        ]);
        ReplaySetting[] host = Override(StockHost,
        [
            "Arcade.arcade.AIramp.start=14, 0",
            "Arcade.team.AIramp.end=16, 0",
            "Arcade.team.AIramp.start=0, 0",
            "Common.air=data/custom.air",
            "Common.air2=data/first.air, data/second.air, , ",
            "Common.cmd1=",
            "Common.lua=loop(), custom()",
            "Common.states0=data/choice.zss",
            "Config.AfterImageMax=5",
            "Config.ExplodMax=4294967301",
            "Config.LegacyTime=1",
            "Netplay.Rollback.FrameDelay=5",
            "Options.AutoGuard=1",
            "Options.Difficulty=6",
            "Options.GameSpeedStep=1",
            "Options.Life=0.10000000149011612",
            "Options.Team.SingleVsTeamLife=0.00000010000000116860974",
            "Options.Turns.Recovery.Base=0.0000000001000000013351432",
            "Options.Turns.Recovery.Bonus=-0",
        ]);
        AssertHeader(NetplaySessionSettings.Capture(plan), strict, host);

        game.Write("data/alias/system.def", "[Info]\nname = CLI motif\n");
        var cli = DesktopStartup.Load(game.Path, ["-width", "960", "-height", "540", "-r", "alias"], persist: false);
        if (cli.MotifPath == Motif)
            throw new Exception("The CLI motif fixture failed to select a different motif.");
        AssertHeader(NetplaySessionSettings.Capture(cli),
            Override(strict, ["Video.GameWidth=960", "Video.GameHeight=540"]), host);
        Console.WriteLine("PASS legacy netplay captures authored options, dynamic Common keys, wrapped integers, exact fixed-point floats and strict CLI dimensions");

        string file = Path.Combine(game.Path, Config);
        byte[] originalIni = File.ReadAllBytes(file);
        var session = NetplaySessionSettings.Apply(plan, new PublicReplayHeader(
            strict: Override(strict, ["Video.GameWidth=2560", "Video.GameHeight=1200"]),
            host: ReadSettings("""
                Options.Time=7
                Options.Life=127.5
                Options.AutoGuard=false
                Input.SOCDResolution=20
                Options.GameSpeedStep=0
                Common.air2=data/second.air, data/third.air
                Arcade.team.AIramp.end=7
                """)));
        AssertHeader(NetplaySessionSettings.Capture(session), strict, Override(host,
        [
            "Arcade.team.AIramp.end=7, 0",
            "Common.air2=data/second.air, data/third.air",
            "Options.AutoGuard=0",
            "Options.Life=127.5",
            "Options.Time=7",
        ]));
        var temporaryOptions = new DesktopGameplayOptions(session);
        if (temporaryOptions.Get(DesktopGameplayOption.RoundTime) != 7 || temporaryOptions.LifePercentage != 127.5f
            || !originalIni.SequenceEqual(File.ReadAllBytes(file)))
            throw new Exception("The temporary host options must reach gameplay without changing the local INI.");

        RejectHostAssignment(plan, "Options.Life", "invalid");
        RejectHostAssignment(plan, "Future.Option", "1");
        AssertHeader(NetplaySessionSettings.Capture(plan), strict, host);

        var liveOptions = new DesktopGameplayOptions(plan);
        liveOptions.SetResolution(1600, 900);
        liveOptions.Adjust(DesktopGameplayOption.RoundTime, -1);
        temporaryOptions.Save();
        var saved = DesktopStartup.Load(game.Path, [], persist: false);
        strict = Override(strict, ["Video.GameWidth=1600", "Video.GameHeight=900"]);
        host = Override(host, ["Options.Time=98"]);
        AssertHeader(NetplaySessionSettings.Capture(plan), strict, host);
        var savedOptions = new DesktopGameplayOptions(saved);
        if (savedOptions.Resolution != (1600, 900) || savedOptions.Get(DesktopGameplayOption.RoundTime) != 98
            || savedOptions.LifePercentage != 0.1f)
            throw new Exception("Saving during host overrides must persist the current local settings.");
        Console.WriteLine("PASS legacy netplay applies and normalizes host options per session, rejects invalid assignments and saves local changes");
    }

    private static void RejectHostAssignment(DesktopStartupPlan plan, string path, string value)
    {
        try
        {
            NetplaySessionSettings.Apply(plan, new PublicReplayHeader(host: [new("Options.Time", "3"), new(path, value)]));
        }
        catch (InvalidDataException error) when (error.Message.Contains(path, StringComparison.Ordinal))
        {
            return;
        }
        throw new Exception($"Expected netplay to reject host assignment {path}={value}.");
    }

    private static ReplaySetting[] ReadSettings(string lines) => lines.Replace("\r\n", "\n").Split('\n').Select(ReadSetting).ToArray();

    private static ReplaySetting ReadSetting(string line)
    {
        int separator = line.IndexOf('=');
        return new ReplaySetting(line[..separator], line[(separator + 1)..]);
    }

    private static ReplaySetting[] Override(ReplaySetting[] baseline, string[] changes) =>
        baseline.Concat(changes.Select(ReadSetting)).GroupBy(setting => setting.Path, StringComparer.Ordinal)
            .Select(group => group.Last()).OrderBy(setting => setting.Path, StringComparer.Ordinal).ToArray();

    private static void AssertHeader(PublicReplayHeader header, ReplaySetting[] strict, ReplaySetting[] host)
    {
        if (header.ContentFingerprint != "" || header.SyncVersion != 1)
            throw new Exception("The capture must use the original sync version and empty fingerprint.");
        CompareSettings(header.Strict, strict, "strict");
        CompareSettings(header.Host, host, "host");
    }

    private static void CompareSettings(IReadOnlyList<ReplaySetting> actual, ReplaySetting[] expected, string scope)
    {
        for (int index = 0; index < Math.Min(actual.Count, expected.Length); index++)
            if (actual[index] != expected[index])
                throw new Exception($"Expected {scope} setting {expected[index]} but received {actual[index]} at offset {index}.");
        if (actual.Count != expected.Length)
            throw new Exception($"Expected {expected.Length} {scope} settings but received {actual.Count}.");
    }
}
