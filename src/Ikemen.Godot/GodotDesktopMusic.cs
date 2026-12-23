using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Audio;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

// The file was opened and the original decoder assigned a nil streamer on error.
// Missing files, unknown suffixes and SoundFont failures never reach that assignment.
internal sealed class RejectedMusicSource(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>One BGM voice follows the screens and the live settings of a desktop game.</summary>
public sealed class GodotDesktopMusic(Node host, DesktopStartupPlan startup)
{
    private readonly BackgroundMusic motif = BackgroundMusic.ForMotif(startup);
    private readonly bool disabled = startup.CommandLine.ContainsKey("-nomusic") || startup.CommandLine.ContainsKey("-nosound");
    private AudioStreamPlayer? player;
    private GodotBufferedMusic? bufferedMusic;
    private GodotStoryboardSounds? storyboardSounds;
    private BackgroundMusic? stage;
    private CombatMusicReadback? stoppedMusicReadback;
    private string? activeFile;
    private string? scriptFileName;
    private int scriptLoop, scriptStartPosition, scriptVolume;
    private bool scriptSupportsSeek = true;
    private int? matchPauseVolume, volumeBeforePause;
    private bool frequencyPaused, combatMusicPaused;

    // Only an explicit interrupt stops the previous track for an undefined cue.
    // Title and select request it; options and VS inherit a playing track by default.
    public void PlayMotif(string key, bool clearWhenUndefined = false) => Play(motif.Select(key), clearWhenUndefined);

    public void PlayMotif(string key, ref int randomState, bool clearWhenUndefined = false) =>
        Play(motif.Select(key, ref randomState), clearWhenUndefined);

    public void PlayMotif(string key, SynchronizedVersusSelection selection, bool clearWhenUndefined = false) =>
        Play(selection.ChooseMusic(motif, key), clearWhenUndefined);

    public void PlayMotif(string key, RosterCharacterPreview selection, bool clearWhenUndefined = false) =>
        Play(selection.ChooseMusic(motif, key), clearWhenUndefined);

    public void PlayMotif(string key, TitleDemoSelection selection, bool clearWhenUndefined = false) =>
        Play(selection.ChooseMusic(motif, key), clearWhenUndefined);

    public void PlayStoryboard(BackgroundMusicTrack track) => Play(track, clearWhenUndefined: false);

    internal void PlayStoryboardSounds(IReadOnlyList<StoryboardSound> cues)
    {
        if (cues.Count == 0) return;
        (storyboardSounds ??= new(host, startup.Configuration)).Play(cues);
    }

    public void PlayMatch(BackgroundMusicTrack? track) => Play(track, clearWhenUndefined: false);

    public BackgroundMusic MatchMotif => motif;

    public bool HasOpenedTrack => player is not null;

    // Use source-rate frames, not the battle clock or pitch-scaled wall time.
    // An unsupported live backend is unknown, not a reading of the old track.
    public CombatMusicReadback? CaptureMusicReadback() => player?.Stream switch
    {
        AudioStreamGenerator => bufferedMusic?.CaptureReadback(),
        AudioStreamWav wave => CaptureWaveReadback(player!, wave),
        null => stoppedMusicReadback,
        _ => GodotNativeMusic.CapturePcm(player!, scriptSupportsSeek),
    };

    public int MaximumScriptVolume => startup.Configuration.MaximumBackgroundMusicVolume;

    public CombatMusicScriptState CaptureScriptState() => new(scriptFileName, scriptLoop,
        scriptStartPosition, scriptVolume, CaptureMusicReadback());

    private string ScriptFileName(BackgroundMusicTrack track)
    {
        if (track.Path is not { } path) return track.FileName;
        if (Path.IsPathFullyQualified(path) && !Path.IsPathFullyQualified(track.FileName))
            path = Path.GetRelativePath(startup.ContentRoot, path);
        return path.Replace('\\', '/');
    }

    private static CombatMusicReadback CaptureWaveReadback(AudioStreamPlayer voice, AudioStreamWav wave)
    {
        AudioServer.Lock();
        try
        {
            int rate = wave.MixRate;
            long length = (long)Math.Round(wave.GetLength() * rate);
            bool ready = voice.HasStreamPlayback();
            double seconds = ready ? voice.GetStreamPlayback().GetPlaybackPosition() : 0;
            long position = ready && double.IsFinite(seconds) ? Math.Clamp((long)Math.Round(seconds * rate), 0, length)
                : voice.Playing ? 0 : length;
            return new(length, position, wave.LoopBegin, wave.LoopEnd,
                wave.LoopMode == AudioStreamWav.LoopModeEnum.Forward ? -1 : 0);
        }
        finally { AudioServer.Unlock(); }
    }

    public CombatMusicSetup CaptureMatchSetup() => new(HasOpenedTrack, CanOpenTrack)
    {
        ProbeTrack = ProbeScriptTrack,
    };

    private CombatMusicScriptState ProbeScriptTrack(BackgroundMusicTrack track, CombatMusicScriptState previous)
    {
        var attempted = previous with
        {
            FileName = ScriptFileName(track),
            Loop = track.Loop,
            Volume = track.Volume,
        };
        if (track.Path is not { } path) return attempted;
        try
        {
            // sound.go Bgm.Open decodes the source before checking -nomusic/-nosound.
            // The disabled path never attaches a looper, seeks to the requested sample
            // or creates a controller. A disposable decoder is sufficient in both paths.
            var request = disabled
                ? track with { Loop = 0, LoopStart = 0, LoopEnd = 0, LoopCount = 0, StartPosition = 0, Frequency = 1 }
                : track;
            using var stream = OpenTrack(request, path, bufferLoops: false, out var decoded);
            using var cursor = decoded;
            var source = cursor is not null ? cursor.Readback(cursor.WriteHead) : stream switch
            {
                AudioStreamWav wave => InitialWaveReadback(wave, request.StartPosition),
                null => null,
                _ => GodotNativeMusic.ProbePcm(stream,
                    !GodotNativeMusic.SupportsTracker(Path.GetExtension(track.FileName).ToLowerInvariant())),
            };
            if (source is null) return attempted with { Transport = null };
            if (disabled)
            {
                // Muting skips the requested seek, not the decoder's initial position.
                // MIDI already reports its primed synthesis block before the first read.
                return attempted with { Transport = new CombatMusicReadback(source.Value.Length,
                    source.Value.Position, 0, 0, 0, SupportsSeek: false) };
            }
            return attempted with
            {
                StartPosition = track.StartPosition,
                Volume = Math.Min(track.Volume, startup.Configuration.MaximumBackgroundMusicVolume),
                Transport = source,
            };
        }
        catch (Exception error) when (IsMusicLoadError(error))
        {
            return attempted with { Transport = AfterOpenFailure(attempted.Transport, error) };
        }
    }

    // Bgm.Open (sound.go) starves the old voice immediately, but does not replace its volume
    // chain until the new source has opened. BgmVar reads the loop and the source separately.
    private static CombatMusicReadback? AfterOpenFailure(CombatMusicReadback? transport, Exception error) =>
        error is RejectedMusicSource && transport is { } previous
            ? previous with { Length = 0, Position = 0, SupportsSeek = false }
            : transport;

    private static CombatMusicReadback InitialWaveReadback(AudioStreamWav wave, int start)
    {
        long length = (long)Math.Round(wave.GetLength() * wave.MixRate);
        long position = start >= 0 && start <= length ? start : 0;
        return new(length, position, wave.LoopBegin, wave.LoopEnd,
            wave.LoopMode == AudioStreamWav.LoopModeEnum.Forward ? -1 : 0);
    }

    /// <summary>Submits automatically selected stage music with the stage soundtracks due on this frame.</summary>
    public void PresentCombatMusic(CombatFrame? frame, BackgroundMusicTrack? track, GodotAudioStartBatch audioStarts)
    {
        if (frame is not null) SetCombatMusicPaused(frame.MusicPaused);
        Play(track, clearWhenUndefined: false, audioStarts: audioStarts);
        audioStarts.Commit();
        // Characters execute PlayBGM and ModifyBGM after the stage has acted.
        if (frame is not null) ApplyCombatCommands(frame.MusicCommands);
        if (frame?.Storyboard is { } story)
        {
            if (story.StartedTrack is { FileName.Length: > 0 } trackToStart)
            {
                if (trackToStart.Path is null)
                    GD.PushWarning($"Fight storyboard: bgmusic '{trackToStart.FileName}' was not found.");
                PlayStoryboard(trackToStart);
            }
            PlayStoryboardSounds(story.Sounds);
            if (story.StopMusic) Stop();
        }
    }

    public void ApplyCombatCommands(IReadOnlyList<CombatMusicCommand> commands)
    {
        foreach (var command in commands)
            switch (command)
            {
                case CombatMusicCommand.Play play:
                    Play(play.Track, clearWhenUndefined: false, restart: true);
                    break;
                case CombatMusicCommand.Stop:
                    Stop(immediate: true);
                    break;
                case CombatMusicCommand.SetVolume volume:
                    scriptVolume = Math.Min(volume.Percent, startup.Configuration.MaximumBackgroundMusicVolume);
                    RefreshVolume();
                    break;
                case CombatMusicCommand.Modify modify:
                    if (modify.Volume is { } percent)
                        scriptVolume = ScaledScriptVolume(percent);
                    if (player?.Stream is not null) ModifyPlayback(player, modify);
                    // Stop detaches the physical voice, but the script can still edit its last source and looper.
                    else if (stoppedMusicReadback is { } stopped)
                        stoppedMusicReadback = stopped.ApplyScriptEdit(modify);
                    break;
            }
    }

    private int ScaledScriptVolume(int percent)
    {
        int maximum = startup.Configuration.MaximumBackgroundMusicVolume;
        return (int)Math.Clamp(percent / 100d * maximum, int.MinValue, maximum);
    }

    private void ModifyPlayback(AudioStreamPlayer voice, CombatMusicCommand.Modify change)
    {
        if (change.Volume.HasValue) RefreshVolume();

        if (change.LoopStart.HasValue || change.LoopEnd.HasValue || change.Position.HasValue)
        {
            if (voice.Stream is AudioStreamGenerator) bufferedMusic?.ModifyRegion(change);
            else ChangePlaybackRegion(voice, change);
        }

        if (change.Frequency is { } frequency && float.IsFinite(frequency) && frequency >= 0)
        {
            if (frequency > 0)
            {
                bufferedMusic?.PreparePitchIncrease(frequency);
                voice.PitchScale = frequency;
            }
            frequencyPaused = frequency == 0;
            RefreshPlaybackPause();
        }
    }

    private static void ChangePlaybackRegion(AudioStreamPlayer voice, CombatMusicCommand.Modify change)
    {
        var stream = voice.Stream;
        double? pendingSeek = null;
        AudioServer.Lock();
        try
        {
            var playback = voice.HasStreamPlayback() ? voice.GetStreamPlayback() : null;
            if (stream is not AudioStreamWav wave)
            {
                if (playback is not null) GodotNativeMusic.UpdatePcm(playback, change);
                return;
            }
            int rate = wave.MixRate;
            int length = (int)Math.Round(stream.GetLength() * rate);
            if (length > 0 && (change.LoopStart.HasValue || change.LoopEnd.HasValue))
            {
                long start = change.LoopStart ?? wave.LoopBegin;
                long end = change.LoopEnd ?? wave.LoopEnd;
                wave.LoopBegin = start >= 0 && start < length ? (int)start : 0;
                wave.LoopEnd = end > wave.LoopBegin && end <= length ? (int)end : length;
            }
            if (change.Position is not { } position) return;
            long sample = position >= 0 && position <= length ? position : 0;
            if (stream is AudioStreamWav { LoopMode: AudioStreamWav.LoopModeEnum.Forward } loop && sample >= loop.LoopEnd)
                sample = loop.LoopBegin;
            if (sample == length)
            {
                playback?.Stop();
                return;
            }
            // Aim inside the source sample so Godot's truncation does not seek one sample early.
            double offset = sample == 0 ? 0 : (sample + .25) / rate;
            if (playback?.IsPlaying() == true)
            {
                playback.Seek(offset);
                if (playback is AudioStreamPlaybackResampled resampled) resampled.BeginResample();
            }
            else if (voice.Playing) pendingSeek = offset;
        }
        finally { AudioServer.Unlock(); }
        if (pendingSeek is { } pending) voice.Seek((float)pending);
    }

    public void PlayPostMatch(string key, FightingMatch match) => PlayMatch(match.SelectPostMatchMusic(motif, key));

    public void BeginMatch(string definition)
    {
        Stop();
        stage = disabled ? null : BackgroundMusic.ForStage(startup.ContentRoot, definition);
    }

    public void PlayRound(int round) => Play(stage?.Select($"round{round}") ?? stage?.Select(""), clearWhenUndefined: false);

    public void RefreshVolume()
    {
        if (player?.Stream is null) return;
        // Bgm.UpdateVolume writes the cap back. An already playing track enters pause at this value.
        scriptVolume = Math.Min(scriptVolume, startup.Configuration.MaximumBackgroundMusicVolume);
        player.VolumeLinear = (float)startup.Configuration.BackgroundMusicGain(scriptVolume);
    }

    public void SetMatchPauseVolume(int percent) => SetMatchPauseVolume(percent, paused: percent != 100);

    // A menu at 100% is still a pause: explicit volume edits must not overwrite its restore value.
    public void SetMatchPauseVolume(int percent, bool paused)
    {
        int? next = paused ? percent : null;
        if (matchPauseVolume == next) return;
        matchPauseVolume = next;
        if (paused)
        {
            if (player?.Stream is not null && volumeBeforePause is null) ApplyPauseVolume(percent);
        }
        else if (volumeBeforePause is { } saved)
        {
            volumeBeforePause = null;
            scriptVolume = saved;
            RefreshVolume();
        }
        RefreshPlaybackPause();
    }

    // System.tickSound applies this once per stream, including when the saved value is zero.
    private void ApplyPauseVolume(int percent)
    {
        volumeBeforePause = scriptVolume;
        scriptVolume = (int)((long)scriptVolume * percent / 100);
        RefreshVolume();
    }

    public void SetCombatMusicPaused(bool paused)
    {
        if (combatMusicPaused == paused) return;
        combatMusicPaused = paused;
        RefreshPlaybackPause();
    }

    private void RefreshPlaybackPause()
    {
        if (player is not null) player.StreamPaused = combatMusicPaused || frequencyPaused || matchPauseVolume == 0;
    }

    private void Play(BackgroundMusicTrack? track, bool clearWhenUndefined, bool restart = false,
        GodotAudioStartBatch? audioStarts = null)
    {
        if (track is null)
        {
            if (clearWhenUndefined) Stop();
            return;
        }
        string nextFile = track.Path ?? track.FileName;
        if (!restart && string.Equals(nextFile, activeFile, StringComparison.OrdinalIgnoreCase)) return;
        Stop(immediate: restart);
        activeFile = nextFile;
        if (nextFile.Length != 0)
        {
            scriptFileName = ScriptFileName(track);
            scriptLoop = track.Loop;
            scriptVolume = track.Volume;
        }
        if (disabled)
        {
            // Keep the same decoded metadata across frames and Stop, without making
            // ModifyBGM executable or allocating an audio voice for a muted track.
            if (nextFile.Length != 0)
                stoppedMusicReadback = ProbeScriptTrack(track, CaptureScriptState()).Transport;
            return;
        }
        if (track.Path is null)
        {
            if (restart && nextFile.Length != 0) GD.PushWarning($"{nextFile}: background music file was not found.");
            return;
        }
        try
        {
            var stream = OpenTrack(track, track.Path, startup.Configuration.BackgroundMusicRamBuffer, out var cursor);
            if (cursor is not null) stream = PrepareBuffered(cursor);
            if (stream is null) return;
            if (player is null)
            {
                player = new AudioStreamPlayer { Name = "BackgroundMusic" };
                host.AddChild(player);
            }
            var voice = player;
            voice.Stream = stream;
            scriptSupportsSeek = !GodotNativeMusic.SupportsTracker(Path.GetExtension(track.FileName).ToLowerInvariant());
            scriptStartPosition = track.StartPosition;
            // Bgm.Open during a pause saves and scales the new raw volume before its first cap.
            scriptVolume = track.Volume;
            if (matchPauseVolume is { } percent) ApplyPauseVolume(percent);
            else RefreshVolume();
            voice.PitchScale = track.Frequency > 0 ? track.Frequency : 1;
            float offset = stream is AudioStreamWav wave ? track.StartPosition / (float)wave.MixRate : 0;
            if (offset < 0 || offset > stream.GetLength()) offset = 0;
            frequencyPaused = track.Frequency == 0;
            if (audioStarts is { HasPending: true })
            {
                if (cursor is not null) bufferedMusic!.PrepareStart(voice);
                audioStarts.Commit(StartPlayback);
                if (cursor is not null) bufferedMusic!.FillAfterStart();
            }
            else StartPlayback();

            void StartPlayback()
            {
                voice.Play(offset);
                if (stream is AudioStreamGenerator) bufferedMusic!.Attach(voice);
                RefreshPlaybackPause();
            }
        }
        catch (Exception error) when (IsMusicLoadError(error))
        {
            stoppedMusicReadback = AfterOpenFailure(stoppedMusicReadback, error);
            GD.PushWarning($"{track.Path}: cannot load background music: {error.Message}");
        }
    }

    private bool CanOpenTrack(BackgroundMusicTrack track)
    {
        if (disabled || track.Path is not { } path) return false;
        try
        {
            // The script may query this during prediction. Open the decoder without touching the mixer or its buffers.
            using var stream = OpenTrack(track, path, bufferLoops: false, out var decoded);
            using var cursor = decoded;
            return stream is not null || cursor is not null;
        }
        catch (Exception error) when (IsMusicLoadError(error))
        {
            return false; // The actual playback attempt reports the decoder error.
        }
    }

    private static bool IsMusicLoadError(Exception error) => error is IOException or InvalidDataException
        or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    public void Stop() => Stop(immediate: false);

    private void Stop(bool immediate)
    {
        if (player?.Stream is not null) stoppedMusicReadback = CaptureMusicReadback();
        activeFile = null;
        scriptFileName = null;
        volumeBeforePause = null;
        bufferedMusic?.Clear();
        if (player is null) return;
        if (immediate)
        {
            // The original replaces the old stream immediately. Leave no buffered samples to mix with its replacement.
            AudioServer.Lock();
            try
            {
                var playback = player.HasStreamPlayback() ? player.GetStreamPlayback() : null;
                playback?.Stop();
                if (playback is AudioStreamPlaybackResampled resampled) resampled.BeginResample();
            }
            finally { AudioServer.Unlock(); }
        }
        player.Stop();
        player.Stream = null;
    }

    private AudioStream? OpenTrack(BackgroundMusicTrack track, string path, bool bufferLoops,
        out MusicPlaybackCursor? cursor)
    {
        cursor = null;
        string extension = Path.GetExtension(track.FileName).ToLowerInvariant();
        if (GodotNativeMusic.SupportsTracker(extension)) return GodotNativeMusic.OpenTracker(startup.ContentRoot, path, track);
        byte[] data = BackgroundMusic.ReadTrack(startup.ContentRoot, path);
        bool loop = track.Loop != 0 && track.LoopCount != 0 && track.LoopCount != 1;
        switch (extension)
        {
            case ".flac":
                return GodotNativeMusic.OpenFlac(data, track);
            case ".mid":
            case ".midi":
                cursor = OpenMidi(track, data, bufferLoops);
                return null;
            case ".wav" when IsFiniteWave(track):
                SoundEntry clip;
                try { clip = SoundBank.ReadMusicWave(data); }
                catch (InvalidDataException error) { throw new RejectedMusicSource(error.Message, error); }
                return GodotNativeMusic.OpenFiniteWave(clip, track);
            case ".wav":
                if (SoundBank.Is32BitPcmWave(data))
                    throw new RejectedMusicSource("Unsupported 32-bit integer PCM WAVE.");
                if (SoundBank.TryReadTruncatedMusicWave(data, out var truncatedWave))
                    return GodotNativeMusic.OpenFiniteWave(truncatedWave!, track);
                var wave = AudioStreamWav.LoadFromBuffer(data)
                    ?? throw new RejectedMusicSource("Invalid or unsupported WAV.");
                int end = (int)Math.Round(wave.GetLength() * wave.MixRate);
                wave.LoopBegin = track.LoopStart >= 0 && track.LoopStart < end ? track.LoopStart : 0;
                wave.LoopEnd = track.LoopEnd > wave.LoopBegin ? Math.Min(track.LoopEnd, end) : end;
                wave.LoopMode = loop ? AudioStreamWav.LoopModeEnum.Forward : AudioStreamWav.LoopModeEnum.Disabled;
                return wave;
            case ".ogg":
            case ".mp3":
                try { cursor = CompressedMusicCursor.Open(data, extension, track, bufferLoops); }
                catch (Exception error) when (IsMusicLoadError(error))
                {
                    throw new RejectedMusicSource(error.Message, error);
                }
                return null;
            default:
                throw new NotSupportedException("Background music decoder unavailable.");
        }
    }

    private static bool IsFiniteWave(BackgroundMusicTrack track) => track.Loop != 0 && track.LoopCount > 1 &&
        Path.GetExtension(track.FileName).Equals(".wav", StringComparison.OrdinalIgnoreCase);

    private MidiPlaybackCursor OpenMidi(BackgroundMusicTrack track, byte[] data, bool bufferLoops)
    {
        string configuredFont = startup.Configuration.GetValue("Sound", "SoundFont");
        if (string.IsNullOrEmpty(configuredFont))
            throw new InvalidDataException("No SoundFont was configured.");
        string font = Path.GetFullPath(configuredFont, startup.ContentRoot);
        int rate = startup.Configuration.AudioSampleRate;
        var source = MidiMusicDecoder.Open(data, font, rate);
        return new MidiPlaybackCursor(source, track, bufferLoops);
    }

    private AudioStream PrepareBuffered(MusicPlaybackCursor cursor)
    {
        if (bufferedMusic is null)
        {
            bufferedMusic = new GodotBufferedMusic();
            host.TreeExiting += bufferedMusic.Clear;
        }
        return bufferedMusic.Prepare(cursor);
    }
}
