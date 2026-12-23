// Ikemen GO v1.0.0 src/netplay.go: synchronizeNetplayConfig and the initial Synchronize exchange.
// See ../THIRD-PARTY-NOTICES.txt.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Ikemen.Core.Replay;

namespace Ikemen.Core.Netplay;

/// <summary>The agreed replay header and timing used to start a network session.</summary>
public sealed record NetplaySynchronization(PublicReplayHeader ReplayHeader, ReplaySync Timing);

public sealed partial class NetplayConnection
{
    private const int MaxSettingsSize = 1 << 20;
    private static readonly JsonSerializerOptions SyncJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private int beganSynchronization;

    /// <summary>Raised after the initial settings exchange succeeds, before timing is exchanged.</summary>
    public event Action<PublicReplayHeader>? SettingsAgreed;

    /// <summary>Raised in each synchronization after the seed and pre-match time, before clock verification.</summary>
    public event Action<ReplaySync>? TimingExchanged;

    /// <summary>
    /// Exchanges the initial session settings, seed and time. Only the host supplies timing.
    /// The caller supplies its effective settings. An optional callback applies the agreed settings
    /// after compatibility checks, before the guest acknowledges them or the host sends timing.
    /// </summary>
    public async Task<NetplaySynchronization> SynchronizeStartAsync(PublicReplayHeader local,
        ReplaySync? hostTiming = null, CancellationToken cancellationToken = default,
        Action<PublicReplayHeader>? applyAgreedSettings = null)
    {
        ArgumentNullException.ThrowIfNull(local);
        if (IsHost != hostTiming.HasValue)
            throw new ArgumentException("Only the host supplies the initial timing.", nameof(hostTiming));
        if (Interlocked.Exchange(ref beganSynchronization, 1) != 0)
            throw new InvalidOperationException("The initial synchronization can run once per connection.");

        try
        {
            var stream = client.GetStream();
            if (IsHost)
                await WriteSettings(stream, local, cancellationToken).ConfigureAwait(false);
            var remote = await ReadSettings(stream, cancellationToken).ConfigureAwait(false);
            var other = new PublicReplayHeader(Sanitize(remote.Strict), Sanitize(remote.Host),
                remote.ContentFingerprint ?? "");
            try { ValidateSettings(local, other, remote.SyncVersion); }
            catch (InvalidDataException) when (!IsHost)
            {
                await WriteSettings(stream, local, cancellationToken).ConfigureAwait(false);
                throw;
            }

            var agreed = IsHost ? local : other;
            applyAgreedSettings?.Invoke(agreed);
            if (!IsHost)
                await WriteSettings(stream, local, cancellationToken).ConfigureAwait(false);
            SettingsAgreed?.Invoke(agreed);

            var timing = await ExchangeTimingAsync(stream, hostTiming, 0, cancellationToken).ConfigureAwait(false);
            delayInputReady = true;
            Volatile.Write(ref initialTimingExchanged, true);
            return new NetplaySynchronization(agreed, timing);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private async Task<ReplaySync> ExchangeTimingAsync(Stream stream, ReplaySync? hostTiming,
        int wireTime, CancellationToken cancellationToken)
    {
        var clock = new byte[2 * sizeof(int)];
        ReplaySync timing;
        if (hostTiming is { } supplied)
        {
            timing = supplied;
            BinaryPrimitives.WriteInt32LittleEndian(clock, timing.Seed);
            BinaryPrimitives.WriteInt32LittleEndian(clock.AsSpan(sizeof(int)), timing.PreMatchTime);
            await stream.WriteAsync(clock, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            await stream.ReadExactlyAsync(clock, cancellationToken).ConfigureAwait(false);
            timing = new ReplaySync(BinaryPrimitives.ReadInt32LittleEndian(clock),
                BinaryPrimitives.ReadInt32LittleEndian(clock.AsSpan(sizeof(int))));
        }
        TimingExchanged?.Invoke(timing);

        var time = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(time, wireTime);
        await stream.WriteAsync(time, cancellationToken).ConfigureAwait(false);
        await stream.ReadExactlyAsync(time, cancellationToken).ConfigureAwait(false);
        if (BinaryPrimitives.ReadInt32LittleEndian(time) != wireTime)
            throw new InvalidDataException("Synchronization error");
        return timing;
    }

    private static async Task WriteSettings(Stream stream, PublicReplayHeader header, CancellationToken token)
    {
        var message = new WireConfiguration(header.SyncVersion,
            header.Strict.Count == 0 ? null : header.Strict.ToArray(),
            header.Host.Count == 0 ? null : header.Host.ToArray(),
            header.ContentFingerprint.Length == 0 ? null : header.ContentFingerprint);
        byte[] body = JsonSerializer.SerializeToUtf8Bytes(message, SyncJson);
        if (body.Length > MaxSettingsSize)
            throw new InvalidDataException("Invalid synchronization payload");

        var length = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(length, body.Length);
        await stream.WriteAsync(length, token).ConfigureAwait(false);
        await stream.WriteAsync(body, token).ConfigureAwait(false);
    }

    private static async Task<WireConfiguration> ReadSettings(Stream stream, CancellationToken token)
    {
        var prefix = new byte[sizeof(int)];
        await stream.ReadExactlyAsync(prefix, token).ConfigureAwait(false);
        int length = BinaryPrimitives.ReadInt32LittleEndian(prefix);
        if (length is < 0 or > MaxSettingsSize)
            throw new InvalidDataException("Invalid synchronization payload");

        var body = new byte[length];
        await stream.ReadExactlyAsync(body, token).ConfigureAwait(false);
        try
        {
            return JsonSerializer.Deserialize<WireConfiguration>(body, SyncJson) ?? new(null, null, null, null);
        }
        catch (JsonException error)
        {
            throw new InvalidDataException("Invalid synchronization payload", error);
        }
    }

    private static IEnumerable<ReplaySetting>? Sanitize(ReplaySetting?[]? entries) =>
        entries?.Select(entry => new ReplaySetting(entry?.Path ?? "", entry?.Value ?? ""));

    private static Dictionary<string, string> ToMap(IReadOnlyList<ReplaySetting> settings)
    {
        var entries = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var setting in settings)
            entries[setting.Path] = setting.Value;
        return entries;
    }

    private static void ValidateSettings(PublicReplayHeader local, PublicReplayHeader remote, ushort? remoteVersion)
    {
        if (remoteVersion != local.SyncVersion)
            throw new InvalidDataException("Sync config version mismatch");

        var localHost = ToMap(local.Host);
        var remoteHost = ToMap(remote.Host);
        if (localHost.Count != remoteHost.Count || localHost.Keys.Any(path => !remoteHost.ContainsKey(path)))
            throw new InvalidDataException("Sync host config schema mismatch");

        var localStrict = ToMap(local.Strict);
        var remoteStrict = ToMap(remote.Strict);
        foreach (var (path, value) in localStrict)
        {
            if (path is "Video.GameWidth" or "Video.GameHeight" or "Video.FightAspectWidth" or "Video.FightAspectHeight")
                continue;
            if (remoteStrict.TryGetValue(path, out var other) && other != value)
                throw new InvalidDataException($"{path} (local={value} remote={other})");
        }

        string? localAspect = ReplaySessionSettings.ReadEffectiveAspect(localStrict);
        string? remoteAspect = ReplaySessionSettings.ReadEffectiveAspect(remoteStrict);
        if (localAspect is not null && remoteAspect is not null && localAspect != remoteAspect)
            throw new InvalidDataException($"effective fight aspect differs (local={localAspect} remote={remoteAspect})");

        if (local.ContentFingerprint.Length != 0 && remote.ContentFingerprint.Length != 0 &&
            local.ContentFingerprint != remote.ContentFingerprint)
            throw new InvalidDataException("Content/build mismatch between peers");
    }

    private sealed record WireConfiguration(ushort? SyncVersion, ReplaySetting?[]? Strict,
        ReplaySetting?[]? Host, string? ContentFingerprint);
}
