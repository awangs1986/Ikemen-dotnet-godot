// Ikemen GGPO b08e7d27b7f2 internal/protocol/protocol.go and transport/udp.go.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Ikemen.Core.Replay;

namespace Ikemen.Core.Netplay;

/// <summary>An input received for the remote player, indexed on the delayed GGPO timeline.</summary>
public readonly record struct RollbackRemoteInput(int Frame, ReplayControllerInput Input, uint? Checksum);

/// <summary>The two-player UDP input stream used by the pinned Ikemen GGPO fork.</summary>
/// <remarks>Call from the simulation thread. The peer owns its socket and never advances the fight.</remarks>
public sealed class RollbackPeer : IDisposable
{
    public const int HostPort = 7600, GuestPort = 7550;
    public const int PredictionLimit = 8, ChecksumDistance = 16;
    private const int SyncRounds = 5;
    private const int RunningInterval = 200, QualityInterval = 1000;
    private const int ReceiveCapacity = 64;
    private readonly Socket socket;
    private readonly IPEndPoint remote;
    private readonly bool isHost;
    private readonly byte frameDelay;
    private readonly int notifyAfter, disconnectAfter;
    private readonly ushort magic = (ushort)RandomNumberGenerator.GetInt32(1, ushort.MaxValue + 1);
    private readonly byte[] receiveBuffer = new byte[4096];
    private readonly byte[] sendBuffer = new byte[512];
    private readonly ReplayControllerInput[] sendInputs = new ReplayControllerInput[RollbackDatagram.MaxInputs];
    private readonly List<PendingInput> unacknowledged = new(RollbackDatagram.MaxInputs);
    private readonly Queue<RollbackRemoteInput> received = new();
    private ushort sequence, lastSequence, remoteMagic;
    private uint challenge;
    private int roundsRemaining = SyncRounds;
    private long lastReceived, lastSyncRequest, lastInputSent, lastQuality;
    private ulong qualityPing;
    private bool disposed;

    private readonly record struct PendingInput(int Frame, ReplayControllerInput Input, uint Checksum);

    public bool IsHost => isHost;
    public int FrameDelay => frameDelay;
    public IPEndPoint LocalEndPoint => (IPEndPoint)socket.LocalEndPoint!;
    public bool Ready => roundsRemaining == 0 && !Disconnected;
    public bool Interrupted { get; private set; }
    public bool Disconnected { get; private set; }
    public int LastLocalFrame { get; private set; } = -1;
    public int LastRemoteFrame { get; private set; } = -1;
    public int AcknowledgedLocalFrame { get; private set; } = -1;
    public int? RemoteFrameDelay { get; private set; }
    public long? RoundTripMilliseconds { get; private set; }

    /// <summary>Opens the original host or guest port for a connected TCP peer.</summary>
    public static RollbackPeer Open(NetplayConnection connection, int frameDelay, int notifyAfter, int disconnectAfter)
    {
        ArgumentNullException.ThrowIfNull(connection);
        bool host = connection.IsHost;
        return new(new IPEndPoint(IPAddress.Any, host ? HostPort : GuestPort),
            new IPEndPoint(connection.RemoteEndPoint.Address, host ? GuestPort : HostPort),
            host, frameDelay, notifyAfter, disconnectAfter);
    }

    public RollbackPeer(IPEndPoint local, IPEndPoint remote, bool isHost, int frameDelay,
        int notifyAfter = 1000, int disconnectAfter = 3000)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(remote);
        if (local.AddressFamily != AddressFamily.InterNetwork || remote.AddressFamily != AddressFamily.InterNetwork)
            throw new NotSupportedException("The original Ikemen GGPO transport uses IPv4.");
        ArgumentOutOfRangeException.ThrowIfZero(remote.Port);
        ArgumentOutOfRangeException.ThrowIfNegative(frameDelay);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(frameDelay, byte.MaxValue);
        ArgumentOutOfRangeException.ThrowIfNegative(notifyAfter);
        ArgumentOutOfRangeException.ThrowIfNegative(disconnectAfter);
        this.remote = new(remote.Address, remote.Port);
        this.isHost = isHost;
        this.frameDelay = (byte)frameDelay;
        this.notifyAfter = notifyAfter;
        this.disconnectAfter = disconnectAfter;
        socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
        try
        {
            socket.Bind(local);
            socket.Blocking = false;
            SendSyncRequest();
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    /// <summary>Processes datagrams, retransmission and connection status without blocking.</summary>
    public void Poll()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (Disconnected) return;
        EndPoint sender = new IPEndPoint(IPAddress.Any, 0);
        for (int count = 0; count < 128 && socket.Poll(0, SelectMode.SelectRead); count++)
        {
            int length;
            try { length = socket.ReceiveFrom(receiveBuffer, ref sender); }
            catch (SocketException error) when (error.SocketErrorCode is SocketError.WouldBlock
                or SocketError.ConnectionReset or SocketError.MessageSize) { break; }
            if (remote.Equals(sender)) ReadPacket(receiveBuffer.AsSpan(0, length));
            if (Disconnected) return;
        }

        long now = Environment.TickCount64;
        if (!Ready)
        {
            if (now - lastSyncRequest >= (roundsRemaining == SyncRounds ? 500 : 2000)) SendSyncRequest();
            return;
        }

        long silence = now - lastReceived;
        Interrupted = notifyAfter > 0 && silence >= notifyAfter;
        if (disconnectAfter > 0 && silence >= disconnectAfter)
        {
            Disconnected = true;
            return;
        }

        // Receiving and acknowledging the other player's inputs cannot postpone our resends.
        if (now - lastInputSent >= RunningInterval) SendInputs();
        if (now - lastQuality >= QualityInterval) SendQualityReport(now);
    }

    /// <summary>Queues the next delayed local input, or waits without consuming it when the send window is full.</summary>
    public bool TrySendInput(int frame, ReplayControllerInput input, uint checksum = 0) =>
        TrySampleAndSendInput(frame, () => input, out _, checksum);

    /// <summary>Samples and queues an input only when the next wire slot is available.</summary>
    public bool TrySampleAndSendInput(int frame, Func<ReplayControllerInput> sample,
        out ReplayControllerInput input, uint checksum = 0)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        input = default;
        if (frame < 0 || LastLocalFrame >= 0 && frame != LastLocalFrame + 1)
            throw new ArgumentOutOfRangeException(nameof(frame), "Rollback inputs must be consecutive.");
        if (!Ready || unacknowledged.Count == RollbackDatagram.MaxInputs) return false;
        input = sample();
        unacknowledged.Add(new(frame, input, checksum));
        LastLocalFrame = frame;
        SendInputs();
        return true;
    }

    public bool TryReadInput(out RollbackRemoteInput input) => received.TryDequeue(out input);

    /// <summary>Requests a disconnect from the remote peer.</summary>
    public void Disconnect()
    {
        if (disposed || Disconnected) return;
        if (Ready) SendInputs(disconnecting: true);
        Disconnected = true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        socket.Dispose();
    }

    private void ReadPacket(ReadOnlySpan<byte> packet)
    {
        if (!RollbackDatagram.TryReadHeader(packet, out var header)) return;
        bool handshake = header.Type is RollbackMessage.SyncRequest or RollbackMessage.SyncReply;
        if (!handshake && (!Ready || header.Magic != remoteMagic ||
            unchecked((ushort)(header.Sequence - lastSequence)) > 32768))
            return;

        switch (header.Type)
        {
            case RollbackMessage.SyncRequest when packet.Length >= 13:
                if (Ready && header.Magic != remoteMagic) return;
                RemoteFrameDelay = packet[12];
                SendValue(RollbackMessage.SyncReply, BinaryPrimitives.ReadUInt32BigEndian(packet[5..]));
                if (!Ready) return;
                break;
            case RollbackMessage.SyncReply when packet.Length >= 9:
                if (!Ready)
                {
                    if (BinaryPrimitives.ReadUInt32BigEndian(packet[5..]) != challenge) return;
                    if (--roundsRemaining == 0) remoteMagic = header.Magic;
                    else SendSyncRequest();
                }
                else if (header.Magic != remoteMagic) return;
                break;
            case RollbackMessage.Input:
                if (!ReadInputs(packet)) return;
                break;
            case RollbackMessage.InputAck when packet.Length >= 9:
                Acknowledge(BinaryPrimitives.ReadInt32BigEndian(packet[5..]));
                break;
            case RollbackMessage.QualityReport when packet.Length >= 14:
                RollbackDatagram.WriteHeader(sendBuffer, NextHeader(RollbackMessage.QualityReply));
                packet.Slice(6, 8).CopyTo(sendBuffer.AsSpan(5));
                Send(13);
                break;
            case RollbackMessage.QualityReply when packet.Length >= 13:
                if (BinaryPrimitives.ReadUInt64BigEndian(packet[5..]) == qualityPing)
                    RoundTripMilliseconds = Environment.TickCount64 - lastQuality;
                break;
            case RollbackMessage.KeepAlive:
                break;
            default:
                return;
        }
        lastSequence = header.Sequence;
        lastReceived = Environment.TickCount64;
        Interrupted = false;
    }

    private bool ReadInputs(ReadOnlySpan<byte> packet)
    {
        if (!RollbackDatagram.TryReadInput(packet, out int start, out int ack, out uint checksum,
            out bool disconnecting, out var payload))
            return false;
        Acknowledge(ack);
        if (disconnecting)
        {
            Disconnected = true;
            return true;
        }
        if (payload.IsEmpty) return true;
        if (LastRemoteFrame >= 0 && start > LastRemoteFrame + 1) return false;

        int count = payload.Length / RollbackDatagram.InputBytes;
        for (int index = Math.Max(0, LastRemoteFrame - start + 1);
            index < count && received.Count < ReceiveCapacity; index++)
        {
            var input = PublicReplayFormat.ReadInput(payload[(index * RollbackDatagram.InputBytes)..]);
            LastRemoteFrame = start + index;
            received.Enqueue(new(LastRemoteFrame, input, index == count - 1 ? checksum : null));
        }
        if (LastRemoteFrame >= 0) SendValue(RollbackMessage.InputAck, unchecked((uint)LastRemoteFrame));
        return true;
    }

    private void Acknowledge(int frame)
    {
        if (frame <= AcknowledgedLocalFrame || frame > LastLocalFrame) return;
        AcknowledgedLocalFrame = frame;
        // The original retains the acknowledged frame itself in the next datagram.
        int discard = 0;
        while (discard < unacknowledged.Count && unacknowledged[discard].Frame < frame) discard++;
        unacknowledged.RemoveRange(0, discard);
    }

    private void SendInputs(bool disconnecting = false)
    {
        lastInputSent = Environment.TickCount64;
        for (int index = 0; index < unacknowledged.Count; index++) sendInputs[index] = unacknowledged[index].Input;
        int start = unacknowledged.Count == 0 ? 0 : unacknowledged[0].Frame;
        uint checksum = unacknowledged.Count == 0 ? 0 : unacknowledged[^1].Checksum;
        Send(RollbackDatagram.WriteInput(sendBuffer, NextHeader(RollbackMessage.Input), isHost,
            LastLocalFrame, LastRemoteFrame, start, sendInputs.AsSpan(0, unacknowledged.Count),
            checksum, disconnecting));
    }

    private void SendSyncRequest()
    {
        lastSyncRequest = Environment.TickCount64;
        challenge = (uint)RandomNumberGenerator.GetInt32(ushort.MaxValue + 1);
        RollbackDatagram.WriteHeader(sendBuffer, NextHeader(RollbackMessage.SyncRequest));
        BinaryPrimitives.WriteUInt32BigEndian(sendBuffer.AsSpan(5), challenge);
        sendBuffer.AsSpan(9, 3).Clear();
        sendBuffer[12] = frameDelay;
        Send(13);
    }

    private void SendValue(RollbackMessage type, uint value)
    {
        RollbackDatagram.WriteHeader(sendBuffer, NextHeader(type));
        BinaryPrimitives.WriteUInt32BigEndian(sendBuffer.AsSpan(5), value);
        Send(9);
    }

    private void SendQualityReport(long now)
    {
        lastQuality = now;
        qualityPing = (ulong)DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        RollbackDatagram.WriteHeader(sendBuffer, NextHeader(RollbackMessage.QualityReport));
        sendBuffer[5] = 0;
        BinaryPrimitives.WriteUInt64BigEndian(sendBuffer.AsSpan(6), qualityPing);
        Send(14);
    }

    private RollbackHeader NextHeader(RollbackMessage type) => new(magic, unchecked(sequence++), type);

    private void Send(int length)
    {
        try { socket.SendTo(sendBuffer.AsSpan(0, length), SocketFlags.None, remote); }
        catch (SocketException error) when (error.SocketErrorCode is SocketError.WouldBlock or SocketError.NoBufferSpaceAvailable)
        {
            // The next poll or local input retransmits any unacknowledged inputs.
        }
    }
}
