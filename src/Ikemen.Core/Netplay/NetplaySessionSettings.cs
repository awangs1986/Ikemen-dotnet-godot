// Ikemen GO v1.0.0 src/netplay.go: collectSyncSettings, currentContentFingerprint, and beginSessionOverride.
// See ../THIRD-PARTY-NOTICES.txt.

using System;
using System.Globalization;
using System.IO;
using Ikemen.Core.Replay;

namespace Ikemen.Core.Netplay;

/// <summary>Captures the desktop settings for a network negotiation and applies the agreed host options.</summary>
public static class NetplaySessionSettings
{
    public static PublicReplayHeader Capture(DesktopStartupPlan startup)
    {
        ArgumentNullException.ThrowIfNull(startup);
        var config = startup.Configuration;

        // The original launch dimensions enter the live config before synchronization.
        int width = startup.CommandLine.ContainsKey("-width") ? startup.Video.GameWidth : config.GetInt("Video", "GameWidth");
        int height = startup.CommandLine.ContainsKey("-height") ? startup.Video.GameHeight : config.GetInt("Video", "GameHeight");
        ReplaySetting[] strict =
        [
            new("Config.Motif", config.GetValue("Config", "Motif").Trim().Trim('"')),
            new("Config.System", config.GetValue("Config", "System").Trim().Trim('"')),
            new("Netplay.RollbackNetcode", config.GetFlag("Netplay", "RollbackNetcode") ? "1" : "0"),
            new("Video.FightAspectHeight", config.GetInt("Video", "FightAspectHeight").ToString(CultureInfo.InvariantCulture)),
            new("Video.FightAspectWidth", config.GetInt("Video", "FightAspectWidth").ToString(CultureInfo.InvariantCulture)),
            new("Video.GameHeight", height.ToString(CultureInfo.InvariantCulture)),
            new("Video.GameWidth", width.ToString(CultureInfo.InvariantCulture)),
        ];

        // The pinned release's currentContentFingerprint returns an empty string.
        return new PublicReplayHeader(strict, ReplayHostSettings.Capture(config));
    }

    /// <summary>Applies negotiated host values to a temporary copy of the local gameplay configuration.</summary>
    /// <exception cref="InvalidDataException">A host assignment cannot be applied.</exception>
    public static DesktopStartupPlan Apply(DesktopStartupPlan startup, PublicReplayHeader agreed)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(agreed);

        var configuration = startup.Configuration.CopyForSession();
        foreach (var setting in agreed.Host)
        {
            if (ReplayHostSettings.Apply(configuration, setting) is { } issue)
                throw new InvalidDataException($"Cannot apply host setting {setting.Path}: {issue}.");
        }

        configuration.Normalize();
        return startup with { Configuration = configuration };
    }
}
