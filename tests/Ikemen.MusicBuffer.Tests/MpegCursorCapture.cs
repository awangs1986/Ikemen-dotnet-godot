using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Godot;

// Invoke the deployed cursor methods without a sound card, new test hooks, or a duplicate loop manager.
internal static class MpegCursorCapture
{
    private const BindingFlags Member = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Type Codec = typeof(GodotDesktopMusic).Assembly
        .GetType("Ikemen.Godot.CompressedMusicCursor", throwOnError: true)!;
    private static readonly Type Cursor = Codec.BaseType!;
    private static readonly MethodInfo Open = Codec.GetMethod("Open", BindingFlags.Static | BindingFlags.NonPublic)!;
    private static readonly PropertyInfo WriteHead = Cursor.GetProperty("WriteHead", Member)!;
    private static readonly MethodInfo Readback = Cursor.GetMethod("Readback", Member)!;
    private static readonly PropertyInfo Waiting = Codec.GetProperty("WaitingForBuffer", Member)!;
    private static readonly FieldInfo Buffer = Codec.GetField("buffer", Member)!;
    private delegate int Pull<T>(Span<float> left, Span<float> right, out T start);

    internal static void Run(string mp3, string destination)
    {
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException("PCM exporter is little-endian");
        if (Directory.Exists(destination) || File.Exists(destination)) throw new IOException("Output already exists");
        Directory.CreateDirectory(destination);
        var method = typeof(MpegCursorCapture).GetMethod(nameof(Capture), BindingFlags.NonPublic | BindingFlags.Static)!;
        method.MakeGenericMethod(WriteHead.PropertyType).Invoke(null, [File.ReadAllBytes(mp3), destination]);
    }

    private static void Capture<T>(byte[] source, string output)
    {
        int[] positions = [0, 8063, 8064, 8065, 8447, 8448, 8449, 9215, 9216, 9217, 9599, 9600, 9601,
            10367, 10368, 10369, 10751, 10752, 10753, 11519, 11520, 11521, 13824, 18000, 23552, 27777];
        var receipts = new List<object>();
        var sha = Convert.ToHexString(SHA256.HashData(source)).ToLowerInvariant();

        foreach (bool cache in new[] { false, true })
        foreach (int at in positions)
        {
            var track = new BackgroundMusicTrack("input.mp3", null, 100, 1, 0, 0, at, 1f, 2);
            // PrepareMpeg edits tags in its private copy. Give each open the same unmodified input.
            using var reader = (IDisposable)Open.Invoke(null, [source.ToArray(), ".mp3", track, cache])!;
            if (cache && !SpinWait.SpinUntil(() => !(bool)Waiting.GetValue(reader)!, TimeSpan.FromSeconds(12)))
                throw new TimeoutException("No completed decoder cache");
            var pull = Cursor.GetMethod("Read", Member)!.CreateDelegate<Pull<T>>(reader);
            var left = new float[4800];
            var right = new float[4800];
            int size = pull(left, right, out var point);
            var first = (Ikemen.Core.Combat.CombatMusicReadback)Readback.Invoke(reader, [point])!;
            var last = (Ikemen.Core.Combat.CombatMusicReadback)Readback.Invoke(reader, [WriteHead.GetValue(reader)])!;
            if (size != left.Length || first.Position != at || last.Position != at + size ||
                first.Length != last.Length || last.RemainingWraps != 1 || (Buffer.GetValue(reader) is not null) != cache)
                throw new InvalidDataException($"Unexpected cache or cursor at {at} ({size} samples)");
            byte[] bytes = new byte[size * 8];
            for (int i = 0; i < size; i++)
            {
                if (!float.IsFinite(left[i]) || !float.IsFinite(right[i]))
                    throw new InvalidDataException("Non-finite PCM output");
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 8), left[i]);
                BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * 8 + 4), right[i]);
            }
            string file = $"{(cache ? "cached" : "direct")}-{at}.f32";
            File.WriteAllBytes(Path.Combine(output, file), bytes);
            receipts.Add(new { file, first.Position, end = last.Position, first.Length, cache,
                sha256 = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() });
        }
        File.WriteAllText(Path.Combine(output, "capture.json"), JsonSerializer.Serialize(new
        {
            sha256 = sha, stereoFrames = 4800, receipts,
            dll = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Codec.Assembly.Location))).ToLowerInvariant()
        }, new JsonSerializerOptions { WriteIndented = true }) + "\n");
        Console.WriteLine($"CAPTURE {sha}: {positions.Length} positions × direct/cache; nominal cursor only, PCM comparison required");
    }
}
