using System;
using System.IO;
using System.Runtime.InteropServices;
using FFmpeg.AutoGen;

namespace Ikemen.Godot;

/// <summary>Owns a single seekable FFmpeg input. Media cannot open secondary resources.</summary>
internal sealed unsafe class FfmpegMediaInput : IDisposable
{
    private static readonly avio_alloc_context_read_packet ReadInput = Read;
    private static readonly avio_alloc_context_seek SeekInput = Seek;
    private static readonly AVFormatContext_io_open RejectAdditionalInput = RejectOpen;

    private readonly Stream input;
    private GCHandle inputHandle;
    private AVIOContext* io;
    private AVFormatContext* format;
    private bool disposed;

    internal AVFormatContext* Format => format;

    internal FfmpegMediaInput(Stream input, string demuxer, string mediaType)
    {
        this.input = input;
        try
        {
            FfmpegLibraries.EnsureAvailable();
            Open(demuxer, mediaType);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Open(string demuxer, string mediaType)
    {
        var implementation = ffmpeg.av_find_input_format(demuxer);
        if (implementation == null) throw new NotSupportedException($"FFmpeg was built without the {mediaType} demuxer.");

        inputHandle = GCHandle.Alloc(input);
        const int bufferSize = 32 * 1024;
        var buffer = (byte*)ffmpeg.av_malloc(bufferSize);
        if (buffer == null) throw new OutOfMemoryException("Could not allocate an FFmpeg read buffer.");
        io = ffmpeg.avio_alloc_context(buffer, bufferSize, 0, (void*)GCHandle.ToIntPtr(inputHandle),
            ReadInput, default, SeekInput);
        if (io == null)
        {
            ffmpeg.av_free(buffer);
            throw new OutOfMemoryException("Could not allocate an FFmpeg read context.");
        }

        format = ffmpeg.avformat_alloc_context();
        if (format == null) throw new OutOfMemoryException("Could not allocate an FFmpeg media context.");
        format->pb = io;
        format->flags |= ffmpeg.AVFMT_FLAG_CUSTOM_IO;
        format->io_open = RejectAdditionalInput;

        var opening = format;
        int status = ffmpeg.avformat_open_input(&opening, null!, implementation, null);
        format = opening;
        Check(status, mediaType, "open media");
        Check(ffmpeg.avformat_find_stream_info(format, null), mediaType, "read stream information");
    }

    private static int Read(void* stream, byte* destination, int count)
    {
        try
        {
            int read = ((Stream)GCHandle.FromIntPtr((IntPtr)stream).Target!).Read(new Span<byte>(destination, count));
            return read == 0 ? ffmpeg.AVERROR_EOF : read;
        }
        catch (Exception) { return -5; } // EIO, passed through FFmpeg's read result.
    }

    private static long Seek(void* stream, long offset, int whence)
    {
        try
        {
            var input = (Stream)GCHandle.FromIntPtr((IntPtr)stream).Target!;
            int operation = whence & ~ffmpeg.AVSEEK_FORCE;
            return operation == ffmpeg.AVSEEK_SIZE ? input.Length : input.Seek(offset, (SeekOrigin)operation);
        }
        catch (Exception) { return -5; }
    }

    private static int RejectOpen(AVFormatContext* context, AVIOContext** resource, string url, int flags,
        AVDictionary** options) => -ffmpeg.EINVAL;

    internal static void Check(int status, string mediaType, string operation)
    {
        if (status >= 0) return;
        const int bufferSize = 64;
        byte* message = stackalloc byte[bufferSize];
        string detail = ffmpeg.av_strerror(status, message, bufferSize) == 0
            ? Marshal.PtrToStringUTF8((IntPtr)message) ?? status.ToString()
            : status.ToString();
        throw new InvalidDataException($"{mediaType} could not {operation}: {detail}.");
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        if (format != null) { var context = format; ffmpeg.avformat_close_input(&context); }
        if (io != null)
        {
            // FFmpeg may replace the allocation while probing the input.
            ffmpeg.av_free(io->buffer);
            var context = io;
            ffmpeg.avio_context_free(&context);
        }
        if (inputHandle.IsAllocated) inputHandle.Free();
        input.Dispose();
    }
}
