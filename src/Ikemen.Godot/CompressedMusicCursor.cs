using System;
using System.Buffers.Binary;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Ikemen.Core;
using NLayer;
using NVorbis;

namespace Ikemen.Godot;

/// <summary>Decodes Ogg Vorbis and MPEG Layer III in source frames.</summary>
internal sealed class CompressedMusicCursor : MusicPlaybackCursor
{
    private const int DecodeFrames = 8192;
    private readonly MemoryStream input;
    private readonly VorbisReader? vorbis;
    private readonly MpegFile? mpeg;
    private readonly int channels;
    private readonly int rightChannel;
    private readonly long samples;
    private readonly long? mpegEnd;
    private readonly float[] interleaved;
    private readonly CancellationTokenSource? cancellation;
    private Task<MusicRamBuffer?>? pendingBuffer;
    private MusicRamBuffer? buffer;
    private long position;

    internal override int SampleRate { get; }
    internal override bool WaitingForBuffer => pendingBuffer is { IsCompleted: false };
    internal bool WaitingForMpeg => mpeg is not null && WaitingForBuffer;
    protected override long Position => position;
    protected override long Length => mpegEnd.HasValue ? samples : buffer?.Length ?? samples;

    internal static CompressedMusicCursor Open(byte[] data, string extension, BackgroundMusicTrack track, bool cacheLoops)
    {
        int offset = extension == ".mp3" ? PrepareMpeg(data) : 0;
        long? end = extension == ".mp3" ? CompleteMpegSamplesBeforeTruncation(data.AsSpan(offset)) : null;
        return new(data, offset, extension, track, cacheLoops, end);
    }

    private CompressedMusicCursor(byte[] data, int offset, string extension, BackgroundMusicTrack track,
        bool cacheLoops, long? mpegEnd)
    {
        this.mpegEnd = mpegEnd;
        input = new MemoryStream(data, offset, data.Length - offset, writable: false);
        try
        {
            if (extension == ".ogg")
            {
                vorbis = new VorbisReader(input, closeOnDispose: false) { ClipSamples = false };
                SampleRate = vorbis.SampleRate;
                channels = vorbis.Channels;
                samples = vorbis.TotalSamples;
                // Match the original's front-channel selection for surround files.
                rightChannel = channels switch { 1 => 0, 2 or 4 => 1, _ => 2 };
            }
            else
            {
                mpeg = new MpegFile(input);
                SampleRate = mpeg.SampleRate;
                channels = mpeg.Channels;
                samples = channels > 0 ? mpeg.Length / sizeof(float) / channels : 0;
                rightChannel = channels == 1 ? 0 : 1;
            }
            if (SampleRate <= 0 || channels is < 1 or > byte.MaxValue || samples <= 0 || mpegEnd == 0)
                throw new InvalidDataException("Invalid compressed music stream or missing sample data.");
            interleaved = new float[DecodeFrames * channels];
            ConfigureLoop(track);
            if (track.StartPosition != 0) Seek(NormalizePosition(track.StartPosition));

            if (cacheLoops && WriteHead.RemainingWraps != 0 && samples <= int.MaxValue / (sizeof(float) * 2))
            {
                cancellation = new();
                var token = cancellation.Token;
                pendingBuffer = Task.Run(() =>
                {
                    using var reader = new CompressedMusicCursor(data, offset, extension,
                        track with { StartPosition = 0 }, cacheLoops: false, mpegEnd: mpegEnd);
                    return MusicRamBuffer.Decode((int)reader.Length, reader.DecodeForCache, token);
                }, token);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    protected override void Seek(long frame)
    {
        if (buffer is not null || frame == samples || mpegEnd is { } end && frame >= end)
        {
            position = frame;
            return;
        }
        if (vorbis is not null)
        {
            vorbis.SamplePosition = frame;
            position = frame;
            return;
        }

        long stride = sizeof(float) * channels;
        mpeg!.Position = frame * stride;
        // NLayer resynchronizes at an MPEG frame boundary. Consume the residual whole samples.
        position = mpeg.Position / stride;
        while (position < frame)
        {
            int count = (int)Math.Min(frame - position, DecodeFrames);
            int skipped = mpeg.ReadSamples(interleaved, 0, count * channels) / channels;
            if (skipped == 0) break;
            position += skipped;
        }
    }

    protected override int Decode(Span<float> left, Span<float> right)
    {
        if (mpegEnd is { } end)
        {
            if (buffer is { } cached) end = Math.Min(end, cached.Length);
            int readableFrames = (int)Math.Clamp(end - position, 0, left.Length);
            if (readableFrames == 0) return 0;
            left = left[..readableFrames];
            right = right[..readableFrames];
        }
        if (buffer is not null)
        {
            buffer.CopyFrames((int)position, left, right);
            position += left.Length;
            return left.Length;
        }

        int count = left.Length * channels;
        int frames = (vorbis is not null ? vorbis.ReadSamples(interleaved, 0, count)
            : mpeg!.ReadSamples(interleaved, 0, count)) / channels;
        for (int frame = 0; frame < frames; ++frame)
        {
            int index = frame * channels;
            left[frame] = interleaved[index];
            right[frame] = interleaved[index + rightChannel];
        }
        position += frames;
        return frames;
    }

    private int DecodeForCache(Span<float> left, Span<float> right)
    {
        int frames = Decode(left, right);
        // The original RAM buffer stores decoded Vorbis and MPEG samples as signed PCM16.
        for (int i = 0; i < frames; i++)
        {
            left[i] = Pcm16(left[i]);
            right[i] = Pcm16(right[i]);
        }
        return frames;
    }

    private static float Pcm16(float value) => (int)Math.Clamp(value * 32768, -32768, 32767) / 32768f;

    protected override void PrepareRead()
    {
        if (pendingBuffer is not { IsCompleted: true } task) return;
        pendingBuffer = null;
        if (task.Exception is { } error)
            global::Godot.GD.PushWarning($"Could not buffer compressed music: {error.GetBaseException().Message}");
        if (!task.IsCompletedSuccessfully || task.Result is not { } cached) return;
        buffer = cached;
        if (!mpegEnd.HasValue)
        {
            position = Math.Min(position, cached.Length);
            CapLoopEnd();
        }
    }

    public override void Dispose()
    {
        cancellation?.Cancel();
        cancellation?.Dispose();
        vorbis?.Dispose();
        mpeg?.Dispose();
        input.Dispose();
    }

    private static int PrepareMpeg(Span<byte> content)
    {
        // The original skips ID3 tags but counts the initial MPEG frame and encoder padding.
        int offset = 0;
        while (content[offset..].StartsWith("ID3"u8))
        {
            var tag = content[offset..];
            if (tag.Length < 10 || ((tag[6] | tag[7] | tag[8] | tag[9]) & 128) != 0)
                throw new InvalidDataException("Invalid ID3 tag length.");
            int length = (tag[6] << 21) | (tag[7] << 14) | (tag[8] << 7) | tag[9];
            // The ID3v2.4 footer is outside the body size.
            int header = 10 + (tag[3] == 4 && (tag[5] & 16) != 0 ? 10 : 0);
            if (length > tag.Length - header) throw new InvalidDataException("Truncated ID3 tag.");
            offset += header + length;
        }
        var frame = content[offset..];
        if (frame.Length < 4 || frame[0] != 255 || (frame[1] & 0xe6) != 0xe2) return offset;
        bool mpeg1 = (frame[1] & 24) == 24;
        bool mono = (frame[3] & 0xc0) == 0xc0;
        int index = mpeg1 && !mono ? 36 : !mpeg1 && mono ? 13 : 21;
        // Keep the frame by disabling NLayer's gapless metadata handling on this private input.
        if (frame.Length >= index + 4 && (frame[index..].StartsWith("Xing"u8) || frame[index..].StartsWith("Info"u8)))
            frame.Slice(index, 4).Clear();
        if (frame.Length >= 40 && frame[36..].StartsWith("VBRI"u8)) frame.Slice(36, 4).Clear();
        return offset;
    }

    private static long? CompleteMpegSamplesBeforeTruncation(ReadOnlySpan<byte> input)
    {
        ReadOnlySpan<int> rates = [44100, 48000, 32000];
        ReadOnlySpan<int> mpeg1Bitrates = [0, 32, 40, 48, 56, 64, 80, 96, 112, 128, 160, 192, 224, 256, 320];
        ReadOnlySpan<int> lowBitrates = [0, 8, 16, 24, 32, 40, 48, 56, 64, 80, 96, 112, 128, 144, 160];
        long completeSamples = 0;
        while (input.Length >= 4)
        {
            uint header = BinaryPrimitives.ReadUInt32BigEndian(input);
            int version = (int)(header >> 19) & 3;
            int bitrateIndex = (int)(header >> 12) & 15;
            int rateIndex = (int)(header >> 10) & 3;
            // Walk a contiguous, self-describing Layer III stream. Leave free-format
            // frames and trailing tags to NLayer if the header cannot give a size.
            if ((header & 0xffe60000) != 0xffe20000 || version == 1 || bitrateIndex is 0 or 15 || rateIndex == 3)
                return null;

            bool mpeg1 = version == 3;
            int rate = rates[rateIndex] >> (mpeg1 ? 0 : version == 2 ? 1 : 2);
            int bitrate = (mpeg1 ? mpeg1Bitrates : lowBitrates)[bitrateIndex];
            int padding = (int)(header >> 9) & 1;
            int frameBytes = (mpeg1 ? 144000 : 72000) * bitrate / rate + padding;
            // NLayer reports and may synthesize the whole final frame even when its
            // payload is short. Preserve that declared length, but stop PCM at the
            // last complete frame as the original stream reader does.
            if (frameBytes > input.Length) return completeSamples;

            completeSamples += mpeg1 ? 1152 : 576;
            input = input[frameBytes..];
        }
        return null;
    }
}
