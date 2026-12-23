using Ikemen.Core.Audio;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

// The Windows runner pins the reference bank inventory, stock and two managed
// assemblies before loading this driver. No audio server or voice is created.
static string Digest(ReadOnlySpan<byte> bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
string root = Path.GetFullPath(args[0]);
string output = Path.GetFullPath(args[1]);
string assemblyDir = Path.GetDirectoryName(typeof(SoundBank).Assembly.Location)!;
Assembly.LoadFrom(Path.Combine(assemblyDir, "GodotSharp.dll"));
var host = Assembly.LoadFrom(Path.Combine(assemblyDir, "Ikemen.Godot.dll"));
if (args[2] != Digest(File.ReadAllBytes(typeof(SoundBank).Assembly.Location)) ||
    args[3] != Digest(File.ReadAllBytes(host.Location)) || File.Exists(output))
    throw new InvalidDataException("Assembly or output mismatch.");
const BindingFlags helper = BindingFlags.Static | BindingFlags.NonPublic;
var decode = host.GetType("Ikemen.Godot.FiniteSoundVoice", throwOnError: true)!
    .GetMethod("Decode", helper)!.CreateDelegate<Func<SoundEntry, byte[]>>();
var select = typeof(SoundBank).GetMethod("ReadSelectionWave", helper)!
    .CreateDelegate<Func<string, ReadOnlyMemory<byte>, int, int, uint, SoundEntry?>>();

var pins = JsonSerializer.Deserialize<SortedDictionary<string, string>>(
    File.ReadAllBytes(Path.Combine(root, "banks.json")))!;
using var archive = ZipFile.OpenRead(Path.Combine(root, "banks.zip"));
if (pins.Count != 88 || archive.Entries.Count != pins.Count)
    throw new InvalidDataException("Incomplete source.");
var records = new List<object>();
foreach (var (name, expected) in pins)
{
    if (name.Contains("..") || name.Contains(':') || name.Contains('\\') || Path.IsPathRooted(name))
        throw new InvalidDataException("Non-local SND name.");
    foreach (bool packed in new[] { false, true })
    {
        string source = packed ? "banks.zip/" + name : name;
        byte[] bytes;
        if (packed)
        {
            using var input = archive.GetEntry(name)!.Open();
            using var stream = new MemoryStream();
            input.CopyTo(stream);
            bytes = stream.ToArray();
        }
        else bytes = File.ReadAllBytes(Path.Combine(root, "banks", name));
        if (Digest(bytes) != expected) throw new InvalidDataException(source);
        var selection = new Dictionary<string, string>();
        var cues = new List<object>();
        var disabled = new List<int[]>();
        var warnings = new List<string>();
        string failure = "";
        SoundBank? bank = null;
        try { bank = SoundBank.Read(source, bytes); }
        catch (InvalidDataException e) { failure = e.Message; }
        if (bank is not null)
        {
            warnings.AddRange(bank.Warnings);
            if (bank.IsDisabled(7, 3))
            {
                if (bank.Get(7, 3) is not null) throw new InvalidDataException("Disabled cue returned audio.");
                disabled.Add([7, 3]);
            }
            foreach (var cue in bank.Entries.OrderBy(e => e.Group).ThenBy(e => e.Number))
            {
                if (!ReferenceEquals(cue, bank.Get(cue.Group, cue.Number)))
                    throw new InvalidDataException("Ambiguous sound identity.");
                var pcm = decode(cue);
                if (pcm.Length % 8 != 0) throw new InvalidDataException("Partial output frame.");
                var playable = SoundBank.ReadWave(cue.PlaybackWave);
                if (playable.Channels > 2 || !decode(playable).AsSpan().SequenceEqual(pcm))
                    throw new InvalidDataException("Finite and prepared PCM disagree for " + source);
                if (pcm.Length / 8 != cue.Samples || cue.Samples > cue.DeclaredSamples)
                    throw new InvalidDataException("Decoded and reported frame counts disagree for " + source);
                cues.Add(new { cue.Group, cue.Number, Count = cue.DeclaredSamples, Read = pcm.Length / 8,
                    cue.Channels, Bits = cue.BitsPerSample, Rate = cue.SampleRate,
                    Wave = Digest(cue.Wave.Span), Samples = Digest(pcm), Trouble = "" });
            }
            if (name.StartsWith("test/", StringComparison.Ordinal))
            {
                for (uint limit = 1; limit <= 3; limit++)
                {
                    string value;
                    try
                    {
                        var selected = select(source, bytes, 7, 3, limit);
                        value = selected is null ? "absent" : Digest(selected.Wave.Span);
                    }
                    catch (InvalidDataException) { value = "rejected"; }
                    selection[limit.ToString()] = value;
                }
            }
        }
        records.Add(new { Path = source, Digest = expected, Failure = failure, Cues = cues,
                          Warnings = warnings, Selection = selection, Disabled = disabled });
    }
}
using var destination = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
JsonSerializer.Serialize(destination, records);
