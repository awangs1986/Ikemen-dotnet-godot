using System.Buffers.Binary;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;

internal static class NetplaySynchronizationChecks
{
    private static readonly ReplaySync HostTiming = new(0x01020304, -23);

    public static async Task SynchronizeHostSettingsAndTiming()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var listener = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
        var accepting = listener.AcceptAsync(timeout.Token);
        using var guest = await NetplayConnection.ConnectAsync("127.0.0.1", listener.LocalEndPoint.Port, timeout.Token);
        using var host = await accepting;

        var authored = Header(99, 1280, 720);
        using var recording = new MemoryStream();
        PublicReplayWriter? writer = null;
        guest.SettingsAgreed += header => writer = new(recording, header);
        guest.TimingExchanged += timing => (writer ?? throw new Exception("Missing replay header.")).WriteSync(timing);
        var hostSync = host.SynchronizeStartAsync(authored, HostTiming, timeout.Token);
        var guestSync = guest.SynchronizeStartAsync(Header(7, 1920, 1080), cancellationToken: timeout.Token);
        var results = await Task.WhenAll(hostSync, guestSync);
        foreach (var result in results)
        {
            if (result.Timing != HostTiming
                || result.ReplayHeader.ContentFingerprint != authored.ContentFingerprint
                || !result.ReplayHeader.Host.SequenceEqual(authored.Host)
                || !result.ReplayHeader.Strict.SequenceEqual(authored.Strict))
                throw new Exception("Both peers must start with the host settings, seed and pre-match time.");
        }
        var replay = new PublicReplayReader(recording);
        if (!replay.Header.Host.SequenceEqual(authored.Host) || replay.ReadSync() != HostTiming)
            throw new Exception("The recording must write the agreed host header before the initial synchronization marker.");
        Console.WriteLine("PASS host settings and timing synchronize across compatible desktop resolutions");
    }

    public static async Task RejectsIncompatibleSettings()
    {
        var hostHeader = Header(99, 1280, 720);
        var alteredAspect = Header(99, 640, 480);
        var alteredNetcode = Header(99, 1280, 720, netcode: "1");
        var alteredSchema = new PublicReplayHeader(hostHeader.Strict, [new("Options.Credits", "3")],
            hostHeader.ContentFingerprint);
        var alteredContent = new PublicReplayHeader(hostHeader.Strict, hostHeader.Host, "different-content");
        (PublicReplayHeader Guest, string Expected)[] cases =
        [
            (alteredAspect, "effective fight aspect differs"),
            (alteredNetcode, "Netplay.RollbackNetcode"),
            (alteredSchema, "Sync host config schema mismatch"),
            (alteredContent, "Content/build mismatch between peers"),
        ];
        foreach (var (guestHeader, expected) in cases)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var listener = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
            var accepting = listener.AcceptAsync(timeout.Token);
            using var guest = await NetplayConnection.ConnectAsync("127.0.0.1", listener.LocalEndPoint.Port, timeout.Token);
            using var host = await accepting;
            foreach (var peer in new[] { host, guest })
            {
                peer.SettingsAgreed += _ => throw new Exception("Rejected settings must leave the replay header unwritten.");
                peer.TimingExchanged += _ => throw new Exception("Rejected settings must never reach timing exchange.");
            }
            var hostSync = host.SynchronizeStartAsync(hostHeader, HostTiming, timeout.Token);
            var guestSync = guest.SynchronizeStartAsync(guestHeader, cancellationToken: timeout.Token);
            await Rejects(hostSync, expected);
            await Rejects(guestSync, expected);
        }
        Console.WriteLine("PASS both peers reject different aspect policy, netcode, host schema and content");
    }

    public static async Task GuestRepliesToUnsupportedVersion()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var host = new TcpListener(IPAddress.Loopback, 0);
        host.Start();
        var port = ((IPEndPoint)host.LocalEndpoint).Port;

        var connecting = NetplayConnection.ConnectAsync("127.0.0.1", port, token);
        using var peer = await host.AcceptTcpClientAsync(token);
        var stream = peer.GetStream();
        await stream.WriteAsync("IKEMENGO"u8.ToArray(), token);
        await stream.ReadExactlyAsync(new byte[8], token);
        using var guest = await connecting;

        var synchronization = guest.SynchronizeStartAsync(Header(99, 1280, 720), cancellationToken: token);
        var payload = """{"sync_version":2}"""u8.ToArray();
        var length = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(length, payload.Length);
        await stream.WriteAsync(length, token);
        await stream.WriteAsync(payload, token);
        await stream.ReadExactlyAsync(length, token);
        var response = new byte[BinaryPrimitives.ReadInt32LittleEndian(length)];
        await stream.ReadExactlyAsync(response, token);
        using var reply = JsonDocument.Parse(response);
        if (reply.RootElement.GetProperty("sync_version").GetInt32() != 1)
            throw new Exception("The guest must send its known version before rejecting the connection.");
        await Rejects(synchronization, "Sync config version mismatch");
        Console.WriteLine("PASS a guest acknowledges its own version before rejecting an unknown version");
    }

    public static async Task GuestClosesBeforeAcknowledgingUnusableSettings()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var host = new TcpListener(IPAddress.Loopback, 0);
        host.Start();
        var port = ((IPEndPoint)host.LocalEndpoint).Port;
        var connecting = NetplayConnection.ConnectAsync("127.0.0.1", port, token);
        using var raw = await host.AcceptTcpClientAsync(token);
        var stream = raw.GetStream();
        await stream.WriteAsync("IKEMENGO"u8.ToArray(), token);
        await stream.ReadExactlyAsync(new byte[8], token);
        using var guest = await connecting;

        var starting = guest.SynchronizeStartAsync(Header(99, 1280, 720), cancellationToken: token,
            applyAgreedSettings: header =>
            {
                if (header.Host.Single().Value != "not-a-time")
                    throw new Exception("The guest must apply the host's agreed settings.");
                throw new FormatException("Options.Time is invalid.");
            });
        var payload = """{"sync_version":1,"host":[{"path":"Options.Time","value":"not-a-time"}]}"""u8.ToArray();
        var length = new byte[sizeof(int)];
        BinaryPrimitives.WriteInt32LittleEndian(length, payload.Length);
        await stream.WriteAsync(length, token);
        await stream.WriteAsync(payload, token);

        try
        {
            await starting;
            throw new Exception("Applying unusable host settings must fail.");
        }
        catch (FormatException error) when (error.Message == "Options.Time is invalid.") { }
        if (await stream.ReadAsync(new byte[1], token) != 0)
            throw new Exception("The original guest closes before replying to an unusable host assignment.");
        Console.WriteLine("PASS a compatible session with unusable host settings closes before the guest ACK");
    }

    private static async Task Rejects(Task<NetplaySynchronization> task, string expected)
    {
        try
        {
            await task;
        }
        catch (InvalidDataException error) when (error.Message.Contains(expected, StringComparison.Ordinal))
        {
            return;
        }
        throw new Exception($"Expected synchronization failure for {expected}.");
    }

    private static PublicReplayHeader Header(int time, int width, int height, string netcode = "0") => new(
    [
        new("Config.Motif", "data/ikemen1/system.def"),
        new("Config.System", "external/script/main.lua"),
        new("Netplay.RollbackNetcode", netcode),
        new("Video.FightAspectHeight", "0"), new("Video.FightAspectWidth", "0"),
        new("Video.GameHeight", height.ToString(CultureInfo.InvariantCulture)),
        new("Video.GameWidth", width.ToString(CultureInfo.InvariantCulture)),
    ], [new("Options.Time", time.ToString(CultureInfo.InvariantCulture))], "same-content");
}
