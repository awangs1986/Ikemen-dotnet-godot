using System.Buffers.Binary;
using Ikemen.Core;
using Ikemen.Core.Audio;

internal static class ScreenpackMenuSoundChecks
{
    internal static void Run()
    {
        var defaults = ScreenpackMenuSounds.Parse("", "en");
        Equal("system.snd", defaults.BankReference);
        Equal(new(100, 0), defaults.Move("Title Info"));
        Equal(new(100, 1), defaults.Confirm("Option Info", "other"));
        Equal(new(100, 2), defaults.Cancel("Title Info"));

        const string definition = """
            [Files]
            snd = audio/base.snd
            snd = not-used.snd
            [fr.Files]
            snd =
            [Title Info]
            cursor.move.snd = 7,9
            cursor.done.snd.default = 10,3
            cursor.done.snd = 10,4
            cursor.done.arcade.snd = 20,1
            cursor.done.snd.arcade = 21,1
            cursor.done.snd.arcade = 22,1
            cursor.done.versus.snd = -1,0
            cursor.done.single.snd = 3
            [FR.Title Info]
            cursor.move.snd = ,3
            cursor.done.arcade.snd = 25,4
            cursor.done.snd.single = malformed,9
            cancel.snd =
            [Option Info]
            cursor.done.snd = 9,2
            cursor.done.snd.arcade = 2,5
            [option info]
            cursor.done.snd = 80,0
            """;
        var theme = ScreenpackMenuSounds.Parse(definition, "de");
        Equal("audio/base.snd", theme.BankReference);
        Equal(new(7, 9), theme.Move("Title Info"));
        Equal(new(10, 4), theme.Confirm("Title Info", "unknown"));
        Equal(new(21, 1), theme.Confirm("Title Info", "ARCADE"));
        Equal(new(-1, 0), theme.Confirm("Title Info", "versus"));
        Equal(new(3, 0), theme.Confirm("Title Info", "single"));
        Equal(new(9, 2), theme.Confirm("Option Info", "arcade"));

        var localized = ScreenpackMenuSounds.Parse(definition, "fr-CA");
        Equal("", localized.BankReference);
        Equal("audio/local.snd", ScreenpackMenuSounds.Parse("[fr.Files]\nsnd = audio/local.snd\n", "fr-CA").BankReference);
        Equal(new(-1, 3), localized.Move("Title Info"));
        Equal(new(25, 4), localized.Confirm("Title Info", "arcade"));
        Equal(new(3, 0), localized.Confirm("Title Info", "single"));
        Equal(new(0, 0), localized.Cancel("Title Info"));
        Equal(new(100, 2), localized.Cancel("Option Info"));
        if (localized.Move("Title Info").IsEnabled || !localized.Cancel("Title Info").IsEnabled)
            throw new Exception("A negative cue disables playback, while a cleared cue has a valid zero key.");

        OddFinalWaveChunk();
        MultichannelSnd();
        Console.WriteLine("PASS Screenpack menu sound defaults, first keys, title aliases, language and disabled cues");
    }

    private static void MultichannelSnd()
    {
        const int frames = 37;
        foreach (int bits in new[] { 8, 16, 24 })
        {
            int stride = 3 * (bits / 8);
            int size = stride * frames;
            using var bytes = new MemoryStream();
            using var writer = new BinaryWriter(bytes);
            writer.Write("ElecbyteSnd\0"u8);
            writer.Write(0);
            writer.Write(1);
            writer.Write(24);
            writer.Write(0);
            writer.Write(44 + size);
            writer.Write(7);
            writer.Write(3);
            writer.Write("RIFF"u8);
            writer.Write(36 + size);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((ushort)1);
            writer.Write((ushort)3);
            writer.Write(44100);
            writer.Write(44100 * stride);
            writer.Write((ushort)stride);
            writer.Write((ushort)bits);
            writer.Write("data"u8);
            writer.Write(size);
            for (int i = 0; i < size; i++) writer.Write((byte)(i * 13 + 17));
            var bank = bytes.ToArray();
            var original = (byte[])bank.Clone();
            var source = SoundBank.Read("multi.snd", bank).Get(7, 3)
                ?? throw new Exception($"Missing {bits}-bit three-channel SND entry.");
            var stereo = SoundBank.ReadWave(source.PlaybackWave);
            if (source.Channels != 3 || source.Samples != frames || stereo.Channels != 2 ||
                stereo.Samples != frames || stereo.BitsPerSample != bits || stereo.SampleRate != 44100 ||
                !source.Wave.Span.SequenceEqual(original.AsSpan(40)) ||
                !source.PcmData.Span.SequenceEqual(original.AsSpan(84)))
                throw new Exception("SND projection changed the source or the playback clock.");
            int pair = 2 * (bits / 8);
            for (int i = 0; i < frames; i++)
                if (!stereo.PcmData.Span.Slice(i * pair, pair).SequenceEqual(original.AsSpan(84 + i * stride, pair)))
                    throw new Exception("SND projection mixed in a discarded channel or used the wrong stride.");

            // readSound advances by the WAVE block alignment when the requested pair fits.
            BinaryPrimitives.WriteUInt16LittleEndian(bank.AsSpan(72), (ushort)pair);
            var recovered = SoundBank.Read("packed-pair.snd", bank);
            var cue = recovered.Get(7, 3);
            if (cue is null || cue.Samples != size / pair || cue.PcmFrameBytes != pair ||
                recovered.Warnings.Count != 1 ||
                !SoundBank.ReadWave(cue.PlaybackWave).PcmData.Span.SequenceEqual(original.AsSpan(84, size / pair * pair)))
                throw new Exception("SND projection lost the complete frames of a packed pair.");

            BinaryPrimitives.WriteUInt16LittleEndian(bank.AsSpan(72), (ushort)(pair - 1));
            var disabled = SoundBank.Read("misaligned.snd", bank);
            if (disabled.Get(7, 3) is not null || !disabled.IsDisabled(7, 3) ||
                SoundBank.Read("cut.snd", original.AsMemory(0, original.Length - 1)).Get(7, 3) is not null)
                throw new Exception("SND projection accepted an incomplete channel pair or a cut subfile.");
        }
    }

    private static void OddFinalWaveChunk()
    {
        // The official KFM SND contains 8-bit mono WAVE entries with no pad after the last sample.
        const int sampleCount = 85;
        byte[] source;
        using (var bytes = new MemoryStream())
        {
            using var writer = new BinaryWriter(bytes);
            writer.Write("ElecbyteSnd\0"u8);
            writer.Write(0);
            writer.Write(1);
            writer.Write(24);
            writer.Write(0);
            writer.Write(44 + sampleCount);
            writer.Write(5);
            writer.Write(0);
            writer.Write("RIFF"u8);
            writer.Write(36 + sampleCount);
            writer.Write("WAVEfmt "u8);
            writer.Write(16);
            writer.Write((ushort)1);
            writer.Write((ushort)1);
            writer.Write(8000);
            writer.Write(8000);
            writer.Write((ushort)1);
            writer.Write((ushort)8);
            writer.Write("data"u8);
            writer.Write(sampleCount);
            for (int sample = 0; sample < sampleCount; sample++) writer.Write((byte)sample);
            source = bytes.ToArray();
        }

        var entry = SoundBank.Read("unpacked.snd", source).Get(5, 0) ?? throw new Exception("Missing PCM cue.");
        var playback = entry.PlaybackWave.Span;
        if (entry.Samples != sampleCount || !entry.Wave.Span.SequenceEqual(source.AsSpan(40)) ||
            playback.Length != entry.Wave.Length + 1 || playback[^1] != 0 ||
            BinaryPrimitives.ReadInt32LittleEndian(playback[4..]) != playback.Length - 8 ||
            BinaryPrimitives.ReadInt32LittleEndian(playback[40..]) != sampleCount ||
            !playback[44..^1].SequenceEqual(entry.Wave.Span[44..]))
            throw new Exception("Playback must restore the last chunk's pad byte without adding a sample or changing the original cue.");
    }

    private static void Equal(string expected, string actual)
    {
        if (expected != actual)
            throw new Exception($"Expected Screenpack SND '{expected}', got '{actual}'.");
    }

    private static void Equal(ScreenpackSoundCue expected, ScreenpackSoundCue actual)
    {
        if (expected != actual)
            throw new Exception($"Expected Screenpack cue {expected}, got {actual}.");
    }
}
