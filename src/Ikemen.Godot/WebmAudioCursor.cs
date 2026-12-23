using System;
using System.IO;
using FFmpeg.AutoGen;

namespace Ikemen.Godot;

/// <summary>Streams the first WebM audio track as stereo at its source sample rate.</summary>
internal sealed unsafe class WebmAudioCursor : MusicPlaybackCursor
{
    private readonly FfmpegMediaInput input;
    private readonly TimeSpan videoStart;
    private AVCodecContext* codec;
    private AVPacket* packet;
    private AVFrame* frame;
    private SwrContext* converter;
    private float[] samples = [];
    private int streamIndex, offset, available;
    private long position, silence, skip;
    private bool aligned, draining, ended;

    internal override int SampleRate { get; }
    protected override long Position => position;
    // Length is discovered by reading to EOF. The video owner rewinds both tracks together.
    protected override long Length => long.MaxValue;

    internal static WebmAudioCursor? TryOpen(byte[] content, TimeSpan videoStart)
    {
        var audio = new WebmAudioCursor(content, videoStart);
        if (audio.SampleRate > 0) return audio;
        audio.Dispose();
        return null;
    }

    private WebmAudioCursor(byte[] content, TimeSpan videoStart)
    {
        this.videoStart = videoStart;
        input = new(new MemoryStream(content, writable: false), "matroska", "WebM audio");
        try
        {
            var media = input.Format;
            for (int index = 0; index < media->nb_streams; index++)
            {
                var stream = media->streams[index];
                if (stream->codecpar->codec_type != AVMediaType.AVMEDIA_TYPE_AUDIO) continue;
                streamIndex = index;
                OpenAudio(stream);
                SampleRate = codec->sample_rate;
                break;
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void OpenAudio(AVStream* stream)
    {
        var decoder = ffmpeg.avcodec_find_decoder(stream->codecpar->codec_id);
        if (decoder == null) throw new NotSupportedException("FFmpeg has no decoder for this WebM audio track.");
        codec = ffmpeg.avcodec_alloc_context3(decoder);
        if (codec == null) throw new OutOfMemoryException("Could not allocate the WebM audio decoder.");
        Check(ffmpeg.avcodec_parameters_to_context(codec, stream->codecpar), "read codec parameters");
        codec->pkt_timebase = stream->time_base;
        Check(ffmpeg.avcodec_open2(codec, decoder, null), "open audio decoder");
        if (codec->sample_rate <= 0 || codec->ch_layout.nb_channels <= 0)
            throw new InvalidDataException("The WebM audio track has no sample rate or channels.");

        AVChannelLayout stereo = default;
        ffmpeg.av_channel_layout_default(&stereo, 2);
        try
        {
            SwrContext* resampler = null;
            int status = ffmpeg.swr_alloc_set_opts2(&resampler, &stereo, AVSampleFormat.AV_SAMPLE_FMT_FLT,
                codec->sample_rate, &codec->ch_layout, codec->sample_fmt, codec->sample_rate, 0, null);
            converter = resampler;
            Check(status, "set stereo conversion parameters");
            Check(ffmpeg.swr_init(converter), "initialize stereo conversion");
        }
        finally { ffmpeg.av_channel_layout_uninit(&stereo); }
        packet = ffmpeg.av_packet_alloc();
        frame = ffmpeg.av_frame_alloc();
        if (packet == null || frame == null) throw new OutOfMemoryException("Could not allocate WebM audio packets.");
    }

    protected override void Seek(long sample) =>
        throw new NotSupportedException("The storyboard reopens its video and audio tracks together.");

    protected override int Decode(Span<float> left, Span<float> right)
    {
        int written = 0;
        while (written < left.Length)
        {
            if (offset == available && !ReadSamples()) break;
            if (silence > 0)
            {
                int quiet = (int)Math.Min(silence, left.Length - written);
                left.Slice(written, quiet).Clear();
                right.Slice(written, quiet).Clear();
                silence -= quiet;
                written += quiet;
                continue;
            }
            if (skip > 0)
            {
                int discard = (int)Math.Min(skip, available - offset);
                offset += discard;
                skip -= discard;
                continue;
            }
            int count = Math.Min(available - offset, left.Length - written);
            for (int i = 0; i < count; i++)
            {
                left[written + i] = samples[2 * (offset + i)];
                right[written + i] = samples[2 * (offset + i) + 1];
            }
            offset += count;
            written += count;
        }
        position += written;
        return written;
    }

    private bool ReadSamples()
    {
        while (!ended)
        {
            int status = ffmpeg.avcodec_receive_frame(codec, frame);
            if (status == ffmpeg.AVERROR_EOF)
            {
                ended = true;
                break;
            }
            if (status == -ffmpeg.EAGAIN)
            {
                if (draining) throw new InvalidDataException("The WebM audio decoder requested another packet after EOF.");
                SendPacket();
                continue;
            }
            Check(status, "decode audio frame");
            try
            {
                if (frame->nb_samples <= 0) continue;
                AlignStart();
                int floats = checked(2 * frame->nb_samples);
                if (samples.Length < floats) samples = new float[floats];
                fixed (float* data = samples)
                {
                    byte* output = (byte*)data;
                    available = ffmpeg.swr_convert(converter, &output, frame->nb_samples, frame->extended_data, frame->nb_samples);
                }
                Check(available, "convert samples to stereo");
                offset = 0;
                if (available != 0) return true;
            }
            finally { ffmpeg.av_frame_unref(frame); }
        }
        return false;
    }

    private void AlignStart()
    {
        if (aligned) return;
        aligned = true;
        if (frame->pts == ffmpeg.AV_NOPTS_VALUE) return;
        var sampleBase = new AVRational { num = 1, den = SampleRate };
        var ticksBase = new AVRational { num = 1, den = (int)TimeSpan.TicksPerSecond };
        long audioSample = ffmpeg.av_rescale_q(frame->pts, codec->pkt_timebase, sampleBase);
        long videoSample = ffmpeg.av_rescale_q(videoStart.Ticks, ticksBase, sampleBase);
        silence = Math.Max(0, audioSample - videoSample);
        skip = Math.Max(0, videoSample - audioSample);
    }

    private void SendPacket()
    {
        while (true)
        {
            int status = ffmpeg.av_read_frame(input.Format, packet);
            if (status == ffmpeg.AVERROR_EOF)
            {
                Check(ffmpeg.avcodec_send_packet(codec, null), "finish audio decoder");
                draining = true;
                return;
            }
            Check(status, "read audio packet");
            try
            {
                if (packet->stream_index != streamIndex) continue;
                Check(ffmpeg.avcodec_send_packet(codec, packet), "send audio packet to decoder");
                return;
            }
            finally { ffmpeg.av_packet_unref(packet); }
        }
    }

    private static void Check(int status, string operation) => FfmpegMediaInput.Check(status, "WebM audio", operation);

    public override void Dispose()
    {
        if (converter != null) { var allocated = converter; ffmpeg.swr_free(&allocated); converter = null; }
        if (frame != null) { var allocated = frame; ffmpeg.av_frame_free(&allocated); frame = null; }
        if (packet != null) { var allocated = packet; ffmpeg.av_packet_free(&allocated); packet = null; }
        if (codec != null) { var allocated = codec; ffmpeg.avcodec_free_context(&allocated); codec = null; }
        input.Dispose();
    }
}
