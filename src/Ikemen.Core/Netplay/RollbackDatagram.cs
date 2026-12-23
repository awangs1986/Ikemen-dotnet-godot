// Ikemen GGPO b08e7d27b7f2 internal/messages/message.go.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Buffers.Binary;
using Ikemen.Core.Replay;

namespace Ikemen.Core.Netplay;

internal enum RollbackMessage : byte
{
    SyncRequest = 1,
    SyncReply,
    Input,
    QualityReport,
    QualityReply,
    KeepAlive,
    InputAck,
}

internal readonly record struct RollbackHeader(ushort Magic, ushort Sequence, RollbackMessage Type);

internal static class RollbackDatagram
{
    internal const int HeaderBytes = 5;
    internal const int InputBytes = PublicReplayFormat.ControllerBytes;
    private const int StatusSlots = 4, StatusBytes = 5;
    private const int InputOffset = HeaderBytes + 1 + StatusSlots * StatusBytes;
    private const int InputHeaderBytes = InputOffset + 17;
    internal const int MaxInputs = byte.MaxValue / InputBytes;

    internal static bool TryReadHeader(ReadOnlySpan<byte> packet, out RollbackHeader header)
    {
        header = default;
        if (packet.Length < HeaderBytes || packet[4] is < 1 or > (byte)RollbackMessage.InputAck) return false;
        header = new(BinaryPrimitives.ReadUInt16BigEndian(packet),
            BinaryPrimitives.ReadUInt16BigEndian(packet[2..]), (RollbackMessage)packet[4]);
        return header.Magic != 0;
    }

    internal static int WriteHeader(Span<byte> packet, RollbackHeader header)
    {
        BinaryPrimitives.WriteUInt16BigEndian(packet, header.Magic);
        BinaryPrimitives.WriteUInt16BigEndian(packet[2..], header.Sequence);
        packet[4] = (byte)header.Type;
        return HeaderBytes;
    }

    internal static int WriteInput(Span<byte> packet, RollbackHeader header, bool isHost,
        int localFrame, int remoteFrame, int startFrame, ReadOnlySpan<ReplayControllerInput> inputs,
        uint checksum, bool disconnecting)
    {
        // InputPacket.PacketSize includes one byte of Go struct padding after the serialized data.
        int length = InputHeaderBytes + inputs.Length * InputBytes + 1;
        packet[..length].Clear();
        WriteHeader(packet, header);
        packet[5] = StatusSlots;
        for (int slot = 0; slot < StatusSlots; slot++)
        {
            int frame = slot switch { 0 => isHost ? localFrame : remoteFrame, 1 => isHost ? remoteFrame : localFrame, _ => -1 };
            BinaryPrimitives.WriteInt32BigEndian(packet[(6 + slot * StatusBytes + 1)..], frame);
        }

        var fields = packet[InputOffset..];
        BinaryPrimitives.WriteInt32BigEndian(fields, startFrame);
        fields[4] = disconnecting ? (byte)1 : (byte)0;
        BinaryPrimitives.WriteInt32BigEndian(fields[5..], remoteFrame);
        BinaryPrimitives.WriteUInt32BigEndian(fields[9..], checksum);
        byte inputSize = inputs.IsEmpty ? (byte)0 : (byte)InputBytes;
        BinaryPrimitives.WriteUInt16BigEndian(fields[13..], inputSize);
        fields[15] = inputSize;
        fields[16] = (byte)(inputs.Length * InputBytes);
        for (int index = 0; index < inputs.Length; index++)
            PublicReplayFormat.WriteInput(packet[(InputHeaderBytes + index * InputBytes)..], inputs[index]);
        return length;
    }

    internal static bool TryReadInput(ReadOnlySpan<byte> packet, out int startFrame, out int ackFrame,
        out uint checksum, out bool disconnecting, out ReadOnlySpan<byte> inputs)
    {
        startFrame = ackFrame = 0;
        checksum = 0;
        disconnecting = false;
        inputs = default;
        if (packet.Length < InputHeaderBytes || packet[5] != StatusSlots) return false;

        var fields = packet[InputOffset..];
        int size = fields[15], length = fields[16];
        if (length % InputBytes != 0 || fields.Length < 17 + length ||
            size != (length == 0 ? 0 : InputBytes) ||
            BinaryPrimitives.ReadUInt16BigEndian(fields[13..]) != size)
            return false;

        startFrame = BinaryPrimitives.ReadInt32BigEndian(fields);
        if (startFrame < 0 || startFrame > int.MaxValue - length / InputBytes) return false;
        ackFrame = BinaryPrimitives.ReadInt32BigEndian(fields[5..]);
        if (ackFrame < -1) return false;
        checksum = BinaryPrimitives.ReadUInt32BigEndian(fields[9..]);
        disconnecting = fields[4] != 0;
        inputs = fields.Slice(17, length);
        return true;
    }
}
