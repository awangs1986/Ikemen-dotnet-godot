using System;
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core.Replay;

/// <summary>A named setting and its value as recorded by Ikemen GO.</summary>
public sealed record ReplaySetting(string Path, string Value);

/// <summary>Settings and content metadata from a public replay.</summary>
public sealed class PublicReplayHeader
{
    internal const ushort SupportedFormatVersion = 2;
    internal const ushort SupportedSyncVersion = 1;

    public ushort FormatVersion => SupportedFormatVersion;
    public ushort SyncVersion => SupportedSyncVersion;
    public IReadOnlyList<ReplaySetting> Strict { get; }
    public IReadOnlyList<ReplaySetting> Host { get; }
    public string ContentFingerprint { get; }

    public PublicReplayHeader(IEnumerable<ReplaySetting>? strict = null, IEnumerable<ReplaySetting>? host = null,
        string contentFingerprint = "")
    {
        ArgumentNullException.ThrowIfNull(contentFingerprint);
        Strict = Array.AsReadOnly(strict?.ToArray() ?? []);
        Host = Array.AsReadOnly(host?.ToArray() ?? []);
        ContentFingerprint = contentFingerprint;
    }
}
