using System;
using System.Buffers.Binary;
using System.IO;

namespace Ikemen.Core.Replay;

/// <summary>The RNG seed and pre-match clock stored at a synchronization boundary.</summary>
public readonly record struct ReplaySync(int Seed, int PreMatchTime);

public enum ReplayFrameReadResult
{
    EndOfFile,
    Frame,
    SyncMarker,
}

/// <summary>Reads the Ikemen GO v1.0.0 public replay format from a caller-owned seekable stream.</summary>
public sealed class PublicReplayReader
{
    private const int SyncSearchLimit = 64 << 20;
    private readonly Stream stream;

    public PublicReplayHeader Header { get; }
    public long LastSyncOffset { get; private set; } = -1;

    public PublicReplayReader(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);
        if (!stream.CanRead || !stream.CanSeek)
            throw new ArgumentException("A readable, seekable replay stream is required.", nameof(stream));
        this.stream = stream;
        stream.Position = 0;
        Header = PublicReplayFormat.ReadHeader(stream);
    }

    /// <summary>Consumes the next synchronization record, looking ahead if intervening bytes remain.</summary>
    public ReplaySync ReadSync()
    {
        if (!SeekSyncMarker())
            throw new InvalidDataException($"Replay sync marker not found from offset {stream.Position}.");
        return ReadSyncPayload();
    }

    /// <summary>Finds the next sync, or reports exhaustion after a tail of whole input records.</summary>
    public bool TryReadNextSync(out ReplaySync sync)
    {
        if (SeekSyncMarker())
        {
            sync = ReadSyncPayload();
            return true;
        }

        long tail = stream.Length - stream.Position;
        if (tail > SyncSearchLimit)
            throw new InvalidDataException($"Replay sync marker not found from offset {stream.Position}.");
        if (tail % PublicReplayFormat.FrameBytes != 0)
            throw new InvalidDataException("Truncated replay input frame.");
        sync = default;
        return false;
    }

    private ReplaySync ReadSyncPayload()
    {
        Span<byte> payload = stackalloc byte[2 * sizeof(int)];
        PublicReplayFormat.ReadRequired(stream, payload, "Truncated replay synchronization record.");
        LastSyncOffset = stream.Position - payload.Length - PublicReplayFormat.SyncMagic.Length;
        return new ReplaySync(BinaryPrimitives.ReadInt32LittleEndian(payload),
            BinaryPrimitives.ReadInt32LittleEndian(payload[sizeof(int)..]));
    }

    /// <summary>Reads a complete input frame or clears the slots at a pending sync marker or EOF.</summary>
    /// <remarks>Call <see cref="ReadSync"/> to consume a pending marker before reading its next frame.</remarks>
    public ReplayFrameReadResult ReadFrame(Span<ReplayControllerInput> controllers)
    {
        if (controllers.Length != ReplayControllerInput.ControllerCount)
            throw new ArgumentException($"Expected {ReplayControllerInput.ControllerCount} replay controller slots.",
                nameof(controllers));
        controllers.Clear();

        const string truncated = "Truncated replay input frame.";
        Span<byte> payload = stackalloc byte[PublicReplayFormat.FrameBytes];
        var prefix = payload[..PublicReplayFormat.SyncMagic.Length];
        int read = stream.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        if (read == 0)
            return ReplayFrameReadResult.EndOfFile;
        if (read != prefix.Length)
            throw new InvalidDataException(truncated);
        if (prefix.SequenceEqual(PublicReplayFormat.SyncMagic))
        {
            stream.Seek(-prefix.Length, SeekOrigin.Current);
            return ReplayFrameReadResult.SyncMarker;
        }

        PublicReplayFormat.ReadRequired(stream, payload[prefix.Length..], truncated);
        for (int slot = 0; slot < controllers.Length; slot++)
            controllers[slot] = PublicReplayFormat.ReadInput(payload.Slice(slot * PublicReplayFormat.ControllerBytes,
                PublicReplayFormat.ControllerBytes));
        return ReplayFrameReadResult.Frame;
    }

    private bool SeekSyncMarker()
    {
        long start = stream.Position;
        ReadOnlySpan<byte> magic = PublicReplayFormat.SyncMagic;
        Span<byte> search = stackalloc byte[8192];
        int remaining = SyncSearchLimit;
        int carried = 0;
        while (remaining > 0)
        {
            int read = stream.Read(search.Slice(carried, Math.Min(remaining, search.Length - carried)));
            if (read == 0)
                break;
            remaining -= read;
            var available = search[..(carried + read)];
            int index = available.IndexOf(magic);
            if (index >= 0)
            {
                stream.Seek(index + magic.Length - available.Length, SeekOrigin.Current);
                return true;
            }

            // Keep the end of the previous block in case a marker crosses the boundary.
            carried = Math.Min(available.Length, magic.Length - 1);
            available[^carried..].CopyTo(search);
        }
        stream.Position = start;
        return false;
    }
}
