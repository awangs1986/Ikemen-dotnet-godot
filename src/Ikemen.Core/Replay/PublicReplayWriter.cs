using System;
using System.Buffers.Binary;
using System.IO;

namespace Ikemen.Core.Replay;

/// <summary>Writes the Ikemen GO v1.0.0 public replay format to a caller-owned stream.</summary>
public sealed class PublicReplayWriter
{
    private readonly Stream stream;

    public PublicReplayWriter(Stream stream, PublicReplayHeader header)
    {
        ArgumentNullException.ThrowIfNull(stream);
        ArgumentNullException.ThrowIfNull(header);
        if (!stream.CanWrite)
            throw new ArgumentException("A writable replay stream is required.", nameof(stream));
        this.stream = stream;
        PublicReplayFormat.WriteHeader(stream, header);
    }

    public void WriteSync(ReplaySync sync)
    {
        var magic = PublicReplayFormat.SyncMagic;
        Span<byte> record = stackalloc byte[magic.Length + 2 * sizeof(int)];
        magic.CopyTo(record);
        var payload = record[magic.Length..];
        BinaryPrimitives.WriteInt32LittleEndian(payload, sync.Seed);
        BinaryPrimitives.WriteInt32LittleEndian(payload[sizeof(int)..], sync.PreMatchTime);
        stream.Write(record);
    }

    public void WriteFrame(ReadOnlySpan<ReplayControllerInput> controllers)
    {
        if (controllers.Length != ReplayControllerInput.ControllerCount)
            throw new ArgumentException($"Expected {ReplayControllerInput.ControllerCount} replay controller slots.",
                nameof(controllers));
        Span<byte> payload = stackalloc byte[PublicReplayFormat.FrameBytes];
        for (int slot = 0; slot < controllers.Length; slot++)
            PublicReplayFormat.WriteInput(payload.Slice(slot * PublicReplayFormat.ControllerBytes,
                PublicReplayFormat.ControllerBytes), controllers[slot]);
        stream.Write(payload);
    }
}
