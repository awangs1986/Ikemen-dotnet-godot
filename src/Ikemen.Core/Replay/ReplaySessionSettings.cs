using System;
using System.Collections.Generic;
using System.Globalization;

namespace Ikemen.Core.Replay;

public enum ReplayHostSettingIssueKind
{
    UnknownPath,
    InvalidValue,
}

public sealed record ReplayHostSettingIssue(ReplaySetting Setting, ReplayHostSettingIssueKind Kind);

/// <summary>The local game and replay cannot use the same required setting.</summary>
public sealed class ReplayConfigurationMismatchException : InvalidOperationException
{
    public string Setting { get; }
    public string LocalValue { get; }
    public string RecordedValue { get; }

    internal ReplayConfigurationMismatchException(string setting, string local, string recorded, string? detail = null)
        : base($"{detail ?? setting} (local={local} remote={recorded})")
    {
        Setting = setting;
        LocalValue = local;
        RecordedValue = recorded;
    }
}

/// <summary>Effective gameplay options for one public replay.</summary>
public sealed class ReplaySessionSettings
{
    /// <summary>Session-local options. Saving this configuration persists its original live source.</summary>
    public DesktopConfiguration Configuration { get; }

    /// <summary>Host assignments that the engine could not fully apply.</summary>
    public IReadOnlyList<ReplayHostSettingIssue> HostSettingIssues { get; }

    private ReplaySessionSettings(DesktopConfiguration configuration, List<ReplayHostSettingIssue> issues)
    {
        Configuration = configuration;
        HostSettingIssues = issues.AsReadOnly();
    }

    public static ReplaySessionSettings Create(DesktopConfiguration live, PublicReplayHeader header)
    {
        ArgumentNullException.ThrowIfNull(live);
        ArgumentNullException.ThrowIfNull(header);
        ValidateStrict(live, header.Strict);

        var configuration = live.CopyForSession();
        var issues = new List<ReplayHostSettingIssue>();
        foreach (var setting in header.Host)
        {
            if (ReplayHostSettings.Apply(configuration, setting) is { } issue)
                issues.Add(new ReplayHostSettingIssue(setting, issue));
        }
        if (header.Strict.Count > 0 || header.Host.Count > 0)
            configuration.Normalize();
        return new ReplaySessionSettings(configuration, issues);
    }

    // Ikemen GO v1.0.0 netplay.go, validateStrictCompatibility in replay mode.
    private static void ValidateStrict(DesktopConfiguration live, IReadOnlyList<ReplaySetting> recorded)
    {
        if (recorded.Count == 0)
            return;

        var settings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in recorded)
            settings[entry.Path] = entry.Value;

        foreach (var key in new[] { "Motif", "System" })
        {
            string setting = "Config." + key;
            string local = live.GetValue("Config", key).Trim().Trim('"');
            if (settings.TryGetValue(setting, out var value) && value != local)
                throw new ReplayConfigurationMismatchException(setting, local, value);
        }

        // Rollback may differ. Resolution and authored fight dimensions are compared by effective policy and ratio.
        string? recordedAspect = ReadEffectiveAspect(settings);
        string? localAspect = EffectiveAspect(live.GetInt("Video", "FightAspectWidth"), live.GetInt("Video", "FightAspectHeight"),
            live.GetInt("Video", "GameWidth"), live.GetInt("Video", "GameHeight"));
        if (localAspect is not null && recordedAspect is not null && localAspect != recordedAspect)
            throw new ReplayConfigurationMismatchException("Video.FightAspect", localAspect, recordedAspect,
                "effective fight aspect differs");
    }

    internal static string? ReadEffectiveAspect(IReadOnlyDictionary<string, string> settings)
    {
        var width = ReadNumber(settings, "Video.FightAspectWidth");
        var height = ReadNumber(settings, "Video.FightAspectHeight");
        return width is long w && height is long h
            ? EffectiveAspect(w, h, ReadNumber(settings, "Video.GameWidth"), ReadNumber(settings, "Video.GameHeight"))
            : null;
    }

    private static long? ReadNumber(IReadOnlyDictionary<string, string> settings, string path) =>
        settings.TryGetValue(path, out var value)
        && long.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long number)
            ? number : null;

    private static string? EffectiveAspect(long width, long height, long? gameWidth, long? gameHeight)
    {
        if (width == -1 && height == -1)
            return "stage";
        if (width == 0 && height == 0)
            return gameWidth is { } w && gameHeight is { } h ? "resolution:" + Ratio(w, h) : null;
        return "custom:" + Ratio(width, height);
    }

    private static string Ratio(long width, long height)
    {
        if (width == 0 || height == 0)
            return "invalid";
        width = width < 0 ? unchecked(-width) : width;
        height = height < 0 ? unchecked(-height) : height;
        long divisor = width;
        long remainder = height;
        while (remainder != 0)
            (divisor, remainder) = (remainder, remainder == -1 ? 0 : divisor % remainder);
        // Go signed integer arithmetic wraps the minimum int64 divided by -1.
        return divisor == -1
            ? string.Create(CultureInfo.InvariantCulture, $"{unchecked(-width)}:{unchecked(-height)}")
            : string.Create(CultureInfo.InvariantCulture, $"{width / divisor}:{height / divisor}");
    }
}
