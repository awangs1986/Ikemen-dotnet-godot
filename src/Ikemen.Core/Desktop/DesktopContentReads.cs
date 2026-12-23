using System;
using System.Runtime.CompilerServices;
using System.Threading;

namespace Ikemen.Core;

/// <summary>Completed motif reads scoped to the content root instance of a startup plan.</summary>
public static class DesktopContentReads
{
    public delegate void Observer(string path, ReadOnlySpan<byte> bytes, int? prefixLength, bool fromArchive);

    private static ConditionalWeakTable<string, Subscription>? subscriptions;

    /// <summary>Observe the bytes synchronously until the returned subscription is disposed.</summary>
    public static IDisposable Subscribe(DesktopStartupPlan startup, Observer observer)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(observer);
        var table = LazyInitializer.EnsureInitialized(ref subscriptions);
        var subscription = new Subscription(startup.ContentRoot, observer);
        table.Add(startup.ContentRoot, subscription);
        return subscription;
    }

    internal static void Observe(string root, string path, ReadOnlySpan<byte> bytes, int? prefixLength, bool fromArchive)
    {
        var table = Volatile.Read(ref subscriptions);
        if (table is not null && table.TryGetValue(root, out var subscription))
            subscription.Notify(path, bytes, prefixLength, fromArchive);
    }

    private sealed class Subscription(string root, Observer observer) : IDisposable
    {
        private Observer? callback = observer;
        public void Notify(string path, ReadOnlySpan<byte> bytes, int? prefixLength, bool fromArchive) =>
            Volatile.Read(ref callback)?.Invoke(path, bytes, prefixLength, fromArchive);

        public void Dispose()
        {
            if (Interlocked.Exchange(ref callback, null) is not null) subscriptions!.Remove(root);
        }
    }
}
