using System;
using System.Threading;
using System.Threading.Tasks;
using Ikemen.Core;

/// <summary>Loads the selected battle while the VS screen continues on the desktop thread.</summary>
internal sealed class VersusMatchLoading : IDisposable
{
    private readonly CancellationTokenSource cancellation = new();
    private readonly Task<QuickVersusMatch> task;
    private bool disposed;

    internal VersusMatchLoading(Func<CancellationToken, QuickVersusMatch> load)
    {
        var token = cancellation.Token;
        task = Task.Run(() => load(token), token);
    }

    internal bool IsReady
    {
        get
        {
            if (!task.IsCompleted) return false;
            // Report a loading error on the desktop thread while still in the correct mode.
            task.GetAwaiter().GetResult();
            return true;
        }
    }

    internal QuickVersusMatch Take() => task.IsCompleted
        ? task.GetAwaiter().GetResult()
        : throw new InvalidOperationException("The match has not finished loading.");

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        cancellation.Cancel();
        // Observe errors after cancellation without leaving this worker attached to a later selection.
        _ = task.ContinueWith(completed =>
        {
            _ = completed.Exception;
            cancellation.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
