// Windows-only software media witness. Reads the installed decoder on stock clips.
// No display, audio output, capture, input device or other process is used.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Godot;

if (!OperatingSystem.IsWindows() || Environment.UserInteractive ||
    System.Diagnostics.Process.GetCurrentProcess().SessionId != 0 || args.Length != 3)
    throw new InvalidOperationException("This witness needs the private Windows worker.");
string root = Path.GetFullPath("..");
if (root != Environment.GetEnvironmentVariable("PI_JOB_ROOT") || Path.GetFileName(Environment.CurrentDirectory) != "driver")
    throw new InvalidOperationException("Wrong workspace.");
string inputs = Path.Combine(root, "inputs"), evidence = Path.Combine(root, "evidence");
const string logo = "8a876c6f7db2d3e1645a5f8d294473106e38412ffafc7d2f30dcbe8dfcb62296";
const string credits = "8a34adc4da04999923f1f04ad9504539dcb5e7f6128274226c1d9b30b87a25b2";
const string originalLogo = "6aa7d38338523b5d7ea5eab1be91e223f6c4304d371759aaeb4e20a351fc02e9";
static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
static string Identity(Type type) => Hash(File.ReadAllBytes(type.Assembly.Location));
static void Need(bool ok, string label)
{
    if (!ok) throw new InvalidDataException(label);
}
Need(Identity(typeof(StoryboardVideoLayer)) == args[0], "Core");
string engine = Identity(typeof(WebmVideoDecoder));
var loads = new List<object>();
var issues = new List<string>();

foreach (string clip in new[] { "ik_logo", "ik_credits" })
{
    int expected = clip == "ik_logo" ? 240 : 3100;
    byte[] data = File.ReadAllBytes(Path.Combine(args[1], "video", clip + ".webm"));
    Need(Hash(data) == (clip == "ik_logo" ? logo : credits), "Stock clip");
    // Both verified stock files have an eight-byte Segment size after the EBML
    // header. An unknown length is valid and must not become a truncation.
    byte[] unknown = (byte[])data.Clone();
    int segment = unknown.AsSpan().IndexOf(new byte[] { 0x18, 0x53, 0x80, 0x67 });
    Need(segment >= 0 && unknown[segment + 4] == 1, "Stock segment length width");
    Array.Fill(unknown, (byte)0xff, segment + 5, 7);
    using (var stream = WebmVideoDecoder.Open(unknown))
        Need(stream.MissingSegmentBytes is null && stream.ReadNextFrame() is not null, "Live segment");
    byte[] header = data[..Math.Min(256, data.Length)];
    Array.Fill(header, (byte)0, 0, 4);
    var variants = new Dictionary<string, byte[]>
    {
        ["empty"] = [], ["short"] = data[..8], ["bad-header"] = header,
        ["wrong-format"] = Encoding.ASCII.GetBytes("RIFF\x24\0\0\0WAVEfmt "),
        ["cut-body"] = data[..(data.Length / 2)], ["cut-tail"] = data[..(data.Length - 1)],
        ["whole"] = data
    };
    string packed = Path.Combine(inputs, clip + ".zip");
    using (var archive = ZipFile.Open(packed, ZipArchiveMode.Create))
        foreach (var (name, bytes) in variants)
        {
            using var entry = archive.CreateEntry("clips/" + name + ".webm", CompressionLevel.NoCompression).Open();
            entry.Write(bytes);
        }

    foreach (var (name, bytes) in variants)
    {
        string file = Path.Combine(inputs, clip + "-" + name + ".webm");
        using (var output = File.Open(file, FileMode.CreateNew, FileAccess.Write)) output.Write(bytes);
        var layer = new StoryboardVideoLayer(inputs, clip + ".zip/clips/" + name + ".webm", default, 0,
            StoryboardVideoScale.Native, false);
        byte[] member = layer.ReadMedia();
        Need(member.AsSpan().SequenceEqual(bytes), "Archive bytes");
        var loose = Capture(() => WebmVideoDecoder.Open(file), expected);
        Exclusive(file);
        var zipped = Capture(() => WebmVideoDecoder.Open(member), expected);
        Exclusive(packed);
        if (loose != zipped) issues.Add(clip + " " + name + ": file and archive disagree");
        bool ok = name switch
        {
            "whole" => loose.Missing == 0 && loose.End == "complete" && loose.Frames == expected && loose.PtsErrors == 0 &&
                       (clip != "ik_logo" || loose.Signature == originalLogo),
            "cut-body" => loose.Missing == data.Length - bytes.Length && loose.End == "short-eof",
            // A missing trailer can leave every packet intact. Classify that separately.
            "cut-tail" => loose.Missing == 1 && loose.End == "content-complete-trailer-short" &&
                          loose.Frames == expected && loose.PtsErrors == 0,
            _ => loose.Frames == 0 && loose.End is "open-rejected" or "decode-rejected"
        };
        if (!ok) issues.Add(clip + " " + name + ": " + loose.End);
        loads.Add(new { clip, name, size = bytes.Length, sha = Hash(bytes), loose, zipped, ok });
    }

    var missing = new StoryboardVideoLayer(inputs, clip + ".zip/clips/missing.webm", default, 0,
        StoryboardVideoScale.Native, false);
    try { missing.ReadMedia(); throw new InvalidDataException("Missing member accepted"); }
    catch (FileNotFoundException) { }
    Exclusive(packed);
}

using (var file = File.Open(Path.Combine(evidence, "summary.json"), FileMode.CreateNew, FileAccess.Write))
    JsonSerializer.Serialize(file, new
    {
        core = args[0], engine, rows = loads, issues, missingRejected = 2,
        verdict = issues.Count == 0 ? "webm-inspected" : "webm-difference", release_eligible = false
    }, new JsonSerializerOptions { WriteIndented = true });
return issues.Count == 0 ? 0 : 1;

static void Exclusive(string path)
{
    using var reopened = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
}

static Result Capture(Func<WebmVideoDecoder> create, int limit)
{
    using var signature = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
    WebmVideoDecoder? decoder = null;
    byte[]? buffer = null;
    int frames = 0, ptsErrors = 0;
    long? last = null;
    long? missing = null;
    string end;
    string? error = null;
    try
    {
        decoder = create();
        missing = decoder.MissingSegmentBytes;
        while (decoder.ReadNextFrame(ref buffer) is { } frame)
        {
            if (frames >= limit) throw new InvalidOperationException("Extra output after stock frame count");
            long pts = frame.PresentationTime.Ticks;
            if (pts != (frames * 1000L + 30) / 60 * TimeSpan.TicksPerMillisecond ||
                frame.Duration.Ticks != 16 * TimeSpan.TicksPerMillisecond) ptsErrors++;
            last = pts;
            int nonopaque = 0;
            for (int i = 3; i < frame.Rgba.Length; i += 4) if (frame.Rgba[i] < 255) nonopaque++;
            string line = FormattableString.Invariant(
                $"{frames} {pts} {frame.Width} {frame.Height} {nonopaque} {Hash(frame.Rgba)}\n");
            signature.AppendData(Encoding.ASCII.GetBytes(line));
            frames++;
        }
        Need(decoder.ReadNextFrame() is null, "EOF not stable");
        end = frames < limit ? "short-eof" : missing > 0 ? "content-complete-trailer-short" : "complete";
    }
    catch (Exception ex) when (ex is InvalidDataException or NotSupportedException)
    {
        end = decoder is null ? "open-rejected" : "decode-rejected";
        error = ex.GetType().Name + ": " + ex.Message;
    }
    finally
    {
        if (decoder != null)
        {
            decoder.Dispose();
            decoder.Dispose();
            try { decoder.ReadNextFrame(); throw new InvalidOperationException("Disposed decoder accepted a read"); }
            catch (ObjectDisposedException) { }
        }
    }
    return new(frames, last, ptsErrors, missing, end, error, Convert.ToHexString(signature.GetHashAndReset()).ToLowerInvariant());
}

sealed record Result(int Frames, long? Last, int PtsErrors, long? Missing, string End, string? Error, string Signature);
