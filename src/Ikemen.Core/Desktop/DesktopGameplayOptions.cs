using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Ikemen.Core;

public enum DesktopGameplayOption
{
    Difficulty, RoundTime, MatchWins, MaxDrawGames, Life, MasterVolume, SfxVolume, Fullscreen, VSync, KeepAspect,
    Credits, QuickContinue, WindowScaleMode, AutoGuard, GameSpeed, ArcadePalette, AiRamping, Dizzy, GuardBreak, BgmVolume,
    DebugMode, TurnsRecoveryBase, TurnsRecoveryBonus, SurvivalPalette, RedLife, SingleVsTeamLife,
    RollbackNetcode, RollbackFrameDelay, TeamDuplicates, TeamLifeShare, TeamPowerShare,
    SimulMatchWins, SimulLoseOnKo, SimulMinimum, SimulMaximum, TagMatchWins, TagLoseOnKo, TagMinimum, TagMaximum,
    TurnsMinimum, TurnsMaximum, EnableModel, Players, DebugKeys, VsScreenLoading, TurnsLoading, StereoEffects, PanningRange,
    AudioDucking, EnableModelShadow, Msaa
}

public sealed class InvalidDesktopLaunchOptionException(string option, string value)
    : ArgumentException($"Invalid value '{value}' for {option}.")
{
    public const int ExitStatus = 2;
}

/// <summary>Live gameplay options for one desktop game, persisted explicitly to its selected config.</summary>
public sealed class DesktopGameplayOptions(DesktopStartupPlan startup)
{
    public const int InterfaceRenderFramerate = 60;
    private readonly record struct Setting(string Section, string Key, int Minimum, int Maximum,
        double Step = 1, bool Percentage = false, DesktopGameplayOption? MinimumOption = null,
        DesktopGameplayOption? MaximumOption = null);

    private static readonly Lazy<DesktopConfiguration> MenuDefaults = new(() =>
    {
        using var stream = typeof(DesktopGameplayOptions).Assembly.GetManifestResourceStream("Ikemen.Core.OptionsReset.ini")
            ?? throw new InvalidOperationException("Missing desktop Options reset values.");
        using var reader = new StreamReader(stream);
        return DesktopConfiguration.Parse(reader.ReadToEnd(), firstWins: false);
    });

    public (int Width, int Height) Resolution => Dimensions("GameWidth", "GameHeight");
    public (int Width, int Height) FightAspect => Dimensions("FightAspectWidth", "FightAspectHeight");
    public string Renderer => startup.Configuration.GetValue("Video", "RenderMode");
    /// <summary>Gets the configured shader paths in render order, without modifying their authored spelling.</summary>
    public IReadOnlyList<string> ExternalShaders
    {
        get
        {
            var value = startup.Configuration.GetValue("Video", "ExternalShaders");
            return string.IsNullOrWhiteSpace(value)
                ? []
                : Array.AsReadOnly(value.Split(',', StringSplitOptions.TrimEntries));
        }
    }
    public int ListenPort => startup.Configuration.GetInt("Netplay", "ListenPort");
    public int RollbackDisconnectNotifyStart => startup.Configuration.GetInt("Netplay", "Rollback.DisconnectNotifyStart");
    public int RollbackDisconnectTimeout => startup.Configuration.GetInt("Netplay", "Rollback.DisconnectTimeout");
    public long OfflineRollbackTestFrames => startup.Configuration.GetLong("Netplay", "Rollback.DesyncTestFrames");
    public bool OfflineRollbackTestDetailed => startup.Configuration.GetFlag("Netplay", "Rollback.DesyncTest");
    public bool OfflineRollbackTestAi => startup.Configuration.GetFlag("Netplay", "Rollback.DesyncTestAI");
    public bool LoadDuringVersus => startup.Configuration.GetFlag("Config", "VsScreenLoading");

    /// <summary>Applies the stock difficulty flag to the active session after loading the INI.</summary>
    public void ApplyStartupDifficulty()
    {
        const string flag = "-ailevel";
        if (!startup.CommandLine.TryGetValue(flag, out var text)) return;
        if (!DesktopCommandLine.TryParseStockNumber(text, out double value))
            throw new InvalidDesktopLaunchOptionException(flag, text);
        var level = Math.Clamp(value, 1, 8);
        if (level != Math.Truncate(level))
            throw new InvalidDesktopLaunchOptionException(flag, text);
        startup.Configuration.SetOption("Options", "Difficulty", level.ToString("0", CultureInfo.InvariantCulture));
    }

    /// <summary>Applies the stock command-line speed shortcuts without changing the saved option.</summary>
    public void ApplyStartupSpeed()
    {
        if (startup.CommandLine.TryGetValue("-speed", out var text) &&
            DesktopCommandLine.TryParseStockNumber(text, out double speed) && speed is >= -9 and <= 9)
        {
            double level = speed >= 0 ? speed : speed >= -1 ? speed * 5 : speed * 0.5 - 4.5;
            startup.Configuration.RuntimeGameSpeed = (long)level;
        }

        // The original processes this second even when its argument appears first.
        if (!startup.CommandLine.TryGetValue("-speedtest", out text)) return;
        double target = DesktopCommandLine.TryParseStockNumber(text, out double requested) && requested > 0
            ? requested : startup.Configuration.GetLong("Debug", "SpeedTest");
        double result = Math.Floor(60 * (target - 1) / GameSpeedStep + 0.5);
        // The 64-bit Go conversion yields the minimum machine integer when out of range.
        startup.Configuration.RuntimeGameSpeed = result is >= -9223372036854775808d and < 9223372036854775808d
            ? (long)result : long.MinValue;
    }

    /// <summary>Applies the stock render-rate override after INI normalization and the initial save.</summary>
    public void ApplyStartupFramerate()
    {
        const string flag = "-framerate";
        if (!startup.CommandLine.TryGetValue(flag, out var text)
            || !DesktopCommandLine.TryParseStockNumber(text, out double value) || value <= 0)
            return;
        // Lua forwards the positive number to the game's signed integer INI setter.
        if (value != Math.Truncate(value) || value >= 9223372036854775808d)
            throw new InvalidDesktopLaunchOptionException(flag, text);
        startup.Configuration.SetOption("Video", "Framerate", ((long)value).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Matches the normal or synchronized combat render rate, independently of logic speed.</summary>
    public int MatchRenderFramerate(bool publicReplay = false, bool rollback = false) =>
        publicReplay || rollback ? InterfaceRenderFramerate : Math.Max(1, startup.Configuration.GetInt("Video", "Framerate"));

    /// <summary>Sets the live and explicitly saveable video options from the formal desktop entrance.</summary>
    public void ApplyStartupVideoOptions()
    {
        if (startup.CommandLine.ContainsKey("-windowed"))
            startup.Configuration.SetOption("Video", "Fullscreen", "0");
        ApplyStartupSignedInteger("-width", "Video", "GameWidth");
        ApplyStartupSignedInteger("-height", "Video", "GameHeight");
    }

    /// <summary>Applies the stock game's master volume flags after the original configuration has loaded.</summary>
    public void ApplyStartupAudioOptions()
    {
        if (startup.CommandLine.ContainsKey("-nosound"))
        {
            startup.Configuration.SetOption("Sound", "MasterVolume", "0");
            return;
        }
        ApplyStartupSignedInteger("-setvolume", "Sound", "MasterVolume");
    }

    private void ApplyStartupSignedInteger(string flag, string section, string key)
    {
        if (!startup.CommandLine.TryGetValue(flag, out var value)) return;
        // The native setter treats blank scalars as unset live while still updating
        // the in-memory INI. For nonblank values it parses the trimmed decimal.
        if (!string.IsNullOrWhiteSpace(value) &&
            !long.TryParse(value.AsSpan().Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _))
            throw new InvalidDesktopLaunchOptionException(flag, value);
        startup.Configuration.SetOption(section, key, value);
    }

    public void SetResolution(int width, int height) => SetDimensions("GameWidth", "GameHeight", width, height);
    public void SetFightAspect(int width, int height) => SetDimensions("FightAspectWidth", "FightAspectHeight", width, height);
    public void SetRenderer(string renderer) => startup.Configuration.SetOption("Video", "RenderMode", renderer);
    public void SetExternalShaders(IEnumerable<string> paths) =>
        startup.Configuration.SetOption("Video", "ExternalShaders", string.Join(", ", paths));

    public bool TrySetListenPort(int port)
    {
        if (port is < 1 or > 65535) return false;
        startup.Configuration.SetOption("Netplay", "ListenPort", port.ToString(CultureInfo.InvariantCulture));
        return true;
    }

    private (int Width, int Height) Dimensions(string width, string height) =>
        (startup.Configuration.GetInt("Video", width), startup.Configuration.GetInt("Video", height));

    private void SetDimensions(string widthOption, string heightOption, int width, int height)
    {
        startup.Configuration.SetOption("Video", widthOption, width.ToString(CultureInfo.InvariantCulture));
        startup.Configuration.SetOption("Video", heightOption, height.ToString(CultureInfo.InvariantCulture));
    }

    public long GameSpeedLevel => startup.Configuration.GetLong("Options", "GameSpeed");
    private int GameSpeedStep => Math.Clamp(startup.Configuration.GetInt("Options", "GameSpeedStep"), 1, 60);

    public int BaseMatchTicksPerSecond => unchecked((int)(60 + GameSpeedLevel * GameSpeedStep));
    public int MatchTicksPerSecond => ApplyDebugAcceleration(BaseMatchTicksPerSecond, 1);

    internal static int ApplyDebugAcceleration(int baseRate, float multiplier)
    {
        // system.go gameLogicSpeed: multiply as float32, convert to int32, then clamp.
        float rate = baseRate * multiplier;
        return rate < 1 || rate >= 2147483648f ? 1 : (int)rate;
    }

    internal static int CalculateMatchTicksPerSecond(int speed, int step) =>
        Math.Max(1, 60 + Math.Clamp(speed, -9, 9) * Math.Clamp(step, 1, 60));

    public float LifePercentage => startup.Configuration.GetFloat("Options", "Life", 100);
    public bool AllowsTeamDuplicates => Get(DesktopGameplayOption.TeamDuplicates) == 1;

    public int Get(DesktopGameplayOption option)
    {
        if (option == DesktopGameplayOption.GameSpeed)
            return (int)Math.Clamp(GameSpeedLevel, int.MinValue, int.MaxValue);
        double value = Read(option, Describe(option));
        if (!double.IsFinite(value))
            return double.IsPositiveInfinity(value) ? int.MaxValue
                : double.IsNegativeInfinity(value) ? int.MinValue : 0;
        return (int)Math.Clamp(value, int.MinValue, int.MaxValue);
    }

    internal float GetFloat(DesktopGameplayOption option) => (float)Read(option, Describe(option));

    public string Display(DesktopGameplayOption option)
    {
        var setting = Describe(option);
        string value = ReadMenuValue(option, setting).ToString(CultureInfo.InvariantCulture);
        // Options.Life is concatenated as a Lua number, including tiny legacy percentages.
        if (option == DesktopGameplayOption.Life)
            value = value == "-0" ? "0" : value.Replace("E-", "e-", StringComparison.Ordinal);
        if (option == DesktopGameplayOption.Msaa) return value + "x";
        return setting.Percentage ? value + "%" : value;
    }

    /// <summary>Matches the no-argument Ctrl+V shortcut, where any nonzero interval is on.</summary>
    public void ToggleDebugVSync() =>
        startup.Configuration.SetOption("Video", "VSync", Get(DesktopGameplayOption.VSync) == 0 ? "1" : "0");

    /// <summary>Moves a numeric setting one step or toggles a flag. A numeric bound returns false.</summary>
    public bool Adjust(DesktopGameplayOption option, int direction)
    {
        if (direction is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(direction));
        if (option == DesktopGameplayOption.GameSpeed)
        {
            long level = GameSpeedLevel;
            if (direction < 0 ? level <= -9 : level >= 9) return false;
            startup.Configuration.SetOption("Options", "GameSpeed", (level + direction).ToString(CultureInfo.InvariantCulture));
            return true;
        }
        var setting = Describe(option);
        double current = ReadMenuValue(option, setting);
        bool toggle = option is DesktopGameplayOption.Fullscreen or DesktopGameplayOption.VSync
            or DesktopGameplayOption.EnableModel or DesktopGameplayOption.EnableModelShadow
            or DesktopGameplayOption.StereoEffects or DesktopGameplayOption.AudioDucking
            or DesktopGameplayOption.KeepAspect or DesktopGameplayOption.QuickContinue or DesktopGameplayOption.WindowScaleMode
            or DesktopGameplayOption.AutoGuard or DesktopGameplayOption.ArcadePalette or DesktopGameplayOption.SurvivalPalette
            or DesktopGameplayOption.AiRamping
            or DesktopGameplayOption.Dizzy or DesktopGameplayOption.GuardBreak or DesktopGameplayOption.RedLife
            or DesktopGameplayOption.TeamDuplicates or DesktopGameplayOption.TeamLifeShare or DesktopGameplayOption.TeamPowerShare
            or DesktopGameplayOption.SimulLoseOnKo or DesktopGameplayOption.TagLoseOnKo
            or DesktopGameplayOption.DebugMode or DesktopGameplayOption.DebugKeys or DesktopGameplayOption.VsScreenLoading
            or DesktopGameplayOption.TurnsLoading
            or DesktopGameplayOption.RollbackNetcode;
        if (!toggle)
        {
            var (limit, relatedOption) = direction < 0
                ? (setting.Minimum, setting.MinimumOption)
                : (setting.Maximum, setting.MaximumOption);
            if (relatedOption is { } bound) limit = Get(bound);
            if (direction < 0 ? current <= limit : current >= limit) return false;
        }

        // The Options menu only labels 1 as enabled. Keep the previous unchecked
        // conversion behavior for stored integers outside the native int32 range.
        bool wasOn = option == DesktopGameplayOption.VSync &&
            startup.Configuration.GetLong(setting.Section, setting.Key) is >= int.MinValue and <= int.MaxValue
            ? current == 1 : current != 0;
        double next = option switch
        {
            DesktopGameplayOption.Msaa when direction > 0 => current == 0 ? 2 : current * 2,
            DesktopGameplayOption.Msaa => current == 2 ? 0 : Math.Truncate(current / 2),
            _ => toggle ? (wasOn ? 0 : 1) : current + direction * setting.Step,
        };
        if (option == DesktopGameplayOption.Players) next = Math.Clamp(next, setting.Minimum, setting.Maximum);
        string stored = option is DesktopGameplayOption.Life or DesktopGameplayOption.SingleVsTeamLife
            or DesktopGameplayOption.TurnsRecoveryBase or DesktopGameplayOption.TurnsRecoveryBonus or DesktopGameplayOption.PanningRange
            ? ((float)next).ToString(CultureInfo.InvariantCulture)
            : next.ToString(CultureInfo.InvariantCulture);
        startup.Configuration.SetOption(setting.Section, setting.Key, stored);
        if (option == DesktopGameplayOption.Players) DesktopInputDefaults.Resize(startup, (int)current, (int)next);
        return true;
    }

    private double ReadMenuValue(DesktopGameplayOption option, Setting setting)
    {
        double value = Read(option, setting);
        // Lua gameOption rounds reflected floating values to six decimal places before the menu uses them.
        return option is DesktopGameplayOption.Life or DesktopGameplayOption.SingleVsTeamLife
            or DesktopGameplayOption.TurnsRecoveryBase or DesktopGameplayOption.TurnsRecoveryBonus or DesktopGameplayOption.PanningRange
            ? Math.Round(value, 6, MidpointRounding.AwayFromZero) : value;
    }

    private double Read(DesktopGameplayOption option, Setting setting) => option switch
    {
        DesktopGameplayOption.GameSpeed => GameSpeedLevel,
        DesktopGameplayOption.Life => (double)LifePercentage,
        DesktopGameplayOption.MasterVolume => startup.Configuration.GetLong(setting.Section, setting.Key),
        DesktopGameplayOption.SingleVsTeamLife => startup.Configuration.GetFloat(setting.Section, setting.Key, 100),
        DesktopGameplayOption.PanningRange => startup.Configuration.GetFloat(setting.Section, setting.Key, 30),
        DesktopGameplayOption.TurnsRecoveryBase or DesktopGameplayOption.TurnsRecoveryBonus =>
            startup.Configuration.GetFloat(setting.Section, setting.Key, option == DesktopGameplayOption.TurnsRecoveryBase ? 0 : 27.5f),
        DesktopGameplayOption.Fullscreen or DesktopGameplayOption.KeepAspect or DesktopGameplayOption.QuickContinue
            or DesktopGameplayOption.EnableModel or DesktopGameplayOption.EnableModelShadow
            or DesktopGameplayOption.StereoEffects or DesktopGameplayOption.AudioDucking
            or DesktopGameplayOption.WindowScaleMode or DesktopGameplayOption.AutoGuard
            or DesktopGameplayOption.ArcadePalette or DesktopGameplayOption.SurvivalPalette or DesktopGameplayOption.AiRamping
            or DesktopGameplayOption.Dizzy or DesktopGameplayOption.GuardBreak or DesktopGameplayOption.RedLife
            or DesktopGameplayOption.TeamDuplicates or DesktopGameplayOption.TeamLifeShare or DesktopGameplayOption.TeamPowerShare
            or DesktopGameplayOption.SimulLoseOnKo or DesktopGameplayOption.TagLoseOnKo
            or DesktopGameplayOption.DebugMode or DesktopGameplayOption.DebugKeys or DesktopGameplayOption.VsScreenLoading
            or DesktopGameplayOption.TurnsLoading
            or DesktopGameplayOption.RollbackNetcode =>
            startup.Configuration.GetFlag(setting.Section, setting.Key) ? 1 : 0,
        _ => startup.Configuration.GetInt(setting.Section, setting.Key)
    };

    /// <summary>Applies the original Default Values action to the current session.</summary>
    public void RestoreDefaults()
    {
        int previousPlayers = Get(DesktopGameplayOption.Players);
        // The Options reset includes values that differ from a newly constructed INI.
        foreach (string section in new[] { "Options", "Config", "Debug", "Video", "Sound", "Arcade", "Netplay" })
            foreach (var (key, value) in MenuDefaults.Value.SectionEntries(section))
                startup.Configuration.SetOption(section, key, value);
        // options.lua invokes setPlayers even at the same count. Keep existing profiles,
        // drop excess slots and seed missing ones just as the +/- action does.
        DesktopInputDefaults.Resize(startup, previousPlayers, Get(DesktopGameplayOption.Players));
    }

    public void Save() => startup.SaveConfigurationChanges();

    // Bounds and step sizes from Ikemen GO v1.0.0 options.lua. Older option values
    // outside a menu bound can still move one step at a time toward the valid range.
    private static Setting Describe(DesktopGameplayOption option) => option switch
    {
        DesktopGameplayOption.Difficulty => new("Options", "Difficulty", 1, 8),
        DesktopGameplayOption.RoundTime => new("Options", "Time", -1, 1000),
        DesktopGameplayOption.MatchWins => new("Options", "Match.Wins", 1, 10),
        DesktopGameplayOption.SimulMatchWins => new("Options", "Simul.Match.Wins", 1, 10),
        DesktopGameplayOption.SimulLoseOnKo => new("Options", "Simul.LoseOnKO", 0, 1),
        DesktopGameplayOption.SimulMinimum => new("Options", "Simul.Min", 2, 4, MaximumOption: DesktopGameplayOption.SimulMaximum),
        DesktopGameplayOption.SimulMaximum => new("Options", "Simul.Max", 2, 4, MinimumOption: DesktopGameplayOption.SimulMinimum),
        DesktopGameplayOption.TagMatchWins => new("Options", "Tag.Match.Wins", 1, 10),
        DesktopGameplayOption.TagLoseOnKo => new("Options", "Tag.LoseOnKO", 0, 1),
        DesktopGameplayOption.TagMinimum => new("Options", "Tag.Min", 2, 4, MaximumOption: DesktopGameplayOption.TagMaximum),
        DesktopGameplayOption.TagMaximum => new("Options", "Tag.Max", 2, 4, MinimumOption: DesktopGameplayOption.TagMinimum),
        DesktopGameplayOption.TurnsMinimum => new("Options", "Turns.Min", 1, 8, MaximumOption: DesktopGameplayOption.TurnsMaximum),
        DesktopGameplayOption.TurnsMaximum => new("Options", "Turns.Max", 1, 8, MinimumOption: DesktopGameplayOption.TurnsMinimum),
        DesktopGameplayOption.MaxDrawGames => new("Options", "Match.MaxDrawGames", 0, 10),
        DesktopGameplayOption.Life => new("Options", "Life", 10, 300, Step: 10, Percentage: true),
        DesktopGameplayOption.SingleVsTeamLife => new("Options", "Team.SingleVsTeamLife", 10, 300, Step: 10, Percentage: true),
        DesktopGameplayOption.TurnsRecoveryBase => new("Options", "Turns.Recovery.Base", 0, 100, Step: 0.5, Percentage: true),
        DesktopGameplayOption.TurnsRecoveryBonus => new("Options", "Turns.Recovery.Bonus", 0, 100, Step: 0.5, Percentage: true),
        DesktopGameplayOption.MasterVolume => new("Sound", "MasterVolume", 0, 200, Percentage: true),
        DesktopGameplayOption.BgmVolume => new("Sound", "BGMVolume", 0, 100, Percentage: true),
        DesktopGameplayOption.SfxVolume => new("Sound", "WavVolume", 0, 100, Percentage: true),
        DesktopGameplayOption.AudioDucking => new("Sound", "AudioDucking", 0, 1),
        DesktopGameplayOption.StereoEffects => new("Sound", "StereoEffects", 0, 1),
        DesktopGameplayOption.PanningRange => new("Sound", "PanningRange", 0, 100, Percentage: true),
        DesktopGameplayOption.Fullscreen => new("Video", "Fullscreen", 0, 1),
        DesktopGameplayOption.VSync => new("Video", "VSync", 0, 1),
        DesktopGameplayOption.EnableModel => new("Video", "EnableModel", 0, 1),
        DesktopGameplayOption.EnableModelShadow => new("Video", "EnableModelShadow", 0, 1),
        DesktopGameplayOption.Msaa => new("Video", "MSAA", 1, 32),
        DesktopGameplayOption.KeepAspect => new("Video", "KeepAspect", 0, 1),
        DesktopGameplayOption.GameSpeed => new("Options", "GameSpeed", -9, 9),
        DesktopGameplayOption.WindowScaleMode => new("Video", "WindowScaleMode", 0, 1),
        DesktopGameplayOption.Credits => new("Options", "Credits", 0, 99),
        DesktopGameplayOption.QuickContinue => new("Options", "QuickContinue", 0, 1),
        DesktopGameplayOption.AutoGuard => new("Options", "AutoGuard", 0, 1),
        DesktopGameplayOption.Dizzy => new("Options", "Dizzy", 0, 1),
        DesktopGameplayOption.GuardBreak => new("Options", "GuardBreak", 0, 1),
        DesktopGameplayOption.RedLife => new("Options", "RedLife", 0, 1),
        DesktopGameplayOption.TeamDuplicates => new("Options", "Team.Duplicates", 0, 1),
        DesktopGameplayOption.TeamLifeShare => new("Options", "Team.LifeShare", 0, 1),
        DesktopGameplayOption.TeamPowerShare => new("Options", "Team.PowerShare", 0, 1),
        DesktopGameplayOption.DebugMode => new("Debug", "AllowDebugMode", 0, 1),
        DesktopGameplayOption.DebugKeys => new("Debug", "AllowDebugKeys", 0, 1),
        DesktopGameplayOption.VsScreenLoading => new("Config", "VsScreenLoading", 0, 1),
        DesktopGameplayOption.TurnsLoading => new("Config", "TurnsLoading", 0, 1),
        DesktopGameplayOption.Players => new("Config", "Players", 2, 8, Step: 2),
        DesktopGameplayOption.ArcadePalette => new("Arcade", "AI.RandomColor", 0, 1),
        DesktopGameplayOption.SurvivalPalette => new("Arcade", "AI.SurvivalColor", 0, 1),
        DesktopGameplayOption.AiRamping => new("Arcade", "AI.Ramping", 0, 1),
        DesktopGameplayOption.RollbackNetcode => new("Netplay", "RollbackNetcode", 0, 1),
        DesktopGameplayOption.RollbackFrameDelay => new("Netplay", "Rollback.FrameDelay", 0, 10),
        _ => throw new ArgumentOutOfRangeException(nameof(option))
    };
}
