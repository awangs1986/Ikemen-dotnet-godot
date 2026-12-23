// Ikemen GO v1.0.0 src/netplay.go: Accept and Connect.
// See ../THIRD-PARTY-NOTICES.txt.

using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Ikemen.Core.Netplay;

/// <summary>The TCP peer established by the Ikemen GO greeting.</summary>
public sealed partial class NetplayConnection : IDisposable
{
    private static readonly byte[] Greeting = "IKEMENGO"u8.ToArray();
    private readonly TcpClient client;

    public bool IsHost { get; }
    public IPEndPoint RemoteEndPoint { get; }

    private NetplayConnection(TcpClient client, bool isHost)
    {
        this.client = client;
        IsHost = isHost;
        var remote = (IPEndPoint)client.Client.RemoteEndPoint!;
        RemoteEndPoint = remote.Address.IsIPv4MappedToIPv6
            ? new IPEndPoint(remote.Address.MapToIPv4(), remote.Port)
            : remote;
    }

    /// <summary>Joins a host, retrying unsuccessful attempts until cancellation.</summary>
    public static async Task<NetplayConnection> ConnectAsync(string host, int port,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        ArgumentOutOfRangeException.ThrowIfLessThan(port, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(port, IPEndPoint.MaxPort);

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var peer = new TcpClient();
            try
            {
                using (var dial = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                {
                    dial.CancelAfter(TimeSpan.FromSeconds(1));
                    await peer.ConnectAsync(host, port, dial.Token).ConfigureAwait(false);
                }

                return await ExchangeGreeting(peer, isHost: false, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception error) when (!cancellationToken.IsCancellationRequested &&
                error is SocketException or IOException or InvalidDataException or TimeoutException or OperationCanceledException)
            {
                peer.Dispose();
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                peer.Dispose();
                // A cancelled dial can close the socket while the greeting is being prepared.
                cancellationToken.ThrowIfCancellationRequested();
                throw;
            }
        }
    }

    internal static async Task<NetplayConnection> AcceptAsync(TcpClient peer, CancellationToken cancellationToken)
    {
        try
        {
            return await ExchangeGreeting(peer, isHost: true, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            peer.Dispose();
            throw;
        }
    }

    private static async Task<NetplayConnection> ExchangeGreeting(TcpClient peer, bool isHost,
        CancellationToken cancellationToken)
    {
        peer.NoDelay = true;
        var stream = peer.GetStream();
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(2));
        var response = new byte[Greeting.Length];
        try
        {
            if (isHost)
                await stream.WriteAsync(Greeting, deadline.Token).ConfigureAwait(false);

            await stream.ReadExactlyAsync(response, deadline.Token).ConfigureAwait(false);
            if (!response.AsSpan().SequenceEqual(Greeting))
                throw new InvalidDataException("The peer did not send the Ikemen GO greeting.");

            if (!isHost)
                await stream.WriteAsync(Greeting, deadline.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException error) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TimeoutException("The Ikemen GO greeting timed out.", error);
        }

        cancellationToken.ThrowIfCancellationRequested();
        return new NetplayConnection(peer, isHost);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        Volatile.Read(ref delayPhase)?.Abort();
        client.Dispose();
    }
}
