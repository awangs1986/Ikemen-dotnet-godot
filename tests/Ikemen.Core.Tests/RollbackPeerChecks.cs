using System.Net;
using System.Net.Sockets;
using Ikemen.Core;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;

internal static class RollbackPeerChecks
{
    internal static async Task ResendsWhileReceivingOtherInputs()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var hostRelay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var guestRelay = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        using var host = new RollbackPeer(new(IPAddress.Loopback, 0), (IPEndPoint)hostRelay.Client.LocalEndPoint!,
            isHost: true, frameDelay: 0);
        using var guest = new RollbackPeer(new(IPAddress.Loopback, 0), (IPEndPoint)guestRelay.Client.LocalEndPoint!,
            isHost: false, frameDelay: 0);
        IPEndPoint source = new(IPAddress.Any, 0);
        bool dropped = false, submitted = false;
        int sentGuest = 0;
        while (true)
        {
            while (hostRelay.Available > 0)
            {
                byte[] packet = hostRelay.Receive(ref source);
                if (!dropped && packet[4] == 3 && packet.Length > 44)
                {
                    dropped = true;
                    continue;
                }
                guestRelay.Send(packet, guest.LocalEndPoint);
            }
            while (guestRelay.Available > 0)
                hostRelay.Send(guestRelay.Receive(ref source), host.LocalEndPoint);

            host.Poll();
            guest.Poll();
            if (host.Ready && guest.Ready)
            {
                if (!submitted) submitted = host.TrySendInput(0, Input(0));
                if (guest.TrySendInput(sentGuest, Input(sentGuest))) sentGuest++;
                while (host.TryReadInput(out _)) { }
                if (guest.TryReadInput(out var replacement))
                {
                    if (!dropped || replacement.Frame != 0 || replacement.Input != Input(0) || sentGuest < 3)
                        throw new Exception("The lost rollback frame must be resent while the other stream remains active.");
                    Console.WriteLine("PASS rollback retransmission survives loss while the other stream keeps sending inputs");
                    return;
                }
            }
            await Task.Delay(4, timeout.Token);
        }
    }

    internal static async Task ExchangesDelayedInputs()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(7));
        int guestPort;
        using (var reservation = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0)))
            guestPort = ((IPEndPoint)reservation.Client.LocalEndPoint!).Port;
        var guestAddress = new IPEndPoint(IPAddress.Loopback, guestPort);
        using var host = new RollbackPeer(new(IPAddress.Loopback, 0), guestAddress, isHost: true, frameDelay: 2);
        using var guest = new RollbackPeer(guestAddress, host.LocalEndPoint, isHost: false, frameDelay: 5);
        await Until(() => host.Ready && guest.Ready);
        if (host.RemoteFrameDelay != 5 || guest.RemoteFrameDelay != 2)
            throw new Exception("Both peers must learn the delay transmitted by the other player's sync request.");

        const int inputCount = 48;
        var hostInputs = new List<RollbackRemoteInput>();
        var guestInputs = new List<RollbackRemoteInput>();
        int sentHost = 0, sentGuest = 0;
        await Until(() =>
        {
            if (sentHost < inputCount && host.TrySendInput(sentHost + 2, Input(sentHost), (uint)sentHost)) sentHost++;
            if (sentGuest < inputCount && guest.TrySendInput(sentGuest + 5, Input(sentGuest + 1), (uint)sentGuest)) sentGuest++;
            while (host.TryReadInput(out var fromGuest)) hostInputs.Add(fromGuest);
            while (guest.TryReadInput(out var fromHost)) guestInputs.Add(fromHost);
            return hostInputs.Count == inputCount && guestInputs.Count == inputCount &&
                host.AcknowledgedLocalFrame == inputCount + 1 && guest.AcknowledgedLocalFrame == inputCount + 4;
        });
        for (int index = 0; index < inputCount; index++)
        {
            if (hostInputs[index].Frame != index + 5 || hostInputs[index].Input != Input(index + 1) ||
                guestInputs[index].Frame != index + 2 || guestInputs[index].Input != Input(index))
                throw new Exception($"GGPO input {index} changed its delayed frame, buttons or signed axes.");
        }
        if (hostInputs[^1].Checksum != inputCount - 1 || guestInputs[^1].Checksum != inputCount - 1)
            throw new Exception("A batched datagram's checksum must belong to its last input.");
        guest.Disconnect();
        await Until(() => host.Disconnected);
        Console.WriteLine("PASS rollback UDP exchanges delayed signed inputs, receipts, checksums and disconnect");

        async Task Until(Func<bool> condition)
        {
            while (true)
            {
                host.Poll();
                guest.Poll();
                if (condition()) return;
                await Task.Delay(2, timeout.Token);
            }
        }
    }

    private static ReplayControllerInput Input(int index) => new(index % 2 == 0 ? InputBits.A : InputBits.Left,
        new((sbyte)(index - 24), -128, 127, -1, 0, 23));
}
