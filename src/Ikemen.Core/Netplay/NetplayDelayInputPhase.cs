// Ikemen GO v1.0.0 src/netplay.go: NetBuffer, Synchronize, Stop and update.
// See ../THIRD-PARTY-NOTICES.txt.

using System;
using System.Buffers.Binary;
using System.IO;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Ikemen.Core.Replay;

namespace Ikemen.Core.Netplay;

internal sealed class NetplayDelayInputPhase
{
    private const int Capacity = 32;
    private const int PhaseStop = -1;

    private readonly NetworkStream stream;
    private readonly bool isHost;
    private readonly int hostSlot, guestSlot;
    private readonly object gate = new();
    private readonly ReplayControllerInput[] local = new ReplayControllerInput[Capacity];
    private readonly ReplayControllerInput[] remote = new ReplayControllerInput[Capacity];
    private readonly SemaphoreSlim sendPulse = new(0, 1);
    private readonly SemaphoreSlim receivePulse = new(0, 1);
    private readonly Task sending, receiving;

    private int nextTime, retainedAt, localProduced, localSent, remoteReceived;
    private int delay, stoppedPolls;
    private bool localStopped, remoteStopped, aborted;
    private Exception? failure;

    public NetplayDelayInputPhase(NetworkStream stream, bool isHost, int hostSlot, int guestSlot,
        int time, int delay)
    {
        this.stream = stream;
        this.isHost = isHost;
        this.hostSlot = hostSlot;
        this.guestSlot = guestSlot;
        nextTime = retainedAt = localProduced = localSent = remoteReceived = time;
        this.delay = delay;
        sending = SendInputs();
        receiving = ReceiveInputs();
    }

    public bool PeerStopped
    {
        get { lock (gate) return remoteStopped; }
    }

    public bool TryAdvance(Func<ReplayControllerInput> sampleLocal, out NetplayInputFrame frame, bool waitingForLoading)
    {
        lock (gate)
        {
            ThrowIfUnavailable();
            frame = default;
            if (localStopped)
                return false;
            // The peer may reach the next screen first. Give the local host the original grace period.
            if (remoteStopped && !waitingForLoading && ++stoppedPolls > 60)
                throw new IOException("The other player stopped sending delay-netplay input.");

            int confirmedThrough = Math.Min(localSent, remoteReceived);
            int difference = remoteReceived + (delay >> 3) - localProduced;
            if (difference >= 0)
            {
                EnqueueSample(sampleLocal, retainedAt);
                if (delay > 0)
                    delay--;
            }
            else if (difference < -1)
                delay += 4;

            if (nextTime >= confirmedThrough)
                return false;

            int slot = nextTime & (Capacity - 1);
            var confirmed = isHost
                ? new NetplayInputFrame(nextTime, hostSlot, local[slot], guestSlot, remote[slot])
                : new NetplayInputFrame(nextTime, hostSlot, remote[slot], guestSlot, local[slot]);
            // Refill at the new retention point before publishing the frame, in case sampling fails.
            if (nextTime + 1 >= confirmedThrough)
                EnqueueSample(sampleLocal, nextTime);
            retainedAt = nextTime++;
            Pulse(receivePulse);
            frame = confirmed;
            return true;
        }
    }

    private void EnqueueSample(Func<ReplayControllerInput> sampleLocal, int retainFrom)
    {
        if (localProduced - retainFrom >= Capacity)
            return;

        var sample = sampleLocal();
        ThrowIfUnavailable();
        if ((short)sample.Buttons < 0)
            throw new ArgumentOutOfRangeException(nameof(sampleLocal), "A negative button mask ends a delay input phase.");
        local[localProduced++ & (Capacity - 1)] = sample;
        Pulse(sendPulse);
    }

    public async Task<(int Time, int Delay)> StopAsync(CancellationToken token)
    {
        lock (gate)
        {
            localStopped = true;
            Pulse(sendPulse);
            Pulse(receivePulse);
        }
        await Task.WhenAll(sending, receiving).WaitAsync(token).ConfigureAwait(false);
        lock (gate)
        {
            ThrowIfUnavailable();
            return (nextTime, delay);
        }
    }

    private async Task SendInputs()
    {
        var payload = new byte[PublicReplayFormat.ControllerBytes];
        try
        {
            while (true)
            {
                bool stop, hasInput;
                ReplayControllerInput input = default;
                lock (gate)
                {
                    if (aborted)
                        return;
                    stop = localStopped || remoteStopped;
                    hasInput = localSent < localProduced;
                    if (hasInput)
                        input = local[localSent & (Capacity - 1)];
                }

                if (stop)
                {
                    BinaryPrimitives.WriteInt16LittleEndian(payload, PhaseStop);
                    await stream.WriteAsync(payload.AsMemory(0, sizeof(short))).ConfigureAwait(false);
                    return;
                }
                if (!hasInput)
                {
                    await sendPulse.WaitAsync().ConfigureAwait(false);
                    continue;
                }

                PublicReplayFormat.WriteInput(payload, input);
                await stream.WriteAsync(payload).ConfigureAwait(false);
                lock (gate)
                    localSent++;
            }
        }
        catch (Exception error) { Fail(error); }
    }

    private async Task ReceiveInputs()
    {
        var payload = new byte[PublicReplayFormat.ControllerBytes];
        try
        {
            while (true)
            {
                bool hasSpace;
                lock (gate)
                {
                    if (aborted)
                        return;
                    hasSpace = localStopped || remoteReceived - retainedAt < Capacity;
                }

                if (!hasSpace)
                {
                    await receivePulse.WaitAsync().ConfigureAwait(false);
                    continue;
                }

                await stream.ReadExactlyAsync(payload.AsMemory(0, sizeof(short))).ConfigureAwait(false);
                if (BinaryPrimitives.ReadInt16LittleEndian(payload) < 0)
                {
                    lock (gate)
                    {
                        remoteStopped = true;
                        Pulse(sendPulse);
                    }
                    return;
                }
                // Drain complete frames during a stop: two adjacent signed axes can also be 0xffff.
                await stream.ReadExactlyAsync(payload.AsMemory(sizeof(short))).ConfigureAwait(false);
                lock (gate)
                {
                    if (!localStopped)
                        remote[remoteReceived++ & (Capacity - 1)] = PublicReplayFormat.ReadInput(payload);
                }
            }
        }
        catch (Exception error) { Fail(error); }
    }

    public void Abort()
    {
        lock (gate)
            AbortWaitingOperations();
    }

    private void AbortWaitingOperations()
    {
        aborted = true;
        Pulse(sendPulse);
        Pulse(receivePulse);
    }

    private void Fail(Exception error)
    {
        lock (gate)
        {
            if (aborted)
                return;
            failure = error;
            AbortWaitingOperations();
        }
        stream.Dispose();
    }

    private void ThrowIfUnavailable()
    {
        if (failure is { } error)
            throw new IOException("The delay-netplay connection was interrupted.", error);
        ObjectDisposedException.ThrowIf(aborted, this);
    }

    // Each pulse has one recipient and publishers serialize through the gate.
    private static void Pulse(SemaphoreSlim signal)
    {
        if (signal.CurrentCount == 0)
            signal.Release();
    }
}
