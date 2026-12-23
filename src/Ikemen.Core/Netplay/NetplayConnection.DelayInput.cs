using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Ikemen.Core.Replay;

namespace Ikemen.Core.Netplay;

/// <summary>One confirmed delay-netplay frame, in fixed host and guest controller order.</summary>
public readonly record struct NetplayInputFrame(int Tick, int HostSlot, ReplayControllerInput Host,
    int GuestSlot, ReplayControllerInput Guest)
{
    /// <summary>Returns the confirmed input for a one-based controller slot.</summary>
    public ReplayControllerInput ForSlot(int slot) => slot == HostSlot ? Host : slot == GuestSlot ? Guest : default;
}

public sealed partial class NetplayConnection
{
    private readonly SemaphoreSlim delayTransition = new(1, 1);
    private NetplayDelayInputPhase? delayPhase;
    private int wireTime, wireDelay, disposed;
    private bool initialTimingExchanged, delayInputReady;

    /// <summary>Whether the remote peer has explicitly ended the current TCP input phase.</summary>
    public bool PeerStoppedDelayInput => Volatile.Read(ref delayPhase)?.PeerStopped == true;

    /// <summary>Starts the input stream after synchronization. Controller slots are one-based.</summary>
    public void StartDelayInputPhase(int hostSlot = 1, int guestSlot = 2)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(hostSlot, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hostSlot, ReplayControllerInput.ControllerCount);
        ArgumentOutOfRangeException.ThrowIfLessThan(guestSlot, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(guestSlot, ReplayControllerInput.ControllerCount);
        if (hostSlot == guestSlot)
            throw new ArgumentException("Host and guest must use distinct controller slots.", nameof(guestSlot));
        if (!delayTransition.Wait(0))
            throw new InvalidOperationException("Wait for the current delay-netplay transition to finish.");

        try
        {
            CheckDelaySynchronization();
            if (!delayInputReady)
                throw new InvalidOperationException("Synchronize before starting another delay input phase.");
            Volatile.Write(ref delayPhase, new NetplayDelayInputPhase(client.GetStream(), IsHost,
                hostSlot, guestSlot, wireTime, wireDelay));
            delayInputReady = false;
        }
        finally { delayTransition.Release(); }
    }

    /// <summary>
    /// Samples the local device when there is space. Returns a frame only after both inputs are confirmed.
    /// Call from the gameplay thread. A false result leaves the current logic frame unchanged.
    /// </summary>
    public bool TryAdvanceDelayInput(Func<ReplayControllerInput> sampleLocal, out NetplayInputFrame frame) =>
        TryAdvanceDelayInput(sampleLocal, out frame, waitingForLoading: false);

    /// <summary>Allows a peer at the VS loading barrier to stop while local assets are still loading.</summary>
    public bool TryAdvanceDelayInput(Func<ReplayControllerInput> sampleLocal, out NetplayInputFrame frame,
        bool waitingForLoading)
    {
        ArgumentNullException.ThrowIfNull(sampleLocal);
        var phase = Volatile.Read(ref delayPhase)
            ?? throw new InvalidOperationException("The delay input phase has not started.");
        try { return phase.TryAdvance(sampleLocal, out frame, waitingForLoading); }
        catch (IOException)
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Exchanges the end-of-phase markers and drains frames already in flight.</summary>
    public Task StopDelayInputAsync(CancellationToken cancellationToken = default) =>
        ChangeDelayPhaseAsync(StopDelayPhaseAsync, cancellationToken);

    /// <summary>Synchronizes a new phase at the current confirmed connection time.</summary>
    public Task<ReplaySync> SynchronizeDelayPhaseAsync(ReplaySync? hostTiming = null,
        CancellationToken cancellationToken = default) =>
        SynchronizeDelayPhaseAsync(hostTiming, finalInput: null, cancellationToken);

    /// <summary>Synchronizes the final phase and exchanges its single confirmation input before disconnecting.</summary>
    public Task<ReplaySync> SynchronizeFinalDelayInputAsync(ReplayControllerInput localInput,
        ReplaySync? hostTiming = null, CancellationToken cancellationToken = default)
    {
        if ((short)localInput.Buttons < 0)
            throw new ArgumentOutOfRangeException(nameof(localInput), "A negative button mask ends a delay input phase.");
        return SynchronizeDelayPhaseAsync(hostTiming, localInput, cancellationToken);
    }

    private async Task<ReplaySync> SynchronizeDelayPhaseAsync(ReplaySync? hostTiming,
        ReplayControllerInput? finalInput, CancellationToken cancellationToken)
    {
        if (IsHost != hostTiming.HasValue)
            throw new ArgumentException("Only the host supplies synchronization timing.", nameof(hostTiming));

        ReplaySync timing = default;
        await ChangeDelayPhaseAsync(async token =>
        {
            await StopDelayPhaseAsync(token).ConfigureAwait(false);
            var stream = client.GetStream();
            timing = await ExchangeTimingAsync(stream, hostTiming, wireTime, token).ConfigureAwait(false);
            if (finalInput is { } input)
            {
                // The original CLI exits after one confirmed sample. Reading the next sample
                // would race with a valid close immediately following this exchange.
                var payload = new byte[PublicReplayFormat.ControllerBytes];
                PublicReplayFormat.WriteInput(payload, input);
                await stream.WriteAsync(payload, token).ConfigureAwait(false);
                await stream.ReadExactlyAsync(payload.AsMemory(0, sizeof(short)), token).ConfigureAwait(false);
                if (BinaryPrimitives.ReadInt16LittleEndian(payload) < 0)
                    throw new InvalidDataException("The peer stopped before confirming the final delay-netplay input.");
                await stream.ReadExactlyAsync(payload.AsMemory(sizeof(short)), token).ConfigureAwait(false);
                wireTime++;
            }
            delayInputReady = !finalInput.HasValue;
        }, cancellationToken).ConfigureAwait(false);
        return timing;
    }

    /// <summary>Waits for both peers to finish loading, then resets the connection time.</summary>
    public Task WaitForLoadingAsync(CancellationToken cancellationToken = default) =>
        ChangeDelayPhaseAsync(async token =>
        {
            const byte ready = 0xc7, acknowledged = 0x7c;
            await StopDelayPhaseAsync(token).ConfigureAwait(false);
            var stream = client.GetStream();
            var marker = new byte[1];

            if (IsHost)
            {
                marker[0] = ready;
                await stream.WriteAsync(marker, token).ConfigureAwait(false);
                await ReadLoadingMarker(ready).ConfigureAwait(false);
                marker[0] = acknowledged;
                await stream.WriteAsync(marker, token).ConfigureAwait(false);
            }
            else
            {
                await ReadLoadingMarker(ready).ConfigureAwait(false);
                await stream.WriteAsync(marker, token).ConfigureAwait(false);
                await ReadLoadingMarker(acknowledged).ConfigureAwait(false);
            }

            wireTime = 0;
            delayInputReady = false;

            async Task ReadLoadingMarker(byte expected)
            {
                await stream.ReadExactlyAsync(marker, token).ConfigureAwait(false);
                if (marker[0] != expected)
                    throw new InvalidDataException("Synchronization error");
            }
        }, cancellationToken);

    private async Task StopDelayPhaseAsync(CancellationToken token)
    {
        if (Volatile.Read(ref delayPhase) is not { } phase)
            return;
        (wireTime, wireDelay) = await phase.StopAsync(token).ConfigureAwait(false);
        Volatile.Write(ref delayPhase, null);
    }

    private async Task ChangeDelayPhaseAsync(Func<CancellationToken, Task> transition, CancellationToken token)
    {
        await delayTransition.WaitAsync(token).ConfigureAwait(false);
        try
        {
            CheckDelaySynchronization();
            try { await transition(token).ConfigureAwait(false); }
            catch
            {
                Dispose();
                throw;
            }
        }
        finally { delayTransition.Release(); }
    }

    private void CheckDelaySynchronization()
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref disposed) != 0, this);
        if (!Volatile.Read(ref initialTimingExchanged))
            throw new InvalidOperationException("Synchronize the connection before exchanging delay input.");
    }
}
