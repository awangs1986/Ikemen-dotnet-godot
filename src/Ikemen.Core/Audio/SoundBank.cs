// Ikemen GO v1.0.0 sound.go LoadSndFiltered, readSound and Snd.Get.
// Header errors leave a key free. A disabled decoder still owns its key.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;

namespace Ikemen.Core.Audio;

public sealed record SoundEntry(int Group, int Number, int SampleRate, int Samples, int Channels, int BitsPerSample,
    ReadOnlyMemory<byte> Wave)
{
    /// <summary>PCM WAVE with the classic format header and chunk padding required for playback.</summary>
    public ReadOnlyMemory<byte> PlaybackWave => BasicPcmWave.IsEmpty ? Wave : BasicPcmWave;
    /// <summary>The file's interleaved little-endian PCM samples without the WAVE header.</summary>
    public ReadOnlyMemory<byte> PcmData { get; internal init; }
    /// <summary>Distance in bytes between source frames, including unused channels.</summary>
    public int PcmFrameBytes { get; internal init; } = Channels * (BitsPerSample / 8);
    /// <summary>Source Len() for SoundVar. Samples counts complete, playable frames.</summary>
    public int DeclaredSamples { get; internal init; } = Samples;
    internal bool RecoveredLayout { get; init; }
    internal ReadOnlyMemory<byte> BasicPcmWave { get; init; }
}

public sealed class SoundBank
{
    private static readonly Guid PcmSubFormat = new("00000001-0000-0010-8000-00aa00389b71");
    private readonly Dictionary<(int, int), SoundEntry> sounds = new();
    private readonly HashSet<(int, int)> disabled = new();
    private readonly List<string> warnings = new();
    public IEnumerable<SoundEntry> Entries => sounds.Values;
    public IReadOnlyList<string> Warnings => warnings;
    public SoundEntry? Get(int group, int number) => sounds.GetValueOrDefault((group, number));
    /// <summary>True if the key was reserved but the decoder could not read a complete channel pair.</summary>
    public bool IsDisabled(int group, int number) => disabled.Contains((group, number));

    public static SoundBank Load(string path) => Read(path, File.ReadAllBytes(path));

    // waveNew scans headers up to the first matching key, unlike LoadSnd's complete-bank pass.
    // A corrupt matching entry is fatal here; a later duplicate must not silently replace it.
    internal static SoundEntry? ReadSelectionWave(string source, ReadOnlyMemory<byte> bytes,
        int group, int number, uint max)
    {
        if (max == 0) return Read(source, bytes).Get(group, number);
        var data = bytes.Span;
        if (data.Length < 24 || !data[..12].SequenceEqual("ElecbyteSnd\0"u8))
            throw new InvalidDataException($"{source}: invalid SND header.");
        uint count = Math.Min(max, BinaryPrimitives.ReadUInt32LittleEndian(data[16..]));
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
        var visited = new HashSet<uint>();
        for (uint i = 0; i < count; ++i)
        {
            if (offset < 24 || offset > data.Length - 16 || !visited.Add(offset))
                throw new InvalidDataException($"{source}: invalid SND offset at entry {i}.");
            var item = data[(int)offset..];
            offset = BinaryPrimitives.ReadUInt32LittleEndian(item);
            if (BinaryPrimitives.ReadInt32LittleEndian(item[8..]) != group ||
                BinaryPrimitives.ReadInt32LittleEndian(item[12..]) != number) continue;
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(item[4..]);
            if (length < 128 || length > item.Length - 16)
                throw new InvalidDataException($"{source}: invalid WAVE length at entry {i}.");
            // Do not retain one entire character SND for each small cursor cue.
            return ParseWave(group, number, item.Slice(16, (int)length).ToArray(), embedded: true);
        }
        return null;
    }

    /// <summary>Reads a standalone PCM WAVE with the same decoder used for embedded sounds.</summary>
    public static SoundEntry ReadWave(ReadOnlyMemory<byte> wave) =>
        ParseWave(0, 0, wave) ?? throw new InvalidDataException("Incomplete PCM frame.");

    /// <summary>Reads a standalone PCM WAVE preserving declared data length even when truncated, matching beep/wav.</summary>
    public static SoundEntry ReadMusicWave(ReadOnlyMemory<byte> wave) => ParseMusicWave(wave);

    /// <summary>Returns true if the buffer is a valid PCM WAVE header whose data chunk ends before its declared size.</summary>
    public static bool TryReadTruncatedMusicWave(ReadOnlyMemory<byte> wave, out SoundEntry? entry)
    {
        try
        {
            var parsed = ParseMusicWave(wave);
            if (parsed.DeclaredSamples > parsed.Samples)
            {
                entry = parsed;
                return true;
            }
        }
        catch (InvalidDataException) { }
        entry = null;
        return false;
    }

    /// <summary>Recognizes integer PCM32 before a host WAV loader can silently convert it.</summary>
    public static bool Is32BitPcmWave(ReadOnlySpan<byte> data)
    {
        // Only inspect a bounded fmt chunk. Leave unrecognized headers and IEEE float to the host.
        if (!IsWave(data)) return false;
        uint declared = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        if (declared < 4 || declared > data.Length - 8) return false;
        int end = (int)declared + 8;
        for (int offset = 12; offset <= end - 8;)
        {
            var chunk = data[offset..end];
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (length > chunk.Length - 8 || chunk[..4].SequenceEqual("data"u8)) return false;
            if (chunk[..4].SequenceEqual("fmt "u8))
                return IsPcmFormat(chunk.Slice(8, (int)length), out _) &&
                    BinaryPrimitives.ReadUInt16LittleEndian(chunk[22..]) == 32;
            int next = offset + 8 + (int)length;
            if (next == end) break;
            offset = next + (int)(length & 1);
        }
        return false;
    }

    public static SoundBank Read(string source, ReadOnlyMemory<byte> bytes)
    {
        var bank = new SoundBank();
        var data = bytes.Span;
        if (data.Length < 24 || !data[..12].SequenceEqual("ElecbyteSnd\0"u8))
            throw new InvalidDataException($"{source}: invalid SND header.");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(data[16..]);
        uint offset = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
        var visited = new HashSet<uint>();
        for (uint i = 0; i < count; i++)
        {
            if (offset < 24 || offset > data.Length - 16 || !visited.Add(offset))
                throw new InvalidDataException($"{source}: invalid SND header offset {offset} at entry {i}.");
            int start = (int)offset;
            var header = data[start..];
            offset = BinaryPrimitives.ReadUInt32LittleEndian(header);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header[4..]);
            int group = BinaryPrimitives.ReadInt32LittleEndian(header[8..]);
            int number = BinaryPrimitives.ReadInt32LittleEndian(header[12..]);
            if (group < 0 || number < 0) continue;
            if (bank.sounds.ContainsKey((group, number)) || bank.IsDisabled(group, number))
            {
                bank.warnings.Add($"{source}: duplicate sound {group},{number} at entry {i}.");
                continue;
            }
            try
            {
                if (length > data.Length - start - 16 || length < 128)
                    throw new InvalidDataException("Invalid embedded WAVE length.");
                var entry = ParseWave(group, number, bytes.Slice(start + 16, (int)length), embedded: true);
                if (entry is null)
                {
                    bank.disabled.Add((group, number));
                    bank.warnings.Add($"{source}: sound {group},{number} at entry {i}: disabled incomplete PCM frame.");
                    continue;
                }
                if (entry.RecoveredLayout)
                    bank.warnings.Add($"{source}: sound {group},{number} at entry {i}: irregular PCM layout, " +
                        $"using {entry.Samples} complete frames at {entry.PcmFrameBytes} bytes per frame.");
                bank.sounds.Add((group, number), entry);
            }
            catch (InvalidDataException error)
            {
                bank.warnings.Add($"{source}: sound {group},{number} at entry {i}: {error.Message}");
            }
        }
        return bank;
    }

    private static bool IsWave(ReadOnlySpan<byte> data) =>
        data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data.Slice(8, 4).SequenceEqual("WAVE"u8);

    private static bool IsPcmFormat(ReadOnlySpan<byte> format, out bool extensible)
    {
        extensible = false;
        if (format.Length < 16) return false;
        ushort tag = BinaryPrimitives.ReadUInt16LittleEndian(format);
        extensible = tag == 0xfffe && format.Length >= 40 && new Guid(format.Slice(24, 16)) == PcmSubFormat;
        return tag == 1 || extensible;
    }

    private static SoundEntry? ParseWave(int group, int number, ReadOnlyMemory<byte> wave, bool embedded = false)
    {
        var data = wave.Span;
        if (!IsWave(data))
            throw new InvalidDataException("Invalid RIFF/WAVE header.");
        int channels = 0, bits = 0, rate = 0, alignment = 0, pcmOffset = 0, pcmBytes = -1;
        uint declared = BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        if (declared < 4 || declared > int.MaxValue - 8 || !embedded && declared > data.Length - 8)
            throw new InvalidDataException("Invalid RIFF length.");
        int end = Math.Min((int)declared + 8, data.Length);
        int declaredBytes = 0;
        (int Offset, int Next)? extensibleFormat = null;
        bool padLastChunk = false;
        for (int offset = 12; offset <= end - 8;)
        {
            var chunk = data[offset..];
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            bool audio = chunk[..4].SequenceEqual("data"u8);
            if (audio && length <= int.MaxValue) declaredBytes = (int)length;
            if (length > end - offset - 8)
            {
                // Only the final data chunk in an already bounded SND subfile can be
                // short. Never read a byte of the next entry or extend an allocation
                // according to a length supplied in a truncated header.
                if (!embedded || !audio || length != declared - offset)
                    throw new InvalidDataException("Truncated WAVE chunk.");
                length = (uint)(end - offset - 8);
            }
            int next = offset + 8 + (int)length;
            if (next < end) next += (int)(length & 1);
            else padLastChunk = (length & 1) != 0;
            if (chunk[..4].SequenceEqual("fmt "u8))
            {
                if (!IsPcmFormat(chunk.Slice(8, (int)length), out bool extensiblePcm))
                    throw new InvalidDataException("Expected a PCM WAVE format chunk.");
                extensibleFormat = extensiblePcm ? (offset, next) : null;
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[10..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(chunk[12..]);
                alignment = BinaryPrimitives.ReadUInt16LittleEndian(chunk[20..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[22..]);
            }
            else if (audio)
            {
                pcmOffset = offset + 8;
                pcmBytes = (int)length;
            }
            offset = next;
        }
        if (channels is < 1 or > short.MaxValue || (!embedded && channels > 2) || bits is not (8 or 16 or 24) ||
            rate <= 0 || alignment <= 0 || pcmBytes <= 0)
            throw new InvalidDataException(bits == 32
                ? "Unsupported 32-bit integer PCM WAVE." : "Unsupported or incomplete PCM data.");
        var recovered = alignment != channels * (bits / 8) || pcmBytes % alignment != 0 ||
            pcmBytes != declaredBytes || declared > data.Length - 8;
        if (recovered && !embedded)
            throw new InvalidDataException("Unsupported or incomplete PCM data.");
        // beep/wav advances by BlockAlign. readSound disables a key if even the
        // first pair does not fit, whereas a failed WAV open leaves it unclaimed.
        int outputChannels = Math.Min(2, channels);
        if (alignment < outputChannels * (bits / 8) || pcmBytes < alignment) return null;
        pcmBytes -= pcmBytes % alignment;
        var pcm = wave.Slice(pcmOffset, pcmBytes);
        return new SoundEntry(group, number, rate, pcmBytes / alignment, channels, bits, wave)
        {
            PcmData = pcm,
            PcmFrameBytes = alignment,
            DeclaredSamples = declaredBytes / alignment,
            RecoveredLayout = recovered,
            BasicPcmWave = channels > 2 || recovered ? PackedPlaybackWave(pcm.Span, alignment, outputChannels, rate, bits)
                : extensibleFormat is not null || padLastChunk
                    ? CreatePlaybackWave(data[..end], declared, extensibleFormat, padLastChunk)
                    : default
        };
    }

    // Upstream beep/v2/wav/decode.go stops scanning at "data", never validates RIFF FileSize
    // against buffer length, reports Len() = DataSize / BlockAlign, and reads available complete
    // frames until EOF so StreamLooper stops without wrapping when declared > readable.
    private static SoundEntry ParseMusicWave(ReadOnlyMemory<byte> wave)
    {
        var data = wave.Span;
        if (!IsWave(data))
            throw new InvalidDataException("Invalid RIFF/WAVE header.");
        int channels = 0, bits = 0, rate = 0, alignment = 0, pcmOffset = 0, declaredBytes = -1;
        bool hasFmt = false;
        for (int offset = 12; offset <= data.Length - 8;)
        {
            var chunk = data[offset..];
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
            if (chunk[..4].SequenceEqual("data"u8))
            {
                if (length > int.MaxValue)
                    throw new InvalidDataException("Invalid WAVE data chunk size.");
                pcmOffset = offset + 8;
                declaredBytes = (int)length;
                break;
            }
            if (length > data.Length - offset - 8)
                throw new InvalidDataException("Truncated WAVE chunk.");
            int next = offset + 8 + (int)length + (int)(length & 1);
            if (chunk[..4].SequenceEqual("fmt "u8))
            {
                if (!IsPcmFormat(chunk.Slice(8, (int)length), out _))
                    throw new InvalidDataException("Expected a PCM WAVE format chunk.");
                hasFmt = true;
                channels = BinaryPrimitives.ReadUInt16LittleEndian(chunk[10..]);
                rate = BinaryPrimitives.ReadInt32LittleEndian(chunk[12..]);
                alignment = BinaryPrimitives.ReadUInt16LittleEndian(chunk[20..]);
                bits = BinaryPrimitives.ReadUInt16LittleEndian(chunk[22..]);
            }
            offset = next;
        }
        if (!hasFmt || declaredBytes < 0 || channels is < 1 or > short.MaxValue ||
            bits is not (8 or 16 or 24) || rate <= 0 || alignment <= 0)
            throw new InvalidDataException(bits == 32
                ? "Unsupported 32-bit integer PCM WAVE." : "Unsupported or incomplete PCM data.");
        if (alignment < Math.Min(2, channels) * (bits / 8))
            throw new InvalidDataException("Incomplete PCM frame alignment.");
        int available = Math.Clamp(data.Length - pcmOffset, 0, declaredBytes);
        int pcmBytes = available - (available % alignment);
        var pcm = wave.Slice(pcmOffset, pcmBytes);
        return new SoundEntry(0, 0, rate, pcmBytes / alignment, channels, bits, wave)
        {
            PcmData = pcm,
            PcmFrameBytes = alignment,
            DeclaredSamples = declaredBytes / alignment,
        };
    }

    // beep/wav reads only the first two samples but advances by the full interleaved frame.
    // Preserve Wave, PcmData and Channels for source queries and finite voices. Godot needs a
    // packed frames for its one-shot path. Ignore all channels after the first pair.
    private static byte[] PackedPlaybackWave(ReadOnlySpan<byte> pcm, int stride, int channels, int rate, int bits)
    {
        int packed = channels * (bits / 8);
        long bytesPerSecond = (long)rate * packed;
        if (bytesPerSecond > uint.MaxValue) throw new InvalidDataException("Invalid PCM byte rate.");
        int size = checked(pcm.Length / stride * packed);
        var wave = new byte[checked(44 + size + (size & 1))];
        "RIFF"u8.CopyTo(wave);
        BinaryPrimitives.WriteUInt32LittleEndian(wave.AsSpan(4), (uint)wave.Length - 8);
        "WAVEfmt "u8.CopyTo(wave.AsSpan(8));
        BinaryPrimitives.WriteUInt32LittleEndian(wave.AsSpan(16), 16);
        BinaryPrimitives.WriteUInt16LittleEndian(wave.AsSpan(20), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(wave.AsSpan(22), (ushort)channels);
        BinaryPrimitives.WriteInt32LittleEndian(wave.AsSpan(24), rate);
        BinaryPrimitives.WriteUInt32LittleEndian(wave.AsSpan(28), (uint)bytesPerSecond);
        BinaryPrimitives.WriteUInt16LittleEndian(wave.AsSpan(32), (ushort)packed);
        BinaryPrimitives.WriteUInt16LittleEndian(wave.AsSpan(34), (ushort)bits);
        "data"u8.CopyTo(wave.AsSpan(36));
        BinaryPrimitives.WriteUInt32LittleEndian(wave.AsSpan(40), (uint)size);
        for (int src = 0, dst = 44; src < pcm.Length; src += stride, dst += packed)
            pcm.Slice(src, packed).CopyTo(wave.AsSpan(dst));
        return wave;
    }

    // The original accepts the PCM extensible GUID and files that omit the last chunk's pad byte.
    private static ReadOnlyMemory<byte> CreatePlaybackWave(ReadOnlySpan<byte> source, uint declared,
        (int Offset, int Next)? extensibleFormat, bool padLastChunk)
    {
        int removed = extensibleFormat is { } format ? format.Next - (format.Offset + 24) : 0;
        int padding = padLastChunk ? 1 : 0;
        var output = new byte[source.Length - removed + padding];
        if (extensibleFormat is { } extended)
        {
            int formatEnd = extended.Offset + 24;
            source[..formatEnd].CopyTo(output);
            source[extended.Next..].CopyTo(output.AsSpan(formatEnd));
            BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(extended.Offset + 4), 16);
            BinaryPrimitives.WriteUInt16LittleEndian(output.AsSpan(extended.Offset + 8), 1);
        }
        else source.CopyTo(output);
        BinaryPrimitives.WriteUInt32LittleEndian(output.AsSpan(4), declared - (uint)removed + (uint)padding);
        return output;
    }
}
