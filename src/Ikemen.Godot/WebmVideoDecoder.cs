// Ikemen GO v1.0.0 video_ffmpeg.go and Reisen 7972c2bbc957: decode, timestamps, and RGBA conversion.
using System;
using System.IO;
using FFmpeg.AutoGen;

namespace Ikemen.Godot;

/// <summary>A decoded video frame with tightly packed, straight-alpha RGBA pixels.</summary>
public sealed record WebmVideoFrame(int Width, int Height, TimeSpan PresentationTime, byte[] Rgba)
{
    /// <summary>The decoded presentation duration, or zero when the media does not supply it.</summary>
    public TimeSpan Duration { get; init; }
}

/// <summary>Reads VP8 or VP9 video in presentation order. Call ReadNextFrame and Dispose on one thread.</summary>
public sealed unsafe class WebmVideoDecoder : IDisposable
{
    private readonly FfmpegMediaInput input;
    private AVCodecContext* codec;
    private AVPacket* packet;
    private AVFrame* decoded;
    private AVFrame* converted;
    private SwsContext* scaler;
    private string? filterDescription;
    private WebmVideoFilter? filter;
    private int streamIndex;
    private AVRational timeBase;
    private bool draining;
    private bool ended;
    private bool disposed;

    internal bool HasAudioTrack { get; private set; }

    /// <summary>Bytes missing from the declared segment. Null means that no finite extent was available.</summary>
    public long? MissingSegmentBytes { get; }

    public static WebmVideoDecoder Open(string path) => new(File.OpenRead(path));

    public static WebmVideoDecoder Open(ReadOnlyMemory<byte> content) =>
        new(new MemoryStream(content.ToArray(), writable: false));

    internal static WebmVideoDecoder Open(byte[] media, string? filterDescription) =>
        new(new MemoryStream(media, writable: false), filterDescription);

    private WebmVideoDecoder(Stream input, string? filterDescription = null)
    {
        try { MissingSegmentBytes = WebmSegment.MissingBytes(input); }
        catch
        {
            input.Dispose();
            throw;
        }
        this.input = new(input, "matroska", "WebM");
        this.filterDescription = filterDescription;
        try
        {
            OpenMedia();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Decodes the next frame. Returns null after the final buffered frame.</summary>
    public WebmVideoFrame? ReadNextFrame()
    {
        byte[]? pixels = null;
        return ReadNextFrame(ref pixels);
    }

    /// <summary>Decodes into a caller-owned buffer, replacing it when the frame size changes.</summary>
    /// <remarks>The returned pixels remain valid until the buffer is passed back for another frame.</remarks>
    public WebmVideoFrame? ReadNextFrame(ref byte[]? reusableRgba)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        if (ended) return null;

        while (true)
        {
            int status = ffmpeg.avcodec_receive_frame(codec, decoded);
            if (status == ffmpeg.AVERROR_EOF)
            {
                ended = true;
                return null;
            }
            if (status != -ffmpeg.EAGAIN)
            {
                Check(status, "decode frame");
                try { return ConvertFrame(ref reusableRgba); }
                finally { ffmpeg.av_frame_unref(decoded); }
            }
            if (draining)
                throw new InvalidDataException("The WebM decoder requested input after reaching the end of the stream.");
            SendVideoPacket();
        }
    }

    private void OpenMedia()
    {
        var media = input.Format;
        AVStream* stream = null;
        for (int i = 0; i < media->nb_streams; i++)
        {
            var type = media->streams[i]->codecpar->codec_type;
            if (type == AVMediaType.AVMEDIA_TYPE_AUDIO) HasAudioTrack = true;
            if (type != AVMediaType.AVMEDIA_TYPE_VIDEO || stream != null) continue;
            stream = media->streams[i];
            streamIndex = i;
        }
        if (stream == null) throw new InvalidDataException("The WebM file contains no video stream.");
        timeBase = stream->time_base;
        if (timeBase.num <= 0 || timeBase.den <= 0)
            throw new InvalidDataException("The WebM stream has an invalid time base.");

        // Only the libvpx wrappers decode the second payload carrying WebM alpha.
        string decoder = stream->codecpar->codec_id switch
        {
            AVCodecID.AV_CODEC_ID_VP8 => "libvpx",
            AVCodecID.AV_CODEC_ID_VP9 => "libvpx-vp9",
            _ => throw new NotSupportedException("The WebM video stream is not VP8 or VP9.")
        };
        var implementation = ffmpeg.avcodec_find_decoder_by_name(decoder);
        if (implementation == null)
            throw new NotSupportedException($"FFmpeg was built without the {decoder} video decoder.");
        codec = ffmpeg.avcodec_alloc_context3(implementation);
        if (codec == null) throw new OutOfMemoryException("Could not allocate the WebM decoder.");
        Check(ffmpeg.avcodec_parameters_to_context(codec, stream->codecpar), "read codec parameters");
        codec->max_pixels = Array.MaxLength / 4;
        Check(ffmpeg.avcodec_open2(codec, implementation, null), "open video decoder");

        packet = ffmpeg.av_packet_alloc();
        decoded = ffmpeg.av_frame_alloc();
        converted = ffmpeg.av_frame_alloc();
        if (packet == null || decoded == null || converted == null)
            throw new OutOfMemoryException("Could not allocate WebM packets and frames.");
    }

    private void SendVideoPacket()
    {
        while (true)
        {
            int status = ffmpeg.av_read_frame(input.Format, packet);
            if (status == ffmpeg.AVERROR_EOF)
            {
                Check(ffmpeg.avcodec_send_packet(codec, null), "finish video decoder");
                draining = true;
                return;
            }
            Check(status, "read packet");
            try
            {
                if (packet->stream_index != streamIndex) continue;
                Check(ffmpeg.avcodec_send_packet(codec, packet), "send packet to video decoder");
                return;
            }
            finally { ffmpeg.av_packet_unref(packet); }
        }
    }

    private WebmVideoFrame ConvertFrame(ref byte[]? reusableRgba)
    {
        if (filter is null && filterDescription is { } description)
        {
            try { filter = new(description, decoded, timeBase); }
            // Reisen falls back to the native frame if its spatial graph cannot be created.
            catch (InvalidDataException) { filterDescription = null; }
        }
        var pixels = filter is null ? ConvertNativeFrame() : filter.Apply(decoded);
        int width = pixels->width;
        int height = pixels->height;
        if (width <= 0 || height <= 0 || (long)width * height > Array.MaxLength / 4)
            throw new InvalidDataException("The WebM frame dimensions cannot fit in an RGBA buffer.");

        int rowBytes = width * 4;
        int length = rowBytes * height;
        if (reusableRgba?.Length != length)
            reusableRgba = GC.AllocateUninitializedArray<byte>(length);
        byte[] rgba = reusableRgba;
        int stride = pixels->linesize[0];
        if (stride == rowBytes)
            new ReadOnlySpan<byte>(pixels->data[0], rgba.Length).CopyTo(rgba);
        else
        {
            for (int y = 0; y < height; y++)
                new ReadOnlySpan<byte>(pixels->data[0] + y * stride, rowBytes)
                    .CopyTo(rgba.AsSpan(y * rowBytes, rowBytes));
        }

        long pts = decoded->pts != ffmpeg.AV_NOPTS_VALUE ? decoded->pts : decoded->best_effort_timestamp;
        if (pts == ffmpeg.AV_NOPTS_VALUE)
            throw new InvalidDataException("A WebM frame has no presentation timestamp.");
        var ticksBase = new AVRational { num = 1, den = (int)TimeSpan.TicksPerSecond };
        var ticks = ffmpeg.av_rescale_q(pts, timeBase, ticksBase);
        // FFmpeg reports frame duration in the same time base as its PTS.
        var duration = ffmpeg.av_rescale_q(decoded->duration, timeBase, ticksBase);
        return new(width, height, TimeSpan.FromTicks(ticks), rgba) { Duration = TimeSpan.FromTicks(duration) };
    }

    private AVFrame* ConvertNativeFrame()
    {
        int width = decoded->width;
        int height = decoded->height;
        if (width <= 0 || height <= 0 || (long)width * height > Array.MaxLength / 4)
            throw new InvalidDataException("The WebM frame dimensions cannot fit in an RGBA buffer.");
        if (converted->width != width || converted->height != height)
        {
            ffmpeg.av_frame_unref(converted);
            converted->width = width;
            converted->height = height;
            converted->format = (int)AVPixelFormat.AV_PIX_FMT_RGBA;
            Check(ffmpeg.av_frame_get_buffer(converted, 32), "allocate RGBA frame");
        }

        scaler = ffmpeg.sws_getCachedContext(scaler, width, height, (AVPixelFormat)decoded->format,
            width, height, AVPixelFormat.AV_PIX_FMT_RGBA, ffmpeg.SWS_BICUBIC, null, null, null);
        if (scaler == null) throw new InvalidDataException("Could not convert the WebM frame to RGBA.");
        int rows = ffmpeg.sws_scale(scaler, decoded->data, decoded->linesize, 0, height,
            converted->data, converted->linesize);
        Check(rows, "convert frame to RGBA");
        if (rows != height) throw new InvalidDataException("FFmpeg did not fill the entire RGBA frame.");
        return converted;
    }

    private static void Check(int status, string operation) => FfmpegMediaInput.Check(status, "WebM", operation);

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        filter?.Dispose();
        if (scaler != null) ffmpeg.sws_freeContext(scaler);
        if (converted != null) { var frame = converted; ffmpeg.av_frame_free(&frame); }
        if (decoded != null) { var frame = decoded; ffmpeg.av_frame_free(&frame); }
        if (packet != null) { var allocated = packet; ffmpeg.av_packet_free(&allocated); }
        if (codec != null) { var context = codec; ffmpeg.avcodec_free_context(&context); }
        input.Dispose();
    }
}
