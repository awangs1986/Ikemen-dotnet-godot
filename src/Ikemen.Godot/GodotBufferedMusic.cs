using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Feeds bounded source-rate blocks into Godot's audio ring buffer.</summary>
internal sealed class GodotBufferedMusic
{
    private readonly record struct QueuedRange(MusicPlaybackCursor.ReadPoint Start, int Frames);
    private readonly record struct PreparedBlock(MusicPlaybackCursor.ReadPoint Start, Vector2[] Samples);

    private const int BlockFrames = 512;
    private readonly float[] left = new float[BlockFrames];
    private readonly float[] right = new float[BlockFrames];
    private readonly Vector2[] stereo = new Vector2[BlockFrames];
    private readonly Queue<QueuedRange> queued = new();
    private List<PreparedBlock>? prepared;
    private MusicPlaybackCursor? source;
    private AudioStreamPlayer? player;
    private AudioStreamGeneratorPlayback? playback;
    private SceneTree? tree;
    private int capacity;
    private int pendingBufferFrames;
    private int framesQueued;
    private int frontOffset;
    private bool sourceEnded;
    private int? drainedAtSkip;
    private CombatMusicReadback? lastReadback;

    internal AudioStreamGenerator Prepare(MusicPlaybackCursor cursor)
    {
        source = cursor;
        lastReadback = null;
        pendingBufferFrames = cursor.SampleRate / 4;
        return new AudioStreamGenerator { MixRate = cursor.SampleRate, BufferLength = 0.5f };
    }

    internal void PrepareStart(AudioStreamPlayer? startingVoice = null)
    {
        // Buffer enough PCM for the handoff and the first process-frame refill.
        prepared = new();
        int frames = Math.Max(BlockFrames, source!.SampleRate / 12);
        if (startingVoice is not null && source is CompressedMusicCursor { WaitingForMpeg: true })
            frames = Math.Min(frames, PendingLimit(startingVoice));
        while (frames >= BlockFrames)
        {
            int count = ReadBlock(out var start);
            if (count == 0) break;
            prepared.Add(new(start, stereo.AsSpan(0, count).ToArray()));
            frames -= count;
        }
    }

    internal void Attach(AudioStreamPlayer streamPlayer)
    {
        player = streamPlayer;
        playback = (AudioStreamGeneratorPlayback)streamPlayer.GetStreamPlayback();
        capacity = playback.GetFramesAvailable();
        if (prepared is { } blocks)
        {
            foreach (var block in blocks) PushBlock(block.Start, block.Samples);
            prepared = null;
            playback.BeginResample();
        }
        else Refill();
        tree = streamPlayer.GetTree();
        tree.ProcessFrame += ProcessFrame;
    }

    internal void FillAfterStart() => Refill();

    internal void PreparePitchIncrease(float newPitch)
    {
        if (source is CompressedMusicCursor { WaitingForMpeg: true } && player is { } voice && newPitch > voice.PitchScale)
            Refill(pendingLimit: PendingLimit(voice, newPitch));
    }

    internal void Clear()
    {
        if (tree is not null) tree.ProcessFrame -= ProcessFrame;
        tree = null;
        lastReadback = CaptureReadback();
        source?.Dispose();
        source = null;
        playback = null;
        player = null;
        prepared = null;
        ResetQueue();
    }

    internal void ModifyRegion(CombatMusicCommand.Modify change)
    {
        if (source is null || playback is null) return;
        // Read host timing outside the mixer lock, including for a live seek.
        int pendingLimit = PendingLimit(player!);
        AudioServer.Lock();
        try
        {
            TrimConsumed();
            if (sourceEnded && framesQueued == 0) return;
            var readHead = ReadHead();
            bool replaceQueuedAudio = source.ChangeLoop(change.LoopStart, change.LoopEnd, readHead);
            if (!replaceQueuedAudio && !change.Position.HasValue) return;

            source.Reposition(readHead, change.Position);
            // The same mixer voice remains attached, with its volume and pause state intact.
            playback.Stop();
            playback.ClearBuffer();
            ResetQueue();
            playback.Start(0);
            // Prime the resampler inside the lock. Fill the remaining ring space after releasing it.
            Refill(Math.Max(BlockFrames, source.SampleRate / 12), pendingLimit);
            playback.BeginResample();
        }
        finally { AudioServer.Unlock(); }
        Refill();
    }

    internal CombatMusicReadback? CaptureReadback()
    {
        if (source is not { } cursor) return lastReadback;
        AudioServer.Lock();
        try
        {
            TrimConsumed();
            return cursor.Readback(ReadHead());
        }
        finally { AudioServer.Unlock(); }
    }

    private MusicPlaybackCursor.ReadPoint ReadHead()
    {
        if (queued.TryPeek(out var first))
            return first.Start with { Frame = first.Start.Frame + frontOffset };
        // Before mixer attachment the prepared PCM has not been consumed.
        if (prepared is { Count: > 0 } blocks) return blocks[0].Start;
        return source!.WriteHead;
    }

    private void ProcessFrame()
    {
        if (playback is null) return;
        Refill();
        if (!sourceEnded || playback.GetFramesAvailable() != capacity) return;

        // Let the resampler and mixer drain their lookahead after the ring runs empty.
        int skips = playback.GetSkips();
        drainedAtSkip ??= skips;
        if (skips - drainedAtSkip < 2) return;
        player?.Stop();
        Clear();
    }

    private int PendingLimit(AudioStreamPlayer voice, float? nextPitch = null)
    {
        if (source is not CompressedMusicCursor { WaitingForMpeg: true } cursor) return pendingBufferFrames;
        int fps = Engine.MaxFps;
        return MpegQueueLimit(cursor.SampleRate, (double)(nextPitch ?? voice.PitchScale) * AudioServer.PlaybackSpeedScale,
            fps > 0 ? fps : Engine.PhysicsTicksPerSecond, AudioServer.GetTimeSinceLastMix(), AudioServer.GetTimeToNextMix());
    }

    // A direct MP3 seek and PCM decoded from zero can differ. Until the cache is ready,
    // budget one process interval, one driver cycle (at least another process interval
    // for scheduling jitter), and one complete source block for resampling lookahead.
    internal static int MpegQueueLimit(int rate, double speed, int fps, double sinceMix, double untilMix)
    {
        int ceiling = rate / 4;
        if (fps <= 0 || !double.IsFinite(speed) || speed <= 0) return ceiling;
        double process = 1d / fps;
        double cycle = sinceMix + untilMix;
        if (sinceMix < 0 || untilMix < 0 || !double.IsFinite(cycle)) cycle = process;
        double demand = rate * speed * (process + Math.Max(process, cycle));
        return (int)Math.Min(ceiling, (Math.Ceiling(demand / BlockFrames) + 1) * BlockFrames);
    }

    // A second fill (including immediately after a batch commit) only replaces what
    // the mixer took. Free capacity alone is not an indication of mixer demand.
    internal static int PendingRoom(int capacity, int free, int limit) =>
        Math.Max(0, Math.Min(capacity, limit) - (capacity - free));

    private void Refill(int maximumFrames = int.MaxValue, int? pendingLimit = null)
    {
        if (playback is null || source is null || sourceEnded) return;
        TrimConsumed();
        int room = playback.GetFramesAvailable();
        // Keep less queued PCM while the background copy can still change the source.
        if (source.WaitingForBuffer) room = PendingRoom(capacity, room, pendingLimit ?? PendingLimit(player!));
        room = Math.Min(room, maximumFrames);
        while (room >= BlockFrames)
        {
            int count = ReadBlock(out var first);
            if (count == 0) break;
            PushBlock(first, count == BlockFrames ? stereo : stereo.AsSpan(0, count).ToArray());
            room -= count;
        }
    }

    private int ReadBlock(out MusicPlaybackCursor.ReadPoint first)
    {
        first = default;
        if (sourceEnded) return 0;
        int count;
        try { count = source!.Read(left, right, out first); }
        catch (Exception error) when (error is IOException or InvalidDataException)
        {
            GD.PushWarning($"Could not decode background music: {error.Message}");
            count = 0;
        }
        if (count <= 0)
        {
            sourceEnded = true;
            return 0;
        }
        for (int i = 0; i < count; i++) stereo[i] = new(left[i], right[i]);
        return count;
    }

    private void PushBlock(MusicPlaybackCursor.ReadPoint start, Vector2[] samples)
    {
        playback!.PushBuffer(samples);
        queued.Enqueue(new(start, samples.Length));
        framesQueued += samples.Length;
    }

    private void TrimConsumed()
    {
        if (playback is null) return;
        int remaining = capacity - playback.GetFramesAvailable();
        int consumed = framesQueued - remaining;
        while (consumed > 0 && queued.TryPeek(out var first))
        {
            int frames = first.Frames - frontOffset;
            if (consumed < frames)
            {
                frontOffset += consumed;
                break;
            }
            queued.Dequeue();
            consumed -= frames;
            frontOffset = 0;
        }
        framesQueued = remaining;
    }

    private void ResetQueue()
    {
        queued.Clear();
        framesQueued = 0;
        frontOffset = 0;
        sourceEnded = false;
        drainedAtSkip = null;
    }
}
