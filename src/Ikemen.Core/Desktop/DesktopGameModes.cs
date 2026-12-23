using System;
using System.Collections.Generic;

namespace Ikemen.Core;

public sealed class UnknownGameModeException(string identifier, string? configurationPath)
    : InvalidOperationException(configurationPath is null
        ? $"No native game mode is registered for [Config] System '{identifier}'."
        : $"No native game mode is registered for [Config] System '{identifier}' in '{configurationPath}'.")
{
    public UnknownGameModeException(string identifier) : this(identifier, null) { }

    public const int ExitStatus = 2;
}

/// <summary>Maps a game's configured system identifiers to native factories owned by that game.</summary>
public sealed class DesktopGameModes<TMode>
{
    private readonly Dictionary<string, Func<DesktopStartupPlan, TMode>> factories =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public void Register(string systemIdentifier, Func<DesktopStartupPlan, TMode> factory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemIdentifier);
        ArgumentNullException.ThrowIfNull(factory);
        factories.Add(systemIdentifier.Replace('\\', '/'), factory);
    }

    public TMode Open(string contentRoot, IReadOnlyList<string> arguments, bool persist, string? systemLocale = null)
    {
        Func<DesktopStartupPlan, TMode>? factory = null;
        var plan = DesktopStartup.ReadPlan(contentRoot, arguments, persist, systemLocale, (_, configurationPath, identifier) =>
        {
            if (!factories.TryGetValue(identifier.Replace('\\', '/'), out factory))
                throw new UnknownGameModeException(identifier, configurationPath);
        });
        return factory!(plan);
    }
}
