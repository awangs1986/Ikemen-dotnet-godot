// Offline saved-state examination is separate from the online GGPO wire checksum.
using System;

namespace Ikemen.Core.Netplay;

public readonly record struct OfflineRollbackAuditWindow(long RestoredFrame, int RecomputedFrames);

/// <summary>Checks bounded local replay windows against independent saved-state digests.</summary>
/// <remarks>
/// Inputs must be immutable samples. Replay callbacks act on a detached checkpoint and must not publish
/// rendering, sound, statistics or input to the live session. A null digest still repeats every pass;
/// it is an execution check, not a detailed state comparison.
/// </remarks>
public sealed class OfflineRollbackAudit<TState, TInput> where TState : class
{
    private readonly (TInput Input, ulong Digest)[] recorded;
    private readonly Func<TState, TState> fork;
    private readonly Action<TState, TInput> replay;
    private readonly Func<TState, ulong>? digest;
    private TState? checkpoint;
    private int count;
    private bool faulted;
    private bool frameOpen;

    public OfflineRollbackAudit(int frames, Func<TState, TState> fork, Action<TState, TInput> replay,
        Func<TState, ulong>? digest = null)
    {
        if (frames is < 1 or > RollbackPeer.PredictionLimit)
            throw new ArgumentOutOfRangeException(nameof(frames), "Offline sync tests repeat 1–8 passes per window.");
        ArgumentNullException.ThrowIfNull(fork);
        ArgumentNullException.ThrowIfNull(replay);
        this.fork = fork;
        this.replay = replay;
        this.digest = digest;
        recorded = new (TInput Input, ulong Digest)[frames];
    }

    public long LiveFrames { get; private set; }
    public bool Detailed => digest is not null;

    /// <summary>Discards a partial window after an intentional change outside the simulation.</summary>
    public void DiscardPartialWindow()
    {
        if (faulted || frameOpen)
            throw new InvalidOperationException("A diagnostic window cannot be discarded during an active or failed pass.");
        checkpoint = null;
        Array.Clear(recorded);
        count = 0;
    }

    /// <summary>Captures the real state immediately before the live pass, only at the start of a window.</summary>
    public void BeginFrame(TState live)
    {
        ArgumentNullException.ThrowIfNull(live);
        if (faulted || frameOpen) throw new InvalidOperationException("The offline audit cannot begin another pass.");
        if (count == 0)
        {
            var saved = fork(live);
            if (ReferenceEquals(saved, live))
                throw new InvalidOperationException("Offline rollback requires an independent checkpoint.");
            checkpoint = saved;
        }
        frameOpen = true;
    }

    /// <summary>Stores the input actually consumed and checks only complete windows.</summary>
    public OfflineRollbackAuditWindow? CompleteFrame(TState live, TInput input)
    {
        ArgumentNullException.ThrowIfNull(live);
        if (faulted || !frameOpen)
            throw new InvalidOperationException("The offline audit requires a matching BeginFrame.");
        frameOpen = false;
        try
        {
            recorded[count++] = (input, digest?.Invoke(live) ?? 0);
            LiveFrames++;
            if (count < recorded.Length) return null;

            long restoredFrame = LiveFrames - count;
            var verification = checkpoint!;
            for (int index = 0; index < count; index++)
            {
                var entry = recorded[index];
                replay(verification, entry.Input);
                if (digest is not { } read) continue;
                ulong actual = read(verification);
                if (actual != entry.Digest)
                    throw new OfflineRollbackMismatchException(restoredFrame + index + 1, entry.Digest, actual);
            }

            var result = new OfflineRollbackAuditWindow(restoredFrame, count);
            checkpoint = null;
            Array.Clear(recorded);
            count = 0;
            return result;
        }
        catch
        {
            faulted = true;
            throw;
        }
    }
}

public sealed class OfflineRollbackMismatchException(long frame, ulong expected, ulong actual)
    : InvalidOperationException($"Offline rollback state differs after frame {frame} (saved {expected:x16}, replayed {actual:x16}).")
{
    public long Frame { get; } = frame;
    public ulong Expected { get; } = expected;
    public ulong Actual { get; } = actual;
}
