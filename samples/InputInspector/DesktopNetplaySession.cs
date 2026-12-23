using System;
using System.IO;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Ikemen.Core;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;
using Ikemen.Godot;

/// <summary>Owns a desktop peer, its agreed game settings and its public recording.</summary>
internal sealed class DesktopNetplaySession : IDisposable
{
    private sealed record Connected(NetplayConnection Peer, ReplaySync Timing,
        DesktopStartupPlan Startup, DesktopNetplayRecording? Recording);

    private const InputBits ActionButtons = InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y
        | InputBits.Z | InputBits.S | InputBits.D | InputBits.W | InputBits.M;

    private readonly DesktopStartupPlan live;
    private readonly GodotInputSource devices;
    private readonly Func<int, int, bool, InputBits>? scriptedDelayInput;
    private readonly Func<int, int, bool, InputBits>? scriptedRollbackInput;
    private readonly bool loopbackOnly;
    private readonly CancellationTokenSource cancellation = new();
    private readonly Task<Connected> connection;
    private Task<ReplaySync>? synchronizing;
    private Task? loadingBarrier;
    private NetplayConnection? peer;
    private DesktopNetplayRecording? recording;
    private RollbackPeer? rollbackPeer;
    private int? rollbackStartTime;
    private InputBits previous1, previous2;
    private LocalButtonAssist localAssist;
    private bool awaitingRollbackSyncInput;
    private bool synchronizingFinalInput;
    private bool rollbackBattle;
    private bool disposed;
    private int delayPhase = -1, delayTick;

    public DesktopNetplaySession(DesktopStartupPlan startup, GodotInputSource devices, int port, string? address, int time,
        Func<int, int, bool, InputBits>? scriptedDelayInput = null,
        Func<int, int, bool, InputBits>? scriptedRollbackInput = null, bool recordPublicReplay = true,
        bool loopbackOnly = false, int? requiredLoopbackFrameDelay = null, int? initialMenuSeed = null)
    {
        live = startup;
        this.devices = devices;
        this.scriptedDelayInput = scriptedDelayInput;
        this.scriptedRollbackInput = scriptedRollbackInput;
        this.loopbackOnly = loopbackOnly;
        connection = Connect(port, address, time, recordPublicReplay, requiredLoopbackFrameDelay, initialMenuSeed,
            cancellation.Token);
    }

    public DesktopStartupPlan Startup { get; private set; } = null!;
    public ReplaySync Timing { get; private set; }
    public SynchronizedVersusSelection VersusSelection { get; } = new();
    public NetplayMenuRepeat Repeat { get; private set; } = null!;
    public (InputBits First, InputBits Second) Presses { get; private set; }
    public bool IsOpen { get; private set; }
    public bool UsesRollback { get; private set; }
    public bool LoopbackOnly => loopbackOnly;
    public int NetworkPhase => delayPhase;
    public bool PeerReturningFromRollback => rollbackBattle && peer?.PeerStoppedDelayInput == true;

    public bool CompleteConnection()
    {
        if (peer is null)
        {
            if (!connection.IsCompleted) return false;
            var connected = connection.GetAwaiter().GetResult();
            Startup = connected.Startup;
            peer = connected.Peer;
            recording = connected.Recording;
            Repeat = new(Startup.Configuration);
            UsesRollback = new DesktopGameplayOptions(Startup).Get(DesktopGameplayOption.RollbackNetcode) != 0;
            BeginInput(connected.Timing);
        }
        return IsOpen = ConfirmRollbackSyncInput();
    }

    public void Synchronize(int time, bool waitForLoading = false, bool forRollbackBattle = false,
        bool finalRollbackConfirmation = false)
    {
        if (!IsOpen || synchronizing is not null || awaitingRollbackSyncInput)
            throw new InvalidOperationException("Wait for the current network phase to open.");
        if (forRollbackBattle && !UsesRollback)
            throw new InvalidOperationException("This connection negotiated delay netplay.");

        rollbackPeer?.Dispose();
        rollbackPeer = null;
        rollbackStartTime = null;
        rollbackBattle = forRollbackBattle;
        synchronizingFinalInput = finalRollbackConfirmation;
        if (finalRollbackConfirmation)
        {
            var connected = peer!;
            var input = scriptedDelayInput is null
                ? SampleLocal(activeBattle: false)
                : new ReplayControllerInput(scriptedDelayInput(delayPhase + 1, 0, connected.IsHost), default);
            synchronizing = connected.SynchronizeFinalDelayInputAsync(input, HostTiming(connected, time), cancellation.Token);
        }
        else synchronizing = NextPhase(peer!, time, waitForLoading, cancellation.Token);
    }

    public bool PollLoadingReady()
    {
        loadingBarrier ??= peer!.WaitForLoadingAsync(cancellation.Token);
        if (!loadingBarrier.IsCompleted) return false;
        loadingBarrier.GetAwaiter().GetResult();
        return true;
    }

    public bool CompleteSynchronization()
    {
        if (synchronizing is { } ready)
        {
            if (!ready.IsCompleted) return false;
            var timing = ready.GetAwaiter().GetResult();
            synchronizing = null;
            if (synchronizingFinalInput)
            {
                synchronizingFinalInput = false;
                Timing = timing;
                return true;
            }
            BeginInput(timing);
        }
        else if (!awaitingRollbackSyncInput) return false;
        return ConfirmRollbackSyncInput();
    }

    /// <summary>Opens the UDP peer after the battle's TCP confirmation and returns the pre-confirmation clock.</summary>
    /// <remarks>The desktop session owns the UDP peer until the next TCP phase starts.</remarks>
    public (RollbackPeer Peer, int StartTime) OpenRollbackPeer()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (rollbackStartTime is not { } startTime)
            throw new InvalidOperationException("A rollback battle must synchronize before opening its UDP peer.");
        var options = new DesktopGameplayOptions(Startup);
        int frameDelay = options.Get(DesktopGameplayOption.RollbackFrameDelay);
        if (loopbackOnly)
        {
            bool host = peer!.IsHost;
            int localPort = host ? RollbackPeer.HostPort : RollbackPeer.GuestPort;
            int remotePort = host ? RollbackPeer.GuestPort : RollbackPeer.HostPort;
            rollbackPeer = new(new(IPAddress.Loopback, localPort), new(IPAddress.Loopback, remotePort), host, frameDelay,
                options.RollbackDisconnectNotifyStart, options.RollbackDisconnectTimeout);
        }
        else rollbackPeer = RollbackPeer.Open(peer!, frameDelay, options.RollbackDisconnectNotifyStart, options.RollbackDisconnectTimeout);
        rollbackStartTime = null;
        return (rollbackPeer, startTime);
    }

    public TwoPlayerInputFrame? ReadInput(long tick) => ReadInput(tick, waitingForLoading: false);

    public TwoPlayerInputFrame? ReadInput(long tick, bool waitingForLoading) =>
        ReadDelayInput(tick, waitingForLoading, activeBattle: false);

    public TwoPlayerInputFrame? ReadBattleInput(long tick, bool activeBattle) =>
        ReadDelayInput(tick, waitingForLoading: false, activeBattle: activeBattle);

    private TwoPlayerInputFrame? ReadDelayInput(long tick, bool waitingForLoading, bool activeBattle)
    {
        if (rollbackBattle)
            throw new InvalidOperationException("A rollback battle reads input over its UDP peer.");
        if (!peer!.TryAdvanceDelayInput(() => SampleDelayLocal(activeBattle), out var frame, waitingForLoading)) return null;
        var input = ToCombatInput(frame, tick);
        Presses = (input.Player1 & ~previous1, input.Player2 & ~previous2);
        (previous1, previous2) = (input.Player1, input.Player2);
        recording?.WriteFrame(frame);
        return input;
    }

    public void RecordRollbackInput(NetplayInputFrame frame) => recording?.WriteFrame(frame);

    internal static TwoPlayerInputFrame ToCombatInput(NetplayInputFrame frame, long tick)
    {
        var first = frame.ForSlot(1);
        var second = frame.ForSlot(2);
        return new(tick, first.Buttons, second.Buttons)
        {
            Analog1 = first.Analog, Analog2 = second.Analog,
            RoundSkipRequested = ((first.Buttons | second.Buttons) & ActionButtons) != 0,
        };
    }

    private ReplayControllerInput SampleLocal(bool activeBattle)
    {
        var (buttons, analog) = devices.SamplePlayer(1);
        // Only the sender can assist raw local samples. Confirmed and replay input
        // has already crossed this boundary and must retain its exact byte values.
        return new(localAssist.Filter(buttons, activeBattle && Startup.Configuration.ButtonAssist), analog);
    }

    private ReplayControllerInput SampleDelayLocal(bool activeBattle) => scriptedDelayInput is null
        ? SampleLocal(activeBattle)
        : new(scriptedDelayInput(delayPhase, delayTick++, peer!.IsHost), default);

    public ReplayControllerInput SampleRollbackLocal(int tick, bool activeBattle) => scriptedRollbackInput is null
        ? SampleLocal(activeBattle)
        : new(scriptedRollbackInput(delayPhase, tick, peer!.IsHost), default);

    private async Task<Connected> Connect(int port, string? address, int time, bool recordPublicReplay,
        int? requiredLoopbackFrameDelay, int? initialMenuSeed, CancellationToken token)
    {
        var settings = NetplaySessionSettings.Capture(live);
        NetplayConnection connected;
        if (address is null)
        {
            using var listener = loopbackOnly ? new NetplayListener(new IPEndPoint(IPAddress.Loopback, port)) : new NetplayListener(port);
            connected = await listener.AcceptAsync(token).ConfigureAwait(false);
        }
        else connected = await NetplayConnection.ConnectAsync(loopbackOnly ? IPAddress.Loopback.ToString() : address, port, token)
            .ConfigureAwait(false);

        DesktopNetplayRecording? output = null;
        try
        {
            if (loopbackOnly && !connected.RemoteEndPoint.Address.Equals(IPAddress.Loopback))
                throw new InvalidDataException("Rollback loopback requires a peer at 127.0.0.1.");
            // The original creates the file immediately after the greeting, even when settings later disagree.
            if (recordPublicReplay) output = DesktopNetplayRecording.TryOpen(live.ContentRoot);
            if (output is not null)
            {
                connected.SettingsAgreed += output.WriteHeader;
                connected.TimingExchanged += output.WriteSync;
            }
            DesktopStartupPlan negotiated = live;
            int? fixedMenuSeed = connected.IsHost && loopbackOnly && requiredLoopbackFrameDelay.HasValue
                ? initialMenuSeed : null;
            var timing = fixedMenuSeed is { } seed ? new ReplaySync(seed, time) : HostTiming(connected, time);
            var start = await connected.SynchronizeStartAsync(settings, timing, token,
                applyAgreedSettings: header => negotiated = NetplaySessionSettings.Apply(live, header)).ConfigureAwait(false);
            if (loopbackOnly)
            {
                var rollback = new DesktopGameplayOptions(negotiated);
                if (rollback.Get(DesktopGameplayOption.RollbackNetcode) == 0)
                    throw new InvalidDataException("The local peer must negotiate rollback netplay.");
                if (requiredLoopbackFrameDelay is { } delay && rollback.Get(DesktopGameplayOption.RollbackFrameDelay) != delay)
                    throw new InvalidDataException($"Menu rollback loopback requires a negotiated frame delay of {delay}.");
            }
            if (fixedMenuSeed.HasValue)
                Godot.GD.Print(FormattableString.Invariant($"Rollback menu acceptance initial seed: {start.Timing.Seed}"));
            return new(connected, start.Timing, negotiated, output);
        }
        catch
        {
            connected.Dispose();
            output?.Dispose();
            throw;
        }
    }

    private static async Task<ReplaySync> NextPhase(NetplayConnection peer, int time, bool loading, CancellationToken token)
    {
        if (loading) await peer.WaitForLoadingAsync(token).ConfigureAwait(false);
        return await peer.SynchronizeDelayPhaseAsync(HostTiming(peer, time), token).ConfigureAwait(false);
    }

    private static ReplaySync? HostTiming(NetplayConnection peer, int time) => peer.IsHost
        ? new ReplaySync(Random.Shared.Next(1, int.MaxValue), time) : null;

    private void BeginInput(ReplaySync timing)
    {
        loadingBarrier = null;
        Timing = timing;
        VersusSelection.Reseed(timing.Seed);
        Presses = default;
        previous1 = previous2 = InputBits.None;
        Repeat.Reset();
        localAssist.Reset();
        peer!.StartDelayInputPhase();
        delayPhase++;
        delayTick = 0;
        awaitingRollbackSyncInput = UsesRollback;
    }

    // Synchronize consumes a TCP sample before handing off to GGPO or starting the next menu.
    // The sample advances the connection clock but is absent from the public replay.
    private bool ConfirmRollbackSyncInput()
    {
        if (!awaitingRollbackSyncInput) return true;
        if (!peer!.TryAdvanceDelayInput(() => SampleDelayLocal(activeBattle: false), out var frame)) return false;
        if (rollbackBattle) rollbackStartTime = frame.Tick;
        awaitingRollbackSyncInput = false;
        return true;
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        cancellation.Cancel();
        cancellation.Dispose();
        rollbackPeer?.Dispose();
        peer?.Dispose();
        if (loadingBarrier is { } loading)
            _ = loading.ContinueWith(task => _ = task.Exception, CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        if (peer is null)
            _ = connection.ContinueWith(task =>
            {
                if (task.IsCompletedSuccessfully)
                {
                    task.Result.Peer.Dispose();
                    task.Result.Recording?.Dispose();
                }
                else _ = task.Exception;
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        else if (synchronizing is { } pending)
            _ = pending.ContinueWith(task =>
            {
                _ = task.Exception;
                recording?.Dispose();
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        else recording?.Dispose();
    }
}
