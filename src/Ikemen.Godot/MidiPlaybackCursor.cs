using System;
using System.Threading;
using System.Threading.Tasks;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Uses the original sequencer position, including after switching to cached PCM.</summary>
internal sealed class MidiPlaybackCursor : MusicPlaybackCursor
{
    private readonly MidiSamplePlayer player;
    private readonly CancellationTokenSource? cancellation;
    private Task<MusicRamBuffer?>? pendingBuffer;
    private MusicRamBuffer? buffer;
    private int bufferPosition;

    internal override int SampleRate => player.SampleRate;
    internal override bool WaitingForBuffer => pendingBuffer is { IsCompleted: false };
    protected override long Position => buffer is null ? player.Position : bufferPosition;
    protected override long Length => buffer?.Length ?? player.Length;

    internal MidiPlaybackCursor(MidiMusicDecoder decoder, BackgroundMusicTrack track, bool bufferLoops)
    {
        player = decoder.CreatePlayer();
        ConfigureLoop(track);
        player.Seek(track.StartPosition);
        if (bufferLoops && WriteHead.RemainingWraps != 0)
        {
            cancellation = new();
            var token = cancellation.Token;
            pendingBuffer = Task.Run(() =>
            {
                var reader = decoder.CreatePlayer();
                // The reported MIDI position includes the initial synthesis block.
                return MusicRamBuffer.Decode(reader.Length - reader.Position, (left, right) =>
                {
                    reader.Render(left, right);
                    return left.Length;
                }, token);
            }, token);
        }
    }

    protected override void RepositionSource(long readHead, long? position)
    {
        if (buffer is not null)
        {
            Seek(position ?? readHead);
            return;
        }

        // Rewind from the synthesis frontier to the mixer cursor before applying a live seek.
        // The small initial synthesis block is included in the streaming cursor's position.
        if (player.Position != readHead)
        {
            player.Reset();
            int frame = (int)readHead;
            player.Seek(frame <= SampleRate ? Math.Max(0, frame - player.Position) : frame);
        }
        if (position is { } sample) Seek(sample);
    }

    protected override void Seek(long frame)
    {
        if (buffer is null) player.Seek((int)frame);
        else bufferPosition = (int)frame;
    }

    protected override int Decode(Span<float> left, Span<float> right)
    {
        if (buffer is null) player.Render(left, right);
        else
        {
            buffer.CopyFrames(bufferPosition, left, right);
            bufferPosition += left.Length;
        }
        return left.Length;
    }

    protected override void PrepareRead()
    {
        if (pendingBuffer is not { IsCompleted: true } task) return;
        pendingBuffer = null;
        if (task.Exception is { } error)
            global::Godot.GD.PushWarning($"Could not buffer MIDI: {error.GetBaseException().Message}");
        if (!task.IsCompletedSuccessfully || task.Result is not { } decoded) return;

        // Keep the current source coordinate and remaining wraps when playback changes source.
        bufferPosition = Math.Min(player.Position, decoded.Length);
        buffer = decoded;
        CapLoopEnd();
    }

    public override void Dispose()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
    }
}
