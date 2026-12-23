using System;
using System.IO;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Audio;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Opens sources for the native resampled music playback.</summary>
internal static class GodotNativeMusic
{
    private static readonly StringName StreamClass = "IkemenMusicStream";
    private static readonly StringName OpenModule = "open_module";
    private static readonly StringName OpenFlacFile = "open_flac";
    private static readonly StringName OpenPcmStream = "open_pcm";
    private static readonly StringName OpenPcmDeclaredStream = "open_pcm_declared";
    private static readonly StringName ModifyPcm = "modify_pcm";
    private static readonly StringName ReadPcm = "read_pcm";

    internal static bool SupportsTracker(string extension) => extension is ".xm" or ".mod" or ".it" or ".s3m";

    internal static CombatMusicReadback? CapturePcm(AudioStreamPlayer player, bool supportsSeek)
    {
        AudioServer.Lock();
        try
        {
            if (!player.HasStreamPlayback()) return null;
            var playback = player.GetStreamPlayback();
            return ReadPlayback(playback, supportsSeek);
        }
        finally { AudioServer.Unlock(); }
    }

    internal static CombatMusicReadback? ProbePcm(AudioStream stream, bool supportsSeek)
    {
        using var playback = stream.InstantiatePlayback();
        return playback is null ? null : ReadPlayback(playback, supportsSeek);
    }

    private static CombatMusicReadback? ReadPlayback(AudioStreamPlayback playback, bool supportsSeek)
    {
        if (!playback.HasMethod(ReadPcm)) return null;
        long length = Read(0);
        if (length < 0) return null;
        int wraps = (int)Math.Clamp(Read(4), -1, int.MaxValue);
        // STREAMINFO length zero can still carry a real sequential PCM cursor.
        // Tracker read_pcm returns zero for its position regardless of duration.
        long position = Math.Max(0, Read(1));
        return new(length, length == 0 ? position : Math.Min(position, length), Read(2), Read(3),
            wraps, supportsSeek && length > 0);

        long Read(int field) => playback.Call(ReadPcm, field).AsInt64();
    }

    // Called while the desktop host holds the mixer lock.
    internal static void UpdatePcm(AudioStreamPlayback playback, CombatMusicCommand.Modify change)
    {
        if (!playback.HasMethod(ModifyPcm)) return;
        int fields = (change.Position.HasValue ? 1 : 0) |
            (change.LoopStart.HasValue ? 2 : 0) | (change.LoopEnd.HasValue ? 4 : 0);
        playback.Call(ModifyPcm, fields, change.Position.GetValueOrDefault(),
            change.LoopStart.GetValueOrDefault(), change.LoopEnd.GetValueOrDefault());
    }

    internal static AudioStream OpenTracker(string root, string path, BackgroundMusicTrack track)
    {
        // The original xmpDecode requires an os.File and rejects a member stream from a ZIP.
        string file = Path.GetFullPath(path, root);
        if (!File.Exists(file))
        {
            const string message = "Tracker music needs a regular file.";
            if (!path.Contains(".zip/", StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException(message);
            // OpenFile must succeed before xmpDecode replaces the decoded source with nil.
            _ = BackgroundMusic.ReadTrack(root, path);
            throw new RejectedMusicSource(message);
        }
        AudioStream stream = CreateStream();
        int status = stream.Call(OpenModule, file, track.LoopStart, track.LoopEnd, Repeats(track)).AsInt32();
        if (status == 0) return stream;
        stream.Dispose();
        throw new RejectedMusicSource($"libxmp could not start the tracker module ({status}).");
    }

    internal static AudioStream OpenFlac(byte[] data, BackgroundMusicTrack track)
    {
        AudioStream stream = CreateStream();
        int status = stream.Call(OpenFlacFile, data, track.StartPosition, track.LoopStart, track.LoopEnd, Repeats(track)).AsInt32();
        if (status == 0) return stream;
        stream.Dispose();
        throw new RejectedMusicSource($"libFLAC could not start the FLAC track ({status}).");
    }

    internal static AudioStream OpenFiniteWave(SoundEntry clip, BackgroundMusicTrack track)
    {
        int declared = clip.DeclaredSamples;
        int start = track.StartPosition >= 0 && track.StartPosition <= declared ? track.StartPosition : 0;
        int loopStart = track.LoopStart >= 0 && track.LoopStart < declared ? track.LoopStart : 0;
        int loopEnd = track.LoopEnd > loopStart && track.LoopEnd <= declared ? track.LoopEnd : declared;
        return declared > clip.Samples
            ? OpenPcmDeclared(FiniteSoundVoice.Decode(clip), clip.SampleRate, start, loopStart, loopEnd, Repeats(track), declared)
            : OpenPcm(FiniteSoundVoice.Decode(clip), clip.SampleRate, start, loopStart, loopEnd, Repeats(track));
    }

    internal static AudioStream OpenPcm(byte[] data, int rate, int start, int loopStart, int loopEnd, int repeats)
    {
        AudioStream stream = CreateStream();
        int status = stream.Call(OpenPcmStream, data, rate, start, loopStart, loopEnd, repeats).AsInt32();
        if (status == 0) return stream;
        stream.Dispose();
        throw new InvalidDataException($"The Ikemen native audio extension could not start a PCM voice ({status}).");
    }

    internal static AudioStream OpenPcmDeclared(byte[] data, int rate, int start, int loopStart, int loopEnd, int repeats, int declaredFrames)
    {
        AudioStream stream = CreateStream();
        int status = stream.Call(OpenPcmDeclaredStream, data, rate, start, loopStart, loopEnd, repeats, declaredFrames).AsInt32();
        if (status == 0) return stream;
        stream.Dispose();
        throw new InvalidDataException($"The Ikemen native audio extension could not start a PCM voice ({status}).");
    }

    private static int Repeats(BackgroundMusicTrack track) =>
        track.Loop == 0 ? 0 : track.LoopCount < 0 ? -1 : Math.Max(0, track.LoopCount - 1);

    private static AudioStream CreateStream()
    {
        if (!ClassDB.ClassExists(StreamClass) || ClassDB.Instantiate(StreamClass).AsGodotObject() is not AudioStream stream)
            throw new InvalidDataException("The Ikemen native audio extension is unavailable.");
        return stream;
    }
}
