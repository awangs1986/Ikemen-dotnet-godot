// Ikemen GO v1.0.0 src/config.go, src/rollback.go. See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Kind = Ikemen.Core.ConfigurationFieldKind;

namespace Ikemen.Core;

internal enum ConfigurationFieldKind { Int32, NativeInt, Float32, Flag, Int32Pair, StringList }

internal static class DesktopConfigurationFields
{
    // Only these fields carry sync:"host". GameOption can also query non-synced
    // fields, but those must not leak into the replay settings packet.
    internal static IReadOnlyDictionary<string, Kind> Synchronized { get; } = BuildSchema();

    private static Dictionary<string, Kind> BuildSchema()
    {
        var fields = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        void Add(Kind type, params string[] paths)
        {
            foreach (var path in paths)
                fields.Add(path, type);
        }

        Add(Kind.Int32,
            "Config.AfterImageMax", "Config.BootLoadingMode", "Config.HelperMax",
            "Input.PauseExitDelay", "Input.UiRepeatDelay", "Input.UiRepeatRate",
            "Options.Match.MaxDrawGames", "Options.Match.Wins", "Options.Simul.Match.Wins",
            "Options.Tag.Match.Wins", "Options.Time");
        Add(Kind.NativeInt,
            "Config.ExplodMax", "Config.PaletteMax", "Config.Players", "Config.ProjectileMax", "Config.TextMax",
            "Input.SOCDResolution", "Netplay.Rollback.DesyncTestFrames", "Netplay.Rollback.DisconnectNotifyStart",
            "Netplay.Rollback.DisconnectTimeout", "Netplay.Rollback.FrameDelay",
            "Options.Credits", "Options.Difficulty", "Options.GameSpeed", "Options.GameSpeedStep",
            "Options.Simul.Max", "Options.Simul.Min", "Options.Tag.Max", "Options.Tag.Min",
            "Options.Turns.Max", "Options.Turns.Min");
        Add(Kind.Float32,
            "Debug.ForceStageZoomin", "Debug.ForceStageZoomout", "Options.Life", "Options.Tag.TimeScaling",
            "Options.Team.SingleVsTeamLife", "Options.Turns.Recovery.Base", "Options.Turns.Recovery.Bonus");
        Add(Kind.Flag,
            "Arcade.AI.Ramping", "Arcade.AI.RandomColor", "Arcade.AI.SurvivalColor",
            "Config.EscOpensMenu", "Config.LegacyTime", "Config.TurnsLoading", "Config.VsScreenLoading", "Config.ZoomActive",
            "Debug.ForceStageAutoZoom", "Input.ButtonAssist", "Netplay.Rollback.DesyncTest",
            "Netplay.Rollback.DesyncTestAI", "Netplay.Rollback.LogsEnabled", "Netplay.Rollback.SaveStageData",
            "Options.AutoGuard", "Options.Dizzy", "Options.GuardBreak", "Options.QuickContinue", "Options.RedLife",
            "Options.Simul.LoseOnKO", "Options.Tag.LoseOnKO",
            "Options.Team.Duplicates", "Options.Team.LifeShare", "Options.Team.PowerShare");
        Add(Kind.Int32Pair,
            "Arcade.arcade.AIramp.start", "Arcade.arcade.AIramp.end", "Arcade.survival.AIramp.start",
            "Arcade.survival.AIramp.end", "Arcade.team.AIramp.start", "Arcade.team.AIramp.end");
        return fields;
    }

    private static readonly Dictionary<string, Kind> Local = BuildLocal();

    // Numeric or Boolean fields only. In particular, numeric-looking strings,
    // unknown INI rows, arrays and maps must not turn into numeric queries.
    private static Dictionary<string, Kind> BuildLocal()
    {
        var fields = new Dictionary<string, Kind>(StringComparer.OrdinalIgnoreCase);
        void Add(Kind type, params string[] paths)
        {
            foreach (var path in paths) fields.Add(path, type);
        }

        Add(Kind.Int32, "Video.GameWidth", "Video.GameHeight", "Video.MSAA", "Video.FightAspectWidth",
            "Video.FightAspectHeight", "Sound.SampleRate", "Sound.WavChannels");
        Add(Kind.NativeInt, "Debug.ClipboardRows", "Debug.ConsoleRows", "Debug.SpeedTest",
            "Video.WindowWidth", "Video.WindowHeight", "Video.Framerate", "Video.VSync",
            "Video.ImageSuballocThresholdKB", "Video.ImageSuballocBlockSizeMB", "Sound.MasterVolume",
            "Sound.PauseMasterVolume", "Sound.WavVolume", "Sound.BGMVolume", "Sound.MaxBGMVolume",
            "Sound.AudioResampleQuality", "Netplay.ListenPort");
        Add(Kind.Float32, "Debug.FontScale", "Sound.PanningRange", "Input.ControllerStickSensitivity",
            "Input.XinputTriggerSensitivity");
        Add(Kind.Flag, "Config.TickInterpolation", "Config.FirstRun", "Debug.AllowDebugMode",
            "Debug.AllowDebugKeys", "Debug.ClsnDarken", "Debug.DumpLuaTables", "Debug.KeepSpritesOnReload",
            "Debug.MacOSUseCommandKey", "Video.Fullscreen", "Video.Borderless", "Video.RGBSpriteBilinearFilter",
            "Video.WindowCentered", "Video.WindowScaleMode", "Video.KeepAspect", "Video.RendererDebugMode",
            "Video.EnableModel", "Video.EnableModelShadow", "Sound.StereoEffects", "Sound.BGMRAMBuffer",
            "Sound.AudioDucking", "Netplay.RollbackNetcode");
        return fields;
    }

    internal static IEnumerable<KeyValuePair<string, Kind>> ScriptFields(DesktopConfiguration configuration)
    {
        foreach (var pair in Synchronized)
            if (pair.Value is not (Kind.Int32Pair or Kind.StringList)) yield return pair;
        foreach (var pair in Local) yield return pair;
        foreach (string section in configuration.SectionNames.Select(name => name.Replace(' ', '_'))
            .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            int start = section.StartsWith("Keys_P", StringComparison.OrdinalIgnoreCase) ? 6 :
                section.StartsWith("Joystick_P", StringComparison.OrdinalIgnoreCase) ? 10 : -1;
            if (start < 0 || section.Length == start || !section[start..].All(char.IsAsciiDigit)) continue;
            yield return new(section + ".Joystick", Kind.NativeInt);
            yield return new(section + ".RumbleOn", Kind.Flag);
        }
    }
}
