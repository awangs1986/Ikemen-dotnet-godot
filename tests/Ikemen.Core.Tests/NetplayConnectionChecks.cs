using System.Net;
using System.Net.Sockets;
using Ikemen.Core.Netplay;

internal static class NetplayConnectionChecks
{
    public static async Task HostExchangesGreeting()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var host = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
        var pending = host.AcceptAsync(token);
        using var guest = new TcpClient();
        await guest.ConnectAsync(host.LocalEndPoint, token);
        var stream = guest.GetStream();
        var greeting = new byte[8];
        await stream.ReadExactlyAsync(greeting, token);
        if (!greeting.AsSpan().SequenceEqual("IKEMENGO"u8))
            throw new Exception("A joining client must receive Ikemen GO's greeting.");

        await stream.WriteAsync("IKE"u8.ToArray(), token);
        await Task.Delay(TimeSpan.FromMilliseconds(30), token);
        await stream.WriteAsync("MENGO"u8.ToArray(), token);
        using (var connection = await pending)
        {
            if (!connection.IsHost || !connection.RemoteEndPoint.Address.Equals(IPAddress.Loopback))
                throw new Exception("A successful greeting must transfer the connected peer to the host.");
        }
        await ExpectPeerClosed(stream, token);
        Console.WriteLine("PASS a host exchanges the fixed Go greeting, even across partial TCP reads");
    }

    public static async Task GuestRetriesAfterBadGreeting()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var host = new TcpListener(IPAddress.Loopback, 0);
        host.Start();
        var address = (IPEndPoint)host.LocalEndpoint;
        var joining = NetplayConnection.ConnectAsync(address.Address.ToString(), address.Port, token);

        using (var incompatible = await host.AcceptTcpClientAsync(token))
        {
            var stream = incompatible.GetStream();
            await stream.WriteAsync("IKEMEN00"u8.ToArray(), token);
            await ExpectPeerClosed(stream, token);
        }

        using var compatible = await host.AcceptTcpClientAsync(token);
        await compatible.GetStream().WriteAsync("IKEMENGO"u8.ToArray(), token);
        var reply = new byte[8];
        await compatible.GetStream().ReadExactlyAsync(reply, token);
        using var guest = await joining;
        if (!reply.AsSpan().SequenceEqual("IKEMENGO"u8) || guest.IsHost || !guest.RemoteEndPoint.Equals(address))
            throw new Exception("The retried guest must acknowledge a compatible host and keep its guest role.");
        Console.WriteLine("PASS a guest rejects a bad greeting, retries and acknowledges a compatible host");
    }

    public static async Task HostRejectsAndCanListenAgain()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var host = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
        var address = host.LocalEndPoint;
        var accepting = host.AcceptAsync(token);
        using (var incompatible = new TcpClient())
        {
            await incompatible.ConnectAsync(address, token);
            var stream = incompatible.GetStream();
            await stream.ReadExactlyAsync(new byte[8], token);
            await stream.WriteAsync("IKEMEN00"u8.ToArray(), token);
            await ExpectFailure<InvalidDataException>(accepting);
            await ExpectPeerClosed(stream, token);
        }

        using var replacement = new NetplayListener(address);
        var next = replacement.AcceptAsync(token);
        using var guest = await NetplayConnection.ConnectAsync("127.0.0.1", address.Port, token);
        using var connection = await next;
        if (!connection.IsHost || guest.IsHost)
            throw new Exception("A replacement host must accept a new connection on the original port.");
        Console.WriteLine("PASS a host rejects a bad acknowledgement and can host on the same port again");
    }

    public static async Task HostCanCancelAtBothStages()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
        using var waiting = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
        var address = waiting.LocalEndPoint;
        var wait = waiting.AcceptAsync(cancel.Token);
        cancel.Cancel();
        await ExpectFailure<OperationCanceledException>(wait);

        using var greeting = new NetplayListener(address);
        var accepting = greeting.AcceptAsync(timeout.Token);
        using var peer = new TcpClient();
        await peer.ConnectAsync(address, timeout.Token);
        var stream = peer.GetStream();
        await stream.ReadExactlyAsync(new byte[8], timeout.Token);
        greeting.Dispose();
        await ExpectFailure<OperationCanceledException>(accepting);
        await ExpectPeerClosed(stream, timeout.Token);

        using var replacement = new NetplayListener(address);
        Console.WriteLine("PASS cancelling either a listening host or a pending acknowledgement releases the port");
    }

    public static async Task SilentGuestTimesOut()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var token = timeout.Token;
        using var host = new NetplayListener(new IPEndPoint(IPAddress.Loopback, 0));
        var accepting = host.AcceptAsync(token);
        using var peer = new TcpClient();
        await peer.ConnectAsync(host.LocalEndPoint, token);
        var stream = peer.GetStream();
        await stream.ReadExactlyAsync(new byte[8], token);
        await ExpectFailure<TimeoutException>(accepting);
        await ExpectPeerClosed(stream, token);

        using var replacement = new NetplayListener(host.LocalEndPoint);
        Console.WriteLine("PASS the host closes a guest that never acknowledges the greeting");
    }

    public static async Task GuestCanCancelWhileGreeting()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        using var host = new TcpListener(IPAddress.Loopback, 0);
        host.Start();
        var address = (IPEndPoint)host.LocalEndpoint;
        // Cancel both while the guest waits for a greeting and as the loopback dial completes.
        for (int attempt = 0; attempt < 32; attempt++)
        {
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(timeout.Token);
            var joining = NetplayConnection.ConnectAsync("127.0.0.1", address.Port, cancel.Token);
            using var silentHost = await host.AcceptTcpClientAsync(timeout.Token);
            if (attempt == 0)
                await Task.Delay(TimeSpan.FromMilliseconds(50), timeout.Token);

            cancel.Cancel();
            try
            {
                using var unexpected = await joining;
                throw new Exception("A cancelled guest cannot establish a connection.");
            }
            catch (OperationCanceledException error)
            {
                if (!joining.IsCanceled || error.CancellationToken != cancel.Token)
                    throw new Exception("The guest must cancel with the caller's token.", error);
            }
            await ExpectPeerClosed(silentHost.GetStream(), timeout.Token);
        }
        Console.WriteLine("PASS a guest stops trying and releases the socket when the caller cancels");
    }

    private static async Task ExpectPeerClosed(NetworkStream stream, CancellationToken token)
    {
        try
        {
            if (await stream.ReadAsync(new byte[1], token) == 0)
                return;
        }
        catch (IOException error) when (error.InnerException is SocketException
            { SocketErrorCode: SocketError.ConnectionReset or SocketError.ConnectionAborted })
        {
            // Cancellation during a connect or receive may tear down TCP with a reset.
            return;
        }
        throw new Exception("The remote peer must close the socket without sending another byte.");
    }

    private static async Task ExpectFailure<TError>(Task<NetplayConnection> pending) where TError : Exception
    {
        try
        {
            using var unexpected = await pending;
        }
        catch (TError)
        {
            return;
        }
        throw new Exception($"Connection should have failed with {typeof(TError).Name}.");
    }
}
