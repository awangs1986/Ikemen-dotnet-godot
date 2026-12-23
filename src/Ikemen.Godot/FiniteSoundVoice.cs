using System;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;
using Godot;
using Ikemen.Core.Audio;

namespace Ikemen.Godot;

/// <summary>Provides one decoded clip to the native sample cursor, independent of its repeat count.</summary>
internal sealed class FiniteSoundVoice(SoundEntry entry) : IDisposable
{
    private readonly byte[] pcm = Decode(entry);
    private AudioStream? stream;

    internal AudioStream Open(int sample, int remainingWraps, SoundLoopRegion region)
    {
        var playback = GodotNativeMusic.OpenPcm(pcm, entry.SampleRate, sample, region.Start, region.End, remainingWraps);
        stream?.Dispose();
        stream = playback;
        return playback;
    }

    internal static byte[] Decode(SoundEntry entry)
    {
        int sampleSize = entry.BitsPerSample / 8;
        int frameSize = entry.PcmFrameBytes;
        var input = entry.PcmData.Span;
        if (frameSize <= 0 || frameSize < Math.Min(entry.Channels, 2) * sampleSize ||
            input.Length != checked(entry.Samples * frameSize))
            throw new InvalidDataException("The SND entry's PCM data does not match its frame count.");

        var bytes = new byte[checked(entry.Samples * 2 * sizeof(float))];
        var output = MemoryMarshal.Cast<byte, float>(bytes.AsSpan());
        for (int frame = 0; frame < entry.Samples; frame++)
        {
            var source = input[(frame * frameSize)..];
            float left = DecodeSample(source, sampleSize);
            output[frame * 2] = left;
            output[frame * 2 + 1] = entry.Channels == 1 ? left : DecodeSample(source[sampleSize..], sampleSize);
        }
        return bytes;
    }

    private static float DecodeSample(ReadOnlySpan<byte> sample, int size) => size switch
    {
        1 => (sample[0] - 128) / 128f,
        2 => BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768f,
        3 => (sample[0] << 8 | sample[1] << 16 | sample[2] << 24) / 2147483648f,
        4 => BinaryPrimitives.ReadInt32LittleEndian(sample) / 2147483648f,
        _ => throw new InvalidDataException("The SND entry uses an unsupported PCM sample width."),
    };

    public void Dispose() => stream?.Dispose();
}
