using System;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Ikemen.Core.Netplay;

/// <summary>Listens for a single peer, as in the original Host Game action.</summary>
public sealed class NetplayListener : IDisposable
{
    private readonly TcpListener listener;
    private readonly CancellationTokenSource closing = new();
    private readonly CancellationToken closed;
    private int accepted, disposed;

    public IPEndPoint LocalEndPoint { get; }

    public NetplayListener(int port) : this(TcpListener.Create(port)) { }

    public NetplayListener(IPEndPoint endpoint) : this(new TcpListener(endpoint)) { }

    private NetplayListener(TcpListener listener)
    {
        this.listener = listener;
        closed = closing.Token;
        listener.Start();
        LocalEndPoint = (IPEndPoint)listener.LocalEndpoint;
    }

    /// <summary>Accepts one incoming peer and transfers the joined connection to the caller.</summary>
    public async Task<NetplayConnection> AcceptAsync(CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref accepted, 1) != 0)
            throw new InvalidOperationException("A netplay listener accepts a single peer.");

        using var pending = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, closed);
        try
        {
            pending.Token.ThrowIfCancellationRequested();
            var peer = await listener.AcceptTcpClientAsync(pending.Token).ConfigureAwait(false);
            return await NetplayConnection.AcceptAsync(peer, pending.Token).ConfigureAwait(false);
        }
        finally
        {
            Dispose();
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0)
            return;
        closing.Cancel();
        listener.Stop();
        closing.Dispose();
    }
}
