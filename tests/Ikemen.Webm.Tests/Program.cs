using System.Security.Cryptography;
using System.Text;
using Ikemen.Godot;

const string LogoHash = "8a876c6f7db2d3e1645a5f8d294473106e38412ffafc7d2f30dcbe8dfcb62296";
// One line per frame: index, PTS in 100 ns ticks, width, height, nonopaque pixel count, and RGBA SHA-256.
// Recorded with the original release's native FFmpeg, using Reisen's SWS_BICUBIC conversion.
const string OracleHash = "6aa7d38338523b5d7ea5eab1be91e223f6c4304d371759aaeb4e20a351fc02e9";

if (args.Length != 1)
{
    Console.Error.WriteLine("Usage: dotnet run --project tests/Ikemen.Webm.Tests -- path/to/stock/video/ik_logo.webm");
    return 2;
}

byte[] logo = File.ReadAllBytes(args[0]);
Require(Hash(logo) == LogoHash, "The fixture must be the original Windows v1.0.0 logo movie.");

using var file = WebmVideoDecoder.Open(args[0]);
using var memory = WebmVideoDecoder.Open(logo);
Require(file.MissingSegmentBytes == 0 && memory.MissingSegmentBytes == 0, "The full logo is complete.");
using (var trailer = WebmVideoDecoder.Open(logo.AsMemory(0, logo.Length - 1)))
    Require(trailer.MissingSegmentBytes == 1 && trailer.ReadNextFrame() is not null,
        "Report a lost trailer byte but keep valid frames.");
using (var shortFile = WebmVideoDecoder.Open(logo.AsMemory(0, logo.Length / 2)))
    Require(shortFile.MissingSegmentBytes == logo.Length - logo.Length / 2,
        "The declared WebM segment is longer than the available bytes.");
long beforeFile = GC.GetAllocatedBytesForCurrentThread();
Require(Fingerprint(file.ReadNextFrame) == OracleHash, "File decoding differs from the original FFmpeg frames.");
long fileAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeFile;
Require(Fingerprint(memory.ReadNextFrame) == OracleHash, "Memory decoding differs from the original FFmpeg frames.");
memory.Dispose();
Expect<ObjectDisposedException>(() => memory.ReadNextFrame());
Expect<InvalidDataException>(() => WebmVideoDecoder.Open(ReadOnlyMemory<byte>.Empty).Dispose());

using var streaming = WebmVideoDecoder.Open(logo);
byte[]? firstBuffer = null, secondBuffer = null;
byte[]? previous = null;
long beforeStreaming = GC.GetAllocatedBytesForCurrentThread();
Require(Fingerprint(DecodeAhead) == OracleHash, "Streaming decoding differs from the original FFmpeg frames.");
long streamingAllocated = GC.GetAllocatedBytesForCurrentThread() - beforeStreaming;
Require(firstBuffer is not null && secondBuffer is not null && firstBuffer != secondBuffer,
    "The streamed lookahead must retain a second independent frame.");

Console.WriteLine("PASS all 240 original WebM frames match timestamps and RGBA from file, memory and two reusable buffers");
Console.WriteLine($"Managed decode allocations in bytes: per-frame {fileAllocated}, streamed {streamingAllocated}.");
return 0;

WebmVideoFrame? DecodeAhead()
{
    byte[]? before = firstBuffer;
    int lastFramePixel = previous?[3] ?? -1;
    var next = streaming.ReadNextFrame(ref firstBuffer);
    if (next is null) return null;
    Require(before is null || ReferenceEquals(before, next.Rgba), "A same-size frame replaced its reusable buffer.");
    Require((previous?[3] ?? -1) == lastFramePixel, "Lookahead decoding overwrote the preceding frame.");
    previous = next.Rgba;
    (firstBuffer, secondBuffer) = (secondBuffer, firstBuffer);
    return next;
}

static string Fingerprint(Func<WebmVideoFrame?> read)
{
    using var signature = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    int index = 0;
    while (read() is { } frame)
    {
        int nonopaque = 0;
        for (int pixel = 3; pixel < frame.Rgba.Length; pixel += 4)
            if (frame.Rgba[pixel] < 255) nonopaque++;
        string line = FormattableString.Invariant(
            $"{index++} {frame.PresentationTime.Ticks} {frame.Width} {frame.Height} {nonopaque} {Hash(frame.Rgba)}\n");
        signature.AppendData(Encoding.ASCII.GetBytes(line));
    }
    Require(index == 240 && read() is null, "The decoder must drain and finish after exactly 240 frames.");
    return Convert.ToHexString(signature.GetHashAndReset()).ToLowerInvariant();
}

static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

static void Expect<T>(Action action) where T : Exception
{
    try { action(); }
    catch (T) { return; }
    throw new InvalidDataException($"Expected {typeof(T).Name}.");
}

static void Require(bool condition, string message)
{
    if (!condition) throw new InvalidDataException(message);
}
