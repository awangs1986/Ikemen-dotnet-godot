using System;
using System.IO;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Decodes the video and audio due on a background layer's authored clock.</summary>
internal sealed class GodotBackgroundVideo : IDisposable
{
    private static readonly TimeSpan DefaultFrameInterval = TimeSpan.FromSeconds(1d / 60);
    private readonly Node owner;
    private readonly StoryboardVideoLayer layer;
    private readonly byte[] media;
    private readonly string? filterDescription;
    private readonly DesktopConfiguration? audioConfiguration;
    private GodotBufferedMusic? audio;
    private AudioStreamPlayer? voice;
    private WebmVideoDecoder? decoder;
    private WebmVideoFrame? next;
    private byte[]? nextPixels, displayPixels;
    private TimeSpan loopStart, firstFrameTime, lastFrameTime, lastFrameDuration;
    private TimeSpan frameInterval = DefaultFrameInterval;
    private bool hasFrame, ended, disposed, audioEnabled, visible, playing, muted;

    internal ImageTexture? Texture { get; private set; }

    public GodotBackgroundVideo(Node owner, StoryboardVideoLayer layer, DesktopStartupPlan? startup)
    {
        this.owner = owner;
        this.layer = layer;
        media = layer.ReadMedia();
        var size = startup is not null
            ? new Vector2I(startup.Video.GameWidth, startup.Video.GameHeight)
            : owner.GetWindow().ContentScaleSize;
        if (startup is null && size == Vector2I.Zero) size = owner.GetWindow().Size;
        filterDescription = WebmVideoFilter.Describe(layer, size.X, size.Y);
        decoder = WebmVideoDecoder.Open(media, filterDescription);
        // Report once per asset, including when only the seek table is short.
        // Keep playing all decodable frames on the original authored clock.
        if (decoder.MissingSegmentBytes is long missing && missing > 0)
            GD.PushWarning($"{layer.Path}: WebM segment is truncated by {missing} byte(s).");
        audioConfiguration = startup?.Configuration;
        audioEnabled = decoder.HasAudioTrack && startup is not null &&
            !startup.CommandLine.ContainsKey("-nomusic") && !startup.CommandLine.ContainsKey("-nosound");
    }

    public static bool IsMediaError(Exception error) =>
        error is IOException or InvalidDataException or UnauthorizedAccessException or NotSupportedException or
            DllNotFoundException or EntryPointNotFoundException or BadImageFormatException or InvalidOperationException;

    internal void Pause()
    {
        playing = false;
        ApplyAudioState();
    }

    internal void SetMuted(bool value)
    {
        muted = value;
        ApplyAudioState();
    }

    public void Present(long mediaTicks, bool visible, bool playing, bool muted = false, GodotAudioStartBatch? audioStarts = null)
    {
        this.visible = visible;
        this.playing = playing;
        this.muted = muted;
        ApplyAudioState();
        if (!playing || decoder is null) return;
        var clock = TimeSpan.FromSeconds(mediaTicks / 60d);
        try
        {
            WebmVideoFrame? latest = null;
            TimeSpan? audioStart = null;
            while (true)
            {
                next ??= decoder.ReadNextFrame(ref nextPixels);
                if (next is null)
                {
                    if (layer.Loop && hasFrame)
                    {
                        // Ikemen rewinds at EOF after pacing to the final picture's PTS.
                        // A clip with no PTS span still needs to advance the scene clock on each rewind.
                        var loopDuration = lastFrameTime > TimeSpan.Zero ? lastFrameTime : lastFrameDuration;
                        if (clock < loopStart + loopDuration) break;
                        loopStart += loopDuration;
                        decoder.Dispose();
                        decoder = WebmVideoDecoder.Open(media, filterDescription);
                        hasFrame = false;
                        continue;
                    }
                    // Lookahead may find EOF while the final picture is still due.
                    // Keep it through its presentation interval on the scene clock.
                    if (!layer.Loop && (!hasFrame || clock >= lastFrameTime + lastFrameDuration))
                    {
                        ended = true;
                        CloseMedia();
                        return;
                    }
                    break;
                }
                if (!hasFrame) firstFrameTime = next.PresentationTime;
                // Each playback epoch starts at its first picture, regardless of the container's PTS origin.
                var elapsed = next.PresentationTime - firstFrameTime;
                if (elapsed < TimeSpan.Zero) elapsed = TimeSpan.Zero;
                if (loopStart + elapsed > clock) break;
                // Audio alignment still uses the original PTS shared by both streams.
                if (!hasFrame) audioStart = firstFrameTime;
                if (hasFrame && elapsed > lastFrameTime) frameInterval = elapsed - lastFrameTime;
                lastFrameTime = elapsed;
                lastFrameDuration = next.Duration > TimeSpan.Zero ? next.Duration : frameInterval;
                hasFrame = true;
                latest = next;
                next = null;
                // Reserve the due image while decoding one frame ahead. A later due image takes its place.
                (displayPixels, nextPixels) = (nextPixels, displayPixels);
            }
            if (visible && latest is not null) Upload(latest);
            if (audioStart is { } first) StartAudio(first, audioStarts);
        }
        catch (Exception error) when (IsMediaError(error))
        {
            GD.PushWarning($"{layer.Path}: {error.Message}");
            CloseMedia();
        }
    }

    private void StartAudio(TimeSpan firstVideoFrame, GodotAudioStartBatch? audioStarts)
    {
        if (!audioEnabled) return;
        StopAudio();
        try
        {
            var source = WebmAudioCursor.TryOpen(media, firstVideoFrame);
            if (source is null)
            {
                audioEnabled = false;
                return;
            }
            audio ??= new();
            var stream = audio.Prepare(source);
            if (voice is null)
            {
                voice = new() { Name = "BackgroundVideoAudio" };
                owner.AddChild(voice);
            }
            voice.Stream = stream;
            ApplyAudioState();
            if (audioStarts is null) StartPreparedAudio();
            else
            {
                audio.PrepareStart();
                audioStarts.Add(StartPreparedAudio, audio.FillAfterStart);
            }
        }
        catch (Exception error) when (IsMediaError(error))
        {
            DisableAudio(error);
        }
    }

    private void StartPreparedAudio()
    {
        try
        {
            voice!.Play();
            audio!.Attach(voice);
            ApplyAudioState();
        }
        catch (Exception error) when (IsMediaError(error))
        {
            DisableAudio(error);
        }
    }

    private void DisableAudio(Exception error)
    {
        audioEnabled = false;
        StopAudio();
        GD.PushWarning($"{layer.Path}: {error.Message}");
    }

    private void ApplyAudioState()
    {
        if (voice is null) return;
        // A hidden layer or a muted motif still consumes audio. Enable freezes both tracks.
        voice.VolumeLinear = visible && !muted ? (float)audioConfiguration!.BackgroundMusicGain(layer.Volume) : 0;
        bool paused = !playing;
        if (voice.StreamPaused != paused) voice.StreamPaused = paused;
    }

    private void StopAudio()
    {
        if (voice is not null)
        {
            voice.Stop();
            voice.Stream = null;
        }
        audio?.Clear();
    }

    private void Upload(WebmVideoFrame frame)
    {
        // Premultiply before linear sampling so transparent padding does not darken the edge.
        var pixels = frame.Rgba;
        for (int i = 0; i < pixels.Length; i += 4)
        {
            int alpha = pixels[i + 3];
            if (alpha == 255) continue;
            pixels[i] = (byte)((pixels[i] * alpha + 127) / 255);
            pixels[i + 1] = (byte)((pixels[i + 1] * alpha + 127) / 255);
            pixels[i + 2] = (byte)((pixels[i + 2] * alpha + 127) / 255);
        }
        using var image = Image.CreateFromData(frame.Width, frame.Height, false, Image.Format.Rgba8, pixels);
        if (Texture is { } current && current.GetWidth() == frame.Width && current.GetHeight() == frame.Height)
        {
            current.Update(image);
            return;
        }
        Texture?.Dispose();
        Texture = ImageTexture.CreateFromImage(image);
    }

    public void Rewind()
    {
        // Stage.reset reuses the instance. A finished one-shot has a closed bgVideo.done;
        // only a still-live stream can rewind. A newly attached stage gets a new instance.
        if (disposed || ended) return;
        CloseMedia();
        loopStart = lastFrameTime = lastFrameDuration = TimeSpan.Zero;
        frameInterval = DefaultFrameInterval;
        hasFrame = false;
        try { decoder = WebmVideoDecoder.Open(media, filterDescription); }
        catch (Exception error) when (IsMediaError(error))
        {
            GD.PushWarning($"{layer.Path}: {error.Message}");
        }
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        CloseMedia();
        if (voice is not null && GodotObject.IsInstanceValid(voice) && !voice.IsQueuedForDeletion())
            voice.QueueFree();
        voice = null;
    }

    private void CloseMedia()
    {
        StopAudio();
        decoder?.Dispose();
        decoder = null;
        next = null;
        nextPixels = displayPixels = null;
        Texture?.Dispose();
        Texture = null;
    }
}
