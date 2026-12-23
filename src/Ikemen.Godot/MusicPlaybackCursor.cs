using System;
using Ikemen.Core;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Reads source samples and preserves the repeat count when queued audio changes.</summary>
internal abstract class MusicPlaybackCursor : IDisposable
{
    internal readonly record struct ReadPoint(long Frame, int RemainingWraps, long WrapsConsumed);

    private long loopStart;
    private long loopEnd;
    private int remainingWraps;
    private long wrapsConsumed;

    internal abstract int SampleRate { get; }
    internal virtual bool WaitingForBuffer => false;
    protected abstract long Position { get; }
    protected abstract long Length { get; }
    internal ReadPoint WriteHead => new(Position, remainingWraps, wrapsConsumed);

    internal CombatMusicReadback Readback(ReadPoint point) =>
        new(Length, point.Frame, loopStart, loopEnd, point.RemainingWraps);

    protected void ConfigureLoop(BackgroundMusicTrack track)
    {
        remainingWraps = track.Loop == 0 ? 0 : track.LoopCount < 0 ? -1 : Math.Max(0, track.LoopCount - 1);
        ChangeLoop(track.LoopStart, track.LoopEnd, WriteHead);
    }

    internal bool ChangeLoop(long? start, long? end, ReadPoint readHead)
    {
        if (!start.HasValue && !end.HasValue) return false;
        long requestedStart = start ?? loopStart;
        long requestedEnd = end ?? loopEnd;
        long newStart = requestedStart >= 0 && requestedStart < Length ? requestedStart : 0;
        long newEnd = requestedEnd > newStart && requestedEnd <= Length ? requestedEnd : Length;
        if (newStart == loopStart && newEnd == loopEnd) return false;

        // The ring may already contain a wrap made with the previous interval.
        bool refill = readHead.RemainingWraps != 0 &&
            (readHead.WrapsConsumed != wrapsConsumed || newEnd < loopEnd && Position > newEnd);
        loopStart = newStart;
        loopEnd = newEnd;
        return refill;
    }

    internal void Reposition(ReadPoint readHead, long? position)
    {
        remainingWraps = readHead.RemainingWraps;
        wrapsConsumed = readHead.WrapsConsumed;
        RepositionSource(Math.Min(readHead.Frame, Length), position is { } frame ? NormalizePosition(frame) : null);
    }

    internal int Read(Span<float> left, Span<float> right, out ReadPoint first)
    {
        PrepareRead();
        if (remainingWraps != 0 && Position >= loopEnd)
        {
            Seek(Math.Min(loopStart, Length));
            if (remainingWraps > 0) remainingWraps--;
            wrapsConsumed++;
        }

        // A contiguous interval keeps the mixer queue's sample and repeat coordinates together.
        first = WriteHead;
        long end = remainingWraps == 0 ? Length : loopEnd;
        int count = (int)Math.Min(left.Length, Math.Max(0, end - first.Frame));
        return count == 0 ? 0 : Decode(left[..count], right[..count]);
    }

    protected long NormalizePosition(long frame) => frame >= 0 && frame <= Length ? frame : 0;
    protected void CapLoopEnd() => loopEnd = Math.Min(loopEnd, Length);
    protected virtual void PrepareRead() { }
    protected virtual void RepositionSource(long readHead, long? position) => Seek(position ?? readHead);
    protected abstract void Seek(long frame);
    protected abstract int Decode(Span<float> left, Span<float> right);
    public abstract void Dispose();
}
