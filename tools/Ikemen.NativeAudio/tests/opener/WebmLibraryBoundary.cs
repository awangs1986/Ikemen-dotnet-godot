using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Godot;

if (!OperatingSystem.IsWindows() || Environment.UserInteractive || Process.GetCurrentProcess().SessionId != 0 ||
    args.Length != 4 || args[0] is not ("present" or "absent"))
    throw new InvalidOperationException("Expected one Windows Session 0 media probe.");

string root = Environment.GetEnvironmentVariable("PI_JOB_ROOT") ?? throw new InvalidOperationException("Missing worker root.");
string file = VerifyJobPath(args[1]);
string archive = VerifyJobPath(args[2]);
string report = VerifyJobPath(args[3]);
bool missing = args[0] == "absent";
bool localLibrary = File.Exists(Path.Combine(AppContext.BaseDirectory, "lib", "avformat-61.dll"));
bool otherLibrary = File.Exists(Path.Combine(Path.GetDirectoryName(Environment.ProcessPath)!, "lib", "avformat-61.dll"));
if (missing == localLibrary || otherLibrary)
    throw new InvalidOperationException("Unexpected library inventory.");

string hash = Digest(file);
var rows = new List<Observation>();
var layer = new StoryboardVideoLayer(Path.GetDirectoryName(archive)!, Path.GetFileName(archive) + "/clip.webm",
    default, 0, StoryboardVideoScale.Native, false);
byte[] member = layer.ReadMedia();
if (hash != Convert.ToHexString(SHA256.HashData(member)).ToLowerInvariant())
    throw new InvalidDataException("ZIP media differs from the loose file.");
Exclusive(archive);

rows.Add(Check("loose", () => WebmVideoDecoder.Open(file), file));
rows.Add(Check("zip", () => WebmVideoDecoder.Open(member), archive));

using var output = File.Open(report, FileMode.CreateNew, FileAccess.Write, FileShare.Read);
JsonSerializer.Serialize(output, new
{
    status = args[0], asset = hash, archive = Digest(archive), library = localLibrary,
    engine = Digest(typeof(WebmVideoDecoder).Assembly.Location), rows
}, new JsonSerializerOptions { WriteIndented = true });
return 0;

Observation Check(string origin, Func<WebmVideoDecoder> open, string ownedFile)
{
    Exclusive(ownedFile);
    try
    {
        using var decoder = open();
        if (missing) throw new InvalidOperationException("Decoder opened with no FFmpeg libraries.");
        WebmVideoFrame frame = decoder.ReadNextFrame() ?? throw new InvalidOperationException("Missing first decoded frame.");
        bool fileInUse = IsHeld(ownedFile);
        if (fileInUse != (origin == "loose")) throw new InvalidOperationException("Incorrect file ownership.");
        decoder.Dispose();
        decoder.Dispose();
        Exclusive(ownedFile);
        try { decoder.ReadNextFrame(); }
        catch (ObjectDisposedException)
        {
            return new(origin, "decoded", frame.Width, frame.Height, frame.PresentationTime.Ticks, fileInUse, true);
        }
        throw new InvalidOperationException("A released decoder accepted a read.");
    }
    catch (DllNotFoundException error) when (missing && error.Message.StartsWith("FFmpeg 7.1 was not found", StringComparison.Ordinal))
    {
        Exclusive(ownedFile);
        return new(origin, error.Message, null, null, null, false, true);
    }
}

string VerifyJobPath(string path)
{
    string relative = Path.GetRelativePath(root, Path.GetFullPath(path));
    if (Path.IsPathRooted(relative) || relative == ".." || relative.StartsWith("..\\", StringComparison.Ordinal))
        throw new InvalidOperationException("Media path escaped the Windows worker root.");
    return path;
}

static string Digest(string path)
{
    using var stream = File.OpenRead(path);
    return Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
}

static bool IsHeld(string path)
{
    try { Exclusive(path); return false; }
    catch (IOException error) when ((error.HResult & 0xffff) == 32) { return true; }
}

static void Exclusive(string path)
{
    using var source = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None);
}

sealed record Observation(string Origin, string Result, int? Width, int? Height, long? PresentationTicks,
    bool FileHeld, bool Released);
