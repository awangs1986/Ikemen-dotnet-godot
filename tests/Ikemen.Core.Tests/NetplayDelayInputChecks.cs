using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using Ikemen.Core;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;

internal static class NetplayDelayInputChecks
{
    public static async Task ExchangesConfirmedFramesBySlot()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var listener = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
        var accepting = listener.AcceptAsync(token);
        using var guest = await NetplayConnection.ConnectAsync("127.0.0.1", listener.LocalEndPoint.Port, token);
        using var host = await accepting;
        var header = new PublicReplayHeader();
        await Task.WhenAll(host.SynchronizeStartAsync(header, new(17, 9), token),
            guest.SynchronizeStartAsync(header, cancellationToken: token));

        host.StartDelayInputPhase(hostSlot: 2, guestSlot: 6);
        guest.StartDelayInputPhase(hostSlot: 2, guestSlot: 6);
        var hostFrames = new List<NetplayInputFrame>();
        var guestFrames = new List<NetplayInputFrame>();
        int hostSamples = 0, guestSamples = 0;
        Func<ReplayControllerInput> sampleHost = () => InputAt(hostSamples++, host: true);
        Func<ReplayControllerInput> sampleGuest = () => InputAt(guestSamples++, host: false);
        while (hostFrames.Count < 48 || guestFrames.Count < 48)
        {
            if (hostFrames.Count < 48 && host.TryAdvanceDelayInput(sampleHost, out var fromHost))
                hostFrames.Add(fromHost);
            if (guestFrames.Count < 48 && guest.TryAdvanceDelayInput(sampleGuest, out var fromGuest))
                guestFrames.Add(fromGuest);
            await Task.Delay(1, token);
        }
        if (!hostFrames.SequenceEqual(guestFrames))
            throw new Exception("Both peers must confirm the same frame stream.");
        for (int frame = 0; frame < hostFrames.Count; frame++)
        {
            var input = hostFrames[frame];
            if (input.Tick != frame || input.ForSlot(2) != InputAt(frame, host: true)
                || input.ForSlot(6) != InputAt(frame, host: false) || input.ForSlot(1) != default)
                throw new Exception($"Delay input {frame} changed controller order or signed values.");
        }
        Console.WriteLine("PASS delay input confirms identical digital and signed analog frames in the configured slots");
    }

    public static async Task RestartsAtTheConfirmedClockAndResetsOnLoading()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var listener = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
        var accepting = listener.AcceptAsync(token);
        using var guest = await NetplayConnection.ConnectAsync("127.0.0.1", listener.LocalEndPoint.Port, token);
        using var host = await accepting;
        var header = new PublicReplayHeader();
        await Task.WhenAll(host.SynchronizeStartAsync(header, new(17, 9), token),
            guest.SynchronizeStartAsync(header, cancellationToken: token));

        await Confirm(host, guest, first: 0, count: 13, token);
        await Task.WhenAll(host.StopDelayInputAsync(token), guest.StopDelayInputAsync(token));
        await Synchronize(host, guest, new(19, 21), token);
        await Confirm(host, guest, first: 13, count: 7, token);

        await Task.WhenAll(host.WaitForLoadingAsync(token), guest.WaitForLoadingAsync(token));
        await Synchronize(host, guest, new(39, 81), token);
        await Confirm(host, guest, first: 0, count: 8, token);
        Console.WriteLine("PASS a repeated sync carries the confirmed clock and the loading rendezvous resets it");
    }

    private static async Task Synchronize(NetplayConnection host, NetplayConnection guest,
        ReplaySync timing, CancellationToken token)
    {
        var results = await Task.WhenAll(host.SynchronizeDelayPhaseAsync(timing, token),
            guest.SynchronizeDelayPhaseAsync(cancellationToken: token));
        if (!results.All(result => result == timing))
            throw new Exception("Both peers must use the host's new seed and pre-match time.");
    }

    private static async Task Confirm(NetplayConnection host, NetplayConnection guest, int first, int count,
        CancellationToken token)
    {
        host.StartDelayInputPhase();
        guest.StartDelayInputPhase();
        int hostFrames = 0, guestFrames = 0;
        Func<ReplayControllerInput> neutral = () => default;
        while (hostFrames < count || guestFrames < count)
        {
            if (hostFrames < count && host.TryAdvanceDelayInput(neutral, out var hostFrame)
                && hostFrame.Tick != first + hostFrames++)
                throw new Exception("The host clock skipped or repeated a confirmed frame.");
            if (guestFrames < count && guest.TryAdvanceDelayInput(neutral, out var guestFrame)
                && guestFrame.Tick != first + guestFrames++)
                throw new Exception("The guest clock skipped or repeated a confirmed frame.");
            await Task.Delay(1, token);
        }
    }

    public static async Task DrainsBoundedBacklogWithoutReadingAnalogAsStop()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var raw = new TcpClient();
        using var host = await OpenRawGuest(raw, token);
        host.StartDelayInputPhase();
        var stream = raw.GetStream();

        const int samples = 80;
        var backlog = new byte[samples * 8 + 2];
        for (int frame = 0; frame < samples; frame++)
        {
            int offset = frame * 8;
            BinaryPrimitives.WriteInt16LittleEndian(backlog.AsSpan(offset, 8), (short)InputBits.B);
            backlog[offset + 2] = (byte)frame;
            // This pair is a legal axis value and has the same bytes as the stop token.
            backlog[offset + 3] = backlog[offset + 4] = 0xff;
        }
        BinaryPrimitives.WriteInt16LittleEndian(backlog.AsSpan(samples * 8), -1);
        await stream.WriteAsync(backlog, token);
        // Fill the incoming buffer before either controller advances the game.
        await Task.Delay(30, token);

        NetplayInputFrame first;
        while (!host.TryAdvanceDelayInput(() => default, out first))
            await Task.Delay(1, token);
        if (first.Tick != 0 || first.Guest.Buttons != InputBits.B
            || first.Guest.Analog != new PlayerAnalogInput(0, -1, -1, 0, 0, 0))
            throw new Exception("A stalled player must retain frame zero and its signed axes under queue pressure.");

        var loading = host.WaitForLoadingAsync(token);
        var payload = new byte[8];
        while (true)
        {
            await stream.ReadExactlyAsync(payload.AsMemory(0, 2), token);
            short buttons = BinaryPrimitives.ReadInt16LittleEndian(payload);
            if (buttons == -1)
                break;
            if (buttons != 0)
                throw new Exception("The host's neutral input changed or the phase stop marker was invalid.");
            await stream.ReadExactlyAsync(payload.AsMemory(2), token);
        }

        await stream.ReadExactlyAsync(payload.AsMemory(0, 1), token);
        if (payload[0] != 0xc7)
            throw new Exception("The loading rendezvous must follow the full stop marker.");
        await stream.WriteAsync(new byte[] { 0xc7 }, token);
        await stream.ReadExactlyAsync(payload.AsMemory(0, 1), token);
        if (payload[0] != 0x7c)
            throw new Exception("The host must acknowledge the guest's loading readiness.");
        await loading;
        Console.WriteLine("PASS 80 queued frames retain order and a phase stop drains signed analog values before loading");
    }

    public static async Task WaitsForSlowerVersusLoaderAfterPeerStopsInput()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var raw = new TcpClient();
        using var host = await OpenRawGuest(raw, token);
        host.StartDelayInputPhase();
        var stream = raw.GetStream();
        byte[] stop = [0xff, 0xff];
        await stream.WriteAsync(stop, token);
        var observed = new byte[2];
        await stream.ReadExactlyAsync(observed, token);
        if (!observed.SequenceEqual(stop))
            throw new Exception("The host must acknowledge the end of the outgoing input phase.");

        for (int update = 0; update < 120; update++)
            if (host.TryAdvanceDelayInput(() => default, out _, waitingForLoading: true))
                throw new Exception("Waiting for the local asset load must not add input frames.");

        var loading = host.WaitForLoadingAsync(token);
        await stream.ReadExactlyAsync(observed.AsMemory(0, 1), token);
        if (observed[0] != 0xc7) throw new Exception("The ready exchange must follow the asset load.");
        await stream.WriteAsync(observed.AsMemory(0, 1), token);
        await stream.ReadExactlyAsync(observed.AsMemory(0, 1), token);
        if (observed[0] != 0x7c) throw new Exception("Both loading peers must acknowledge the barrier.");
        await loading;
        Console.WriteLine("PASS a stopped selection phase can wait for the slower VS loader without recording input");
    }

    public static async Task RejectsDifferentConfirmedClocks()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var listener = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
        var accepting = listener.AcceptAsync(token);
        using var guest = await NetplayConnection.ConnectAsync("127.0.0.1", listener.LocalEndPoint.Port, token);
        using var host = await accepting;
        var header = new PublicReplayHeader();
        await Task.WhenAll(host.SynchronizeStartAsync(header, new(17, 9), token),
            guest.SynchronizeStartAsync(header, cancellationToken: token));
        host.StartDelayInputPhase();
        guest.StartDelayInputPhase();
        if (guest.TryAdvanceDelayInput(() => default, out _))
            throw new Exception("No frame can be confirmed before the host sends.");
        while (!host.TryAdvanceDelayInput(() => default, out _))
            await Task.Delay(1, token);

        ReplaySync? hostMarker = null, guestMarker = null;
        var timing = new ReplaySync(75, 19);
        host.TimingExchanged += marker => hostMarker = marker;
        guest.TimingExchanged += marker => guestMarker = marker;
        var hostSync = host.SynchronizeDelayPhaseAsync(timing, token);
        var guestSync = guest.SynchronizeDelayPhaseAsync(cancellationToken: token);
        await RejectSync(hostSync);
        await RejectSync(guestSync);
        if (hostMarker != timing || guestMarker != timing)
            throw new Exception("The original records the seed and time before checking the peer clock.");
        Console.WriteLine("PASS a one-frame mismatch breaks resynchronization on both peers");

        static async Task RejectSync(Task<ReplaySync> synchronization)
        {
            try { await synchronization; }
            catch (InvalidDataException error) when (error.Message == "Synchronization error") { return; }
            throw new Exception("Both peers must reject different synchronization times.");
        }
    }

    public static async Task DoesNotPublishPartialFrameOnDisconnect()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var raw = new TcpClient();
        using var host = await OpenRawGuest(raw, token);
        host.StartDelayInputPhase();
        if (host.TryAdvanceDelayInput(() => default, out _))
            throw new Exception("A silent peer must stall without advancing time.");
        var stream = raw.GetStream();
        await stream.ReadExactlyAsync(new byte[8], token);
        await stream.WriteAsync(new byte[] { 32, 0, 128 }, token);
        raw.Dispose();

        try
        {
            while (!host.TryAdvanceDelayInput(() => default, out _))
                await Task.Delay(1, token);
        }
        catch (IOException)
        {
            Console.WriteLine("PASS EOF within a frame closes the phase without confirming incomplete input");
            return;
        }
        throw new Exception("A partial input sample must not enter the engine.");
    }

    public static async Task ConfirmsSingleFinalFrameBeforePeerCloses()
    {
        byte[] complete = [32, 0, 128, 255, 255, 73, 0, 255];
        ReplaySync timing = await ExchangeFinalFrame(complete, confirmedClock: 0);
        if (timing != new ReplaySync(75, 19))
            throw new Exception("The final confirmation changed the host's seed or pre-match time.");
        Console.WriteLine("PASS final confirmation completes when the peer closes after one full sample");
    }

    public static async Task RejectsUnconfirmedFinalFrame()
    {
        await Reject<EndOfStreamException>([], confirmedClock: 0);
        await Reject<EndOfStreamException>([32, 0, 128], confirmedClock: 0);
        await Reject<InvalidDataException>([255, 255], confirmedClock: 0);
        await Reject<InvalidDataException>([], confirmedClock: 1);
        Console.WriteLine("PASS final confirmation rejects missing or truncated input, a phase stop, and a mismatched clock");

        static async Task Reject<T>(byte[] sample, int confirmedClock) where T : Exception
        {
            try { await ExchangeFinalFrame(sample, confirmedClock); }
            catch (T) { return; }
            throw new Exception($"The final confirmation must reject the wire exchange with {typeof(T).Name}.");
        }
    }

    private static async Task<ReplaySync> ExchangeFinalFrame(byte[] remoteInput, int confirmedClock)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var raw = new TcpClient();
        using var host = await OpenRawGuest(raw, token);
        host.StartDelayInputPhase();
        var stream = raw.GetStream();
        var localInput = new ReplayControllerInput(InputBits.B, new(-128, -1, 16, -2, 127, 1));
        var confirmation = host.SynchronizeFinalDelayInputAsync(localInput, new(75, 19), token);

        byte[] stop = [255, 255];
        var stopReply = new byte[stop.Length];
        await stream.WriteAsync(stop, token);
        await stream.ReadExactlyAsync(stopReply, token);
        if (!stopReply.AsSpan().SequenceEqual(stop))
            throw new Exception("The previous input phase must stop before the final timing exchange.");

        var timing = new byte[3 * sizeof(int)];
        await stream.ReadExactlyAsync(timing, token);
        if (BinaryPrimitives.ReadInt32LittleEndian(timing) != 75 ||
            BinaryPrimitives.ReadInt32LittleEndian(timing.AsSpan(sizeof(int))) != 19 ||
            BinaryPrimitives.ReadInt32LittleEndian(timing.AsSpan(2 * sizeof(int))) != 0)
            throw new Exception("The final delay phase changed the host's timing or confirmed clock.");
        var wireClock = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(wireClock, confirmedClock);
        await stream.WriteAsync(wireClock, token);
        if (confirmedClock == 0)
        {
            byte[] expected = [unchecked((byte)InputBits.B), 0, 128, 255, 16, 254, 127, 1];
            var actual = new byte[expected.Length];
            await stream.ReadExactlyAsync(actual, token);
            if (!actual.AsSpan().SequenceEqual(expected))
                throw new Exception("The final delay phase must transmit the actual input, including signed axes.");
            if (remoteInput.Length != 0)
                await stream.WriteAsync(remoteInput, token);
        }
        raw.Client.Shutdown(SocketShutdown.Send);
        if (remoteInput.Length == 8 && confirmedClock == 0)
        {
            var result = await confirmation;
            host.Dispose();
            if (await stream.ReadAsync(new byte[1], token) != 0)
                throw new Exception("The final confirmation must not transmit another sample.");
            return result;
        }
        return await confirmation;
    }

    private static async Task<NetplayConnection> OpenRawGuest(TcpClient raw, CancellationToken token)
    {
        using var listener = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
        var accepting = listener.AcceptAsync(token);
        await raw.ConnectAsync(listener.LocalEndPoint, token);
        var stream = raw.GetStream();
        var greeting = new byte[8];
        await stream.ReadExactlyAsync(greeting, token);
        if (!greeting.AsSpan().SequenceEqual("IKEMENGO"u8))
            throw new Exception("Expected original greeting before delay-netplay synchronization.");
        await stream.WriteAsync(greeting, token);
        var host = await accepting;
        try
        {
            var synchronization = host.SynchronizeStartAsync(new PublicReplayHeader(), new(43, 2), token);
            byte[] time = new byte[sizeof(int)];
            await stream.ReadExactlyAsync(time, token);
            int length = BinaryPrimitives.ReadInt32LittleEndian(time);
            if (length != 18)
                throw new Exception("Unexpected settings packet in loopback fixture.");
            byte[] body = new byte[length];
            await stream.ReadExactlyAsync(body, token);
            if (!body.AsSpan().SequenceEqual("""{"sync_version":1}"""u8))
                throw new Exception("Expected the original length-prefixed settings packet.");
            await stream.WriteAsync(time, token);
            await stream.WriteAsync(body, token);
            await stream.ReadExactlyAsync(new byte[2 * sizeof(int)], token);
            await stream.ReadExactlyAsync(time, token);
            if (BinaryPrimitives.ReadInt32LittleEndian(time) != 0)
                throw new Exception("The first phase must start at time zero.");
            await stream.WriteAsync(time, token);
            await synchronization;
            return host;
        }
        catch
        {
            host.Dispose();
            throw;
        }
    }

    private static ReplayControllerInput InputAt(int frame, bool host) =>
        new(host ? InputBits.Right | InputBits.A : InputBits.Left | InputBits.X,
            new((sbyte)frame, host ? (sbyte)-128 : (sbyte)127,
                -99, 73, (sbyte)-frame, -1));
}
