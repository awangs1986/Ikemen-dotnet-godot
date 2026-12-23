using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;

public partial class RollbackRepeatedCorrectionsCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            await Check(args[0], args[1]);
            GetTree().Quit();
        }
        catch (Exception exception)
        {
            GD.PrintErr(exception);
            GetTree().Quit(1);
        }
    }

    private async Task Check(string content, string receipt)
    {
        const string fighter = "chars/hit-confirm/robot.def";
        var definition = MatchDefinition.Load(content, fighter, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", roundTimeTicks: 240, matchWins: 1);
        await CheckMismatchAheadOfLocalCarrier(definition, lastLocalFrame: 42);
        await CheckMismatchAheadOfLocalCarrier(definition, lastLocalFrame: 43);
        await CheckMismatchAheadOfLocalCarrier(definition, lastLocalFrame: 42, exit: DrainExit.NoAcknowledgment);
        await CheckMismatchAheadOfLocalCarrier(definition, lastLocalFrame: 42, exit: DrainExit.PeerDisconnect);
        await CheckMismatchBeforeLocalSample(definition);

        using var relay = new InputRelay();
        using var hostPeer = new RollbackPeer(new(IPAddress.Loopback, 0), relay.HostAddress, isHost: true, frameDelay: 0);
        using var guestPeer = new RollbackPeer(new(IPAddress.Loopback, 0), relay.GuestAddress, isHost: false, frameDelay: 0);
        relay.Connect(hostPeer.LocalEndPoint, guestPeer.LocalEndPoint);
        var host = new DesktopRollbackBattle(hostPeer, NewMatch());
        var guest = new DesktopRollbackBattle(guestPeer, NewMatch());
        var hostConfirmed = new List<ConfirmedRollbackFrame>();
        var guestConfirmed = new List<ConfirmedRollbackFrame>();
        var attempts = new Dictionary<int, List<InputBits>>();
        var corrections = new List<int>();

        await Until(() =>
        {
            AdvanceHostTransport();
            return hostPeer.Ready && guestPeer.Ready;
        }, "handshake");

        await DelayAt(12, InputBits.None, InputBits.Right);
        await DelayAt(28, InputBits.Right, InputBits.Left);
        await Until(() =>
        {
            AdvanceHost();
            relay.Pump();
            AdvanceGuest();
            relay.Pump();
            return host.Settled(peerReturningToTcp: false) && guest.Settled(peerReturningToTcp: false);
        }, "settlement");

        int length = hostConfirmed.Count;
        if (length < 28 || guestConfirmed.Count != length || host.Match.WinnerTeam != 1 || guest.Match.WinnerTeam != 1)
            throw new InvalidOperationException($"Both sides must settle one P1 win (host={host.Match.WinnerTeam}, guest={guest.Match.WinnerTeam}, lengths={hostConfirmed.Count}/{guestConfirmed.Count}).");
        var direct = NewMatch();
        for (int i = 0; i < length; i++)
        {
            var p1 = HostInput(i);
            var p2 = GuestInput(i);
            var sample = new NetplayInputFrame(i, 1, p1, 2, p2);
            bool terminal = direct.Match.Complete;
            var (expected, ended) = Simulate(direct, sample, terminal);
            CheckPublished(hostConfirmed[i]);
            CheckPublished(guestConfirmed[i]);

            void CheckPublished(ConfirmedRollbackFrame frame)
            {
                if (frame.Input.Tick != i || frame.Input.ForSlot(1) != p1 || frame.Input.ForSlot(2) != p2 ||
                    frame.Outcome.Checksum != expected.Checksum || frame.Outcome.AtPresentationBoundary != expected.AtPresentationBoundary ||
                    !frame.Outcome.Announcements.SequenceEqual(expected.Announcements) ||
                    frame.Outcome.Combat?.Player1.Position != expected.Combat?.Player1.Position ||
                    frame.Outcome.Combat?.Player2.Life != expected.Combat?.Player2.Life ||
                    frame.Ended != ended || frame.PostMatch != terminal)
                    throw new InvalidOperationException($"Published rollback frame {i} differs from direct execution.");
            }
        }
        for (int i = 0; i < 12; i++)
        {
            AdvanceHost();
            relay.Pump();
            AdvanceGuest();
            relay.Pump();
        }
        if (direct.Match.WinnerTeam != 1 || hostConfirmed.Count != length || guestConfirmed.Count != length ||
            hostConfirmed.Count(frame => frame.Ended) != 1 || guestConfirmed.Count(frame => frame.Ended) != 1 ||
            !hostConfirmed[^1].Ended || !guestConfirmed[^1].Ended)
            throw new InvalidOperationException("The settlement was missing or published more than once.");

        File.WriteAllText(receipt, JsonSerializer.Serialize(new
        {
            corrections,
            samples = corrections.Select(frame => new { frame, guestButtons = attempts[frame].Select(bits => (int)bits) }),
            recomputedPerCorrection = 4,
            discardedInputDatagrams = relay.Drops,
            recoveredInputDatagrams = relay.Recoveries,
            recoveryWithoutNewGuestSample = true,
            confirmed = length,
            firstConfirmed = 0,
            lastConfirmed = length - 1,
            winner = direct.Match.WinnerTeam,
            terminalPublicationsPerPeer = 1,
            extraPollsPerPeer = 12
        }, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        GD.Print($"PASS T56 two local UDP corrections, {length} consecutive confirmed frames and one settlement per peer");

        async Task DelayAt(int start, InputBits predicted, InputBits corrected)
        {
            await Until(() =>
            {
                if (host.NextInputTick < start) AdvanceHost();
                relay.Pump();
                if (guest.NextInputTick < start) AdvanceGuest();
                relay.Pump();
                return host.NextInputTick == start && guest.NextInputTick == start &&
                    hostPeer.LastRemoteFrame == start - 1;
            }, $"align at {start}", AdvanceHostTransport);

            // The guest continues its normal file-free input path. The localhost UDP relay
            // discards actual payload datagrams, before the host can receive them.
            relay.StartLoss(start);
            for (int i = 0; i < 4; i++)
            {
                AdvanceHost();
                relay.Pump();
                AdvanceGuest();
                relay.Pump();
            }
            relay.EndLoss();
            if (host.NextInputTick != start + 4 || attempts[start].Count != 1 ||
                attempts[start][0] != predicted || hostConfirmed.Any(frame => frame.Input.Tick >= start))
                throw new InvalidOperationException($"Prediction {start} was missing, wrong or published before confirmation.");
            // Do not sample another guest input to recover it. Poll only, so the
            // production resend timer must recover the unacknowledged payload.
            int lastGuestSample = guestPeer.LastLocalFrame;
            await Until(() =>
            {
                AdvanceHostTransport();
                return relay.Recovered(start);
            }, $"resend {start}");
            if (guestPeer.LastLocalFrame != lastGuestSample)
                throw new InvalidOperationException("Recovery unexpectedly required a new guest sample.");
            await Until(() =>
            {
                AdvanceGuest();
                relay.Pump();
                AdvanceHost();
                relay.Pump();
                return attempts[start].Count > 1 && hostConfirmed.Count > start;
            }, $"correct {start}");
            if (Enumerable.Range(start, 4).Any(frame => attempts[frame].Count != 2 ||
                attempts[frame][0] != predicted || attempts[frame][1] != corrected))
                throw new InvalidOperationException($"The correction did not recompute all four predicted passes at {start}.");
            relay.RequireRecovered(start);
            corrections.Add(start);
        }

        void AdvanceHostTransport()
        {
            relay.Pump();
            hostPeer.Poll();
            guestPeer.Poll();
            relay.Pump();
        }

        void AdvanceHost()
        {
            host.Advance(() => HostInput(host.NextInputTick), (match, frame, settling) =>
            {
                if (!attempts.TryGetValue(frame.Tick, out var samples)) attempts[frame.Tick] = samples = [];
                samples.Add(frame.ForSlot(2).Buttons);
                return Simulate(match, frame, settling);
            }, hostConfirmed.Add);
        }

        void AdvanceGuest() => guest.Advance(() => GuestInput(guest.NextInputTick), Simulate, guestConfirmed.Add);
        RollbackMatch NewMatch() => new(definition.StartRollback(783, preMatchTime: 0, connectionTime: 0), 60);
    }

    private async Task CheckMismatchBeforeLocalSample(MatchDefinition definition)
    {
        using var relay = new InputRelay();
        using var hostPeer = new RollbackPeer(new(IPAddress.Loopback, 0), relay.HostAddress, isHost: true, frameDelay: 0);
        using var guestPeer = new RollbackPeer(new(IPAddress.Loopback, 0), relay.GuestAddress, isHost: false, frameDelay: 0);
        relay.Connect(hostPeer.LocalEndPoint, guestPeer.LocalEndPoint);
        var host = new DesktopRollbackBattle(hostPeer,
            new RollbackMatch(definition.StartRollback(783, preMatchTime: 0, connectionTime: 0), 60));
        await Until(() =>
        {
            relay.Pump();
            hostPeer.Poll();
            guestPeer.Poll();
            return hostPeer.Ready && guestPeer.Ready;
        }, "desync handshake");

        int carrier = RollbackPeer.ChecksumDistance;
        uint frameZeroChecksum = 0;
        int published = 0;
        for (int tick = 0; tick < carrier; tick++)
        {
            if (!guestPeer.TrySendInput(tick, default))
                throw new InvalidOperationException("The remote sample could not be sent.");
            await Until(() => ReceiveAtHost(tick), $"receive input {tick}");
            host.Advance(() => default, (match, frame, settling) =>
            {
                var step = Simulate(match, frame, settling);
                if (frame.Tick == 0) frameZeroChecksum = step.Item1.Checksum;
                return step;
            }, _ => published++);
            relay.Pump();
            guestPeer.Poll();
        }

        if (host.NextInputTick != carrier || hostPeer.LastLocalFrame != carrier - 1 || published != carrier)
            throw new InvalidOperationException("The mismatch must arrive before sampling the corresponding local slot.");
        if (!guestPeer.TrySendInput(carrier, default, frameZeroChecksum ^ 1u))
            throw new InvalidOperationException("The remote mismatching checksum could not be sent.");
        await Until(() => ReceiveAtHost(carrier), "receive desync carrier");

        int samples = 0;
        var realInput = new ReplayControllerInput(InputBits.Left, default);
        await Until(() =>
        {
            relay.Pump();
            guestPeer.Poll();
            relay.Pump();
            try
            {
                host.Advance(() => { samples++; return realInput; },
                    (_, _, _) => throw new InvalidOperationException("The desync carrier must not simulate."),
                    _ => throw new InvalidOperationException("The desync carrier must not publish."));
                return false;
            }
            catch (RollbackDesyncException error) when (error.Message.StartsWith("Rollback desync at frame 0 (", StringComparison.Ordinal))
            {
                if (samples != 1 || host.NextInputTick != carrier || hostPeer.LastLocalFrame != carrier)
                    throw new InvalidOperationException("Desync closed before queuing the real local checksum carrier.");
                return true;
            }
        }, "aligned desync completion");

        // Model closing at the warning boundary: the packet must already have left the local socket.
        hostPeer.Dispose();
        RollbackRemoteInput? witness = null;
        await Until(() =>
        {
            relay.Pump();
            guestPeer.Poll();
            while (guestPeer.TryReadInput(out var remote))
                if (remote.Frame == carrier) witness = remote;
            return witness.HasValue;
        }, "deliver local desync carrier after close");
        if (witness is not { } received || received.Input != realInput || received.Checksum != frameZeroChecksum)
            throw new InvalidOperationException("The peer must receive the genuine input and local checksum, not the remote CRC.");
        GD.Print("PASS Desync sends the actual checksum carrier before close without simulating or publishing it.");

        bool ReceiveAtHost(int frame)
        {
            relay.Pump();
            hostPeer.Poll();
            return hostPeer.LastRemoteFrame == frame;
        }
    }

    private enum DrainExit { Acknowledged, NoAcknowledgment, PeerDisconnect }

    private async Task CheckMismatchAheadOfLocalCarrier(MatchDefinition definition, int lastLocalFrame,
        DrainExit exit = DrainExit.Acknowledged)
    {
        const int delay = 2, divergentFrame = 29, simulatedFrames = 41, lastHostBeforeMismatch = 33;
        int carrier = divergentFrame + RollbackPeer.ChecksumDistance;
        using var relay = new InputRelay();
        using var hostPeer = new RollbackPeer(new(IPAddress.Loopback, 0), relay.HostAddress, isHost: true, frameDelay: delay);
        using var guestPeer = new RollbackPeer(new(IPAddress.Loopback, 0), relay.GuestAddress, isHost: false, frameDelay: delay);
        relay.Connect(hostPeer.LocalEndPoint, guestPeer.LocalEndPoint);
        var recording = new List<NetplayInputFrame>();
        var recordedChecksums = new Dictionary<int, uint>();
        var observedByHost = new Dictionary<int, RollbackRemoteInput>();
        var guest = new DesktopRollbackBattle(guestPeer,
            new RollbackMatch(definition.StartRollback(783, preMatchTime: 0, connectionTime: 0), 60), recording.Add);
        await Until(() =>
        {
            Pump();
            return hostPeer.Ready && guestPeer.Ready;
        }, "delayed desync handshake");

        for (int tick = 0; tick < simulatedFrames; tick++)
        {
            int remoteThrough = Math.Clamp(tick, delay, lastHostBeforeMismatch);
            await SendHostThrough(remoteThrough);
            guest.Advance(() => InputAt(guest.NextInputTick), RecordSimulation, frame => recording.Add(frame.Input));
            Pump();
            if (guest.NextInputTick != tick + 1)
                throw new InvalidOperationException($"The fixture failed to simulate guest frame {tick}.");
        }
        if (lastLocalFrame == 43)
        {
            // The prediction window stops the simulation at tick 41, but input for wire 43 can still be sampled.
            guest.Advance(() => InputAt(guest.NextInputTick), RecordSimulation, frame => recording.Add(frame.Input));
            Pump();
        }
        if (guest.NextInputTick != simulatedFrames || guestPeer.LastLocalFrame != lastLocalFrame ||
            guestPeer.LastRemoteFrame != lastHostBeforeMismatch || recording.Count != lastHostBeforeMismatch + 1)
            throw new InvalidOperationException("The fixture must hold the guest at NextFrame 41 before the older checksum arrives.");

        if (exit == DrainExit.PeerDisconnect)
        {
            hostPeer.Disconnect();
            await Until(() =>
            {
                Pump();
                return guestPeer.Disconnected;
            }, "real peer disconnect");
            try
            {
                guest.Advance(
                    () => throw new InvalidOperationException("A real disconnect must not sample another input."),
                    (_, _, _) => throw new InvalidOperationException("A real disconnect must not simulate."),
                    _ => throw new InvalidOperationException("A real disconnect must not publish."));
                throw new InvalidOperationException("The driver did not report a real peer disconnect.");
            }
            catch (RollbackPeerDisconnectedException error) when (error.Player == 1)
            {
                VerifyPartialReplay();
                if (guestPeer.LastLocalFrame != lastLocalFrame)
                    throw new InvalidOperationException("The real disconnect queued a desync carrier.");
            }
            GD.Print("PASS T56 real disconnect retains the partial replay without draining a carrier");
            return;
        }

        // Deliver matching inputs 34–44 and the desync carrier 45 together to the driver.
        await SendHostThrough(carrier);
        relay.SuppressHostOutput = exit == DrainExit.NoAcknowledgment;
        uint checksum = recordedChecksums[divergentFrame];
        uint divergentChecksum = checksum ^ 1u;
        var sampledTicks = new List<int>();
        int firstSample = lastLocalFrame + 1 - delay;
        int expectedSamples = carrier - lastLocalFrame;
        // Read the actual tick used by VersusBattle. Falling back keeps this fixture runnable against the old driver.
        var sampleTick = typeof(DesktopRollbackBattle).GetProperty("NextInputSampleTick");
        long started = System.Environment.TickCount64;
        await Until(() =>
        {
            Pump();
            int before = sampledTicks.Count;
            try
            {
                int presentations = guest.Advance(() =>
                {
                    int tick = sampleTick?.GetValue(guest) is int actual ? actual : guest.NextInputTick;
                    sampledTicks.Add(tick);
                    return InputAt(tick);
                },
                (_, _, _) => throw new InvalidOperationException("Desync drain advanced simulation."),
                _ => throw new InvalidOperationException("Desync drain published a frame."),
                _ => throw new InvalidOperationException("Desync drain drew a frame."));
                if (presentations != 0 || sampledTicks.Count - before > 1 || guest.NextInputTick != simulatedFrames ||
                    recording.Count != simulatedFrames)
                    throw new InvalidOperationException("Desync drain advanced more than one sample or changed the frozen replay.");
                return false;
            }
            catch (RollbackDesyncException error) when (error.Message ==
                $"Rollback desync at frame {divergentFrame} (local {checksum}, remote {divergentChecksum}).")
            {
                bool acknowledged = guestPeer.AcknowledgedLocalFrame >= carrier;
                bool validExit = exit == DrainExit.Acknowledged ? acknowledged :
                    !acknowledged && !guestPeer.Disconnected && System.Environment.TickCount64 - started >= 750;
                if (sampledTicks.Count - before > 1 || sampledTicks.Count != expectedSamples ||
                    !sampledTicks.SequenceEqual(Enumerable.Range(firstSample, expectedSamples)) ||
                    guestPeer.LastLocalFrame != carrier || !validExit ||
                    !observedByHost.TryGetValue(carrier, out var witnessed) || witnessed.Checksum != checksum)
                    throw new InvalidOperationException("Carrier 45 closed before genuine local samples and acknowledgment.", error);
                return true;
            }
        }, $"desync carrier 45 after wire {lastLocalFrame}");
        for (int frame = lastLocalFrame + 1; frame <= carrier; frame++)
        {
            if (!observedByHost.TryGetValue(frame, out var witnessed) || witnessed.Input != InputAt(frame - delay))
                throw new InvalidOperationException($"The peer did not receive the genuine input for wire {frame}.");
        }
        VerifyPartialReplay();
        GD.Print(exit == DrainExit.Acknowledged
            ? $"PASS T56 delayed desync drains through carrier 45 from local {lastLocalFrame}"
            : "PASS T56 delayed desync exits after a bounded acknowledgment wait");

        void VerifyPartialReplay()
        {
            if (guest.NextInputTick != simulatedFrames ||
                !recording.Select(frame => frame.Tick).SequenceEqual(Enumerable.Range(0, simulatedFrames)) ||
                recording.Any(frame => frame.ForSlot(1) != default || frame.ForSlot(2) != default))
                throw new InvalidOperationException("The partial replay did not end at the exact 41 simulated frames.");
        }

        async Task SendHostThrough(int end)
        {
            while (hostPeer.LastLocalFrame < end)
            {
                int wire = Math.Max(delay, hostPeer.LastLocalFrame + 1);
                uint value = recordedChecksums.GetValueOrDefault(wire - RollbackPeer.ChecksumDistance);
                if (wire == carrier) value ^= 1u;
                if (!hostPeer.TrySendInput(wire, default, value))
                    throw new InvalidOperationException($"The fixture could not queue host wire {wire}.");
                await Until(() =>
                {
                    Pump();
                    return guestPeer.LastRemoteFrame == wire && hostPeer.AcknowledgedLocalFrame >= wire;
                }, $"host wire {wire}");
            }
        }

        void Pump()
        {
            relay.Pump();
            hostPeer.Poll();
            guestPeer.Poll();
            relay.Pump();
            while (hostPeer.TryReadInput(out var observed))
                observedByHost[observed.Frame] = observed;
        }

        (RollbackMatchFrame, bool) RecordSimulation(RollbackMatch match, NetplayInputFrame frame, bool settle)
        {
            var result = Simulate(match, frame, settle);
            recordedChecksums.Add(frame.Tick, result.Item1.Checksum);
            return result;
        }

        static ReplayControllerInput InputAt(int tick) => new(tick switch
        {
            41 => InputBits.Left,
            42 => InputBits.Right,
            43 => InputBits.A,
            _ => InputBits.None,
        }, default);
    }

    private static (RollbackMatchFrame, bool) Simulate(RollbackMatch match, NetplayInputFrame frame, bool settle)
    {
        var input = DesktopNetplaySession.ToCombatInput(frame, frame.Tick) with { RoundSkipRequested = frame.Tick % 26 < 4 };
        return settle ? (match.Settle(input, null, () => { }), true) : (match.Advance(input), false);
    }

    private static ReplayControllerInput HostInput(int frame) =>
        new(InputBits.Right | (frame % 26 < 4 ? InputBits.A : InputBits.None), default);

    private static ReplayControllerInput GuestInput(int frame) =>
        new(frame < 12 ? InputBits.None : frame < 28 ? InputBits.Right : InputBits.Left, default);

    private async Task Until(Func<bool> done, string phase, Action? after = null)
    {
        long deadline = System.Environment.TickCount64 + 5000;
        while (System.Environment.TickCount64 < deadline)
        {
            if (done()) return;
            after?.Invoke();
            await ToSignal(GetTree().CreateTimer(0.002), SceneTreeTimer.SignalName.Timeout);
        }
        throw new TimeoutException($"Rollback did not complete {phase}.");
    }

    private sealed class InputRelay : IDisposable
    {
        private readonly UdpClient hostRelay = new(new IPEndPoint(IPAddress.Loopback, 0));
        private readonly UdpClient guestRelay = new(new IPEndPoint(IPAddress.Loopback, 0));
        private IPEndPoint host = null!, guest = null!;
        private int? droppedAt, awaitingRecovery;
        private ushort lastDroppedSequence;
        public bool SuppressHostOutput { get; set; }
        public List<RelayWitness> Drops { get; } = [];
        public List<RelayWitness> Recoveries { get; } = [];
        public IPEndPoint HostAddress => (IPEndPoint)hostRelay.Client.LocalEndPoint!;
        public IPEndPoint GuestAddress => (IPEndPoint)guestRelay.Client.LocalEndPoint!;

        public void Connect(IPEndPoint hostAddress, IPEndPoint guestAddress) => (host, guest) = (hostAddress, guestAddress);
        public void StartLoss(int frame) => droppedAt = frame;
        public void EndLoss()
        {
            if (droppedAt is not { } frame || !Drops.Exists(x => x.Checkpoint == frame && Covers(x, frame)))
                throw new InvalidOperationException("The relay did not actually discard a datagram carrying the missing sample.");
            awaitingRecovery = frame;
            droppedAt = null;
        }

        public bool Recovered(int frame) => !awaitingRecovery.HasValue &&
            Recoveries.Exists(x => x.Checkpoint == frame && Covers(x, frame));

        public void RequireRecovered(int frame)
        {
            if (!Recovered(frame))
                throw new InvalidOperationException("The missing sample was not resent on a later datagram.");
        }

        public void Pump()
        {
            IPEndPoint source = new(IPAddress.Any, 0);
            while (hostRelay.Available > 0)
            {
                byte[] packet = hostRelay.Receive(ref source);
                if (source.Equals(host) && !SuppressHostOutput) guestRelay.Send(packet, guest);
            }
            while (guestRelay.Available > 0)
            {
                byte[] packet = guestRelay.Receive(ref source);
                if (!source.Equals(guest)) continue;
                if (ReadPayload(packet, out int first, out int count, out ushort sequence))
                {
                    if (droppedAt is { } held)
                    {
                        Drops.Add(new(held, first, count));
                        lastDroppedSequence = sequence;
                        continue;
                    }
                    if (awaitingRecovery is { } pending && first <= pending && pending < first + count &&
                        sequence != lastDroppedSequence)
                    {
                        Recoveries.Add(new(pending, first, count));
                        awaitingRecovery = null;
                    }
                }
                hostRelay.Send(packet, host);
            }
        }

        // GGPO input datagram layout, not the application-received queue:
        // five-byte header, 21 bytes of status, then start frame, and bitstream length at offset 42.
        private static bool ReadPayload(byte[] packet, out int first, out int count, out ushort sequence)
        {
            first = count = sequence = 0;
            if (packet.Length <= 43 || packet[4] != 3 || packet[42] == 0 || packet[42] % 8 != 0 ||
                packet.Length < 43 + packet[42]) return false;
            first = BinaryPrimitives.ReadInt32BigEndian(packet.AsSpan(26));
            count = packet[42] / 8;
            sequence = BinaryPrimitives.ReadUInt16BigEndian(packet.AsSpan(2));
            return true;
        }

        private static bool Covers(RelayWitness evidence, int frame) => frame >= evidence.First && frame < evidence.First + evidence.Count;

        public void Dispose()
        {
            hostRelay.Dispose();
            guestRelay.Dispose();
        }
    }

    private sealed record RelayWitness(int Checkpoint, int First, int Count);
}
