using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core.Audio;

/// <summary>Read SND members in place. Never extract or run anything in the release archive.</summary>
internal static class SoundBankIndex
{
    public static void Write(string archive)
    {
        using var zip = ZipFile.OpenRead(archive);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long remaining = 128 * 1024 * 1024;
        using var json = new Utf8JsonWriter(Console.OpenStandardOutput());
        json.WriteStartObject();
        foreach (var member in zip.Entries.Where(e => e.FullName.EndsWith(".snd", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(e => e.FullName, StringComparer.Ordinal))
        {
            if (!names.Add(member.FullName) || member.Length > remaining)
                throw new InvalidDataException($"Ambiguous or oversized sound bank: {member.FullName}");
            remaining -= member.Length;
            byte[] data = new byte[(int)member.Length];
            using (var source = member.Open())
            {
                source.ReadExactly(data);
                if (source.ReadByte() != -1) throw new InvalidDataException($"Invalid size: {member.FullName}");
            }
            var bank = SoundBank.Read(member.FullName, data);
            json.WritePropertyName(member.FullName);
            JsonSerializer.Serialize(json, new
            {
                sha256 = Digest(data),
                warnings = bank.Warnings,
                cues = bank.Entries.OrderBy(e => e.Group).ThenBy(e => e.Number).Select(e =>
                {
                    var read = bank.Get(e.Group, e.Number)
                        ?? throw new InvalidDataException($"Missing cue {e.Group},{e.Number} in {member.FullName}");
                    return new
                    {
                        group = read.Group, number = read.Number, bits = read.BitsPerSample, rate = read.SampleRate,
                        channels = read.Channels, samples = read.Samples,
                        wave_sha256 = Digest(read.Wave.Span), pcm_sha256 = Digest(read.PcmData.Span)
                    };
                })
            });
        }
        json.WriteEndObject();
    }

    private static string Digest(ReadOnlySpan<byte> data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
}
