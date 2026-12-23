// Ikemen GO v1.0.0 sound.go: Snd.play and SoundChannels.Request.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Audio;

namespace Ikemen.Godot;

/// <summary>Plays the Screenpack's menu cues through a stable scene host across page changes.</summary>
public sealed class GodotScreenpackMenuSound
{
    private readonly Node host;
    private readonly DesktopStartupPlan startup;
    private readonly StringName? mixBus;
    private readonly ScreenpackMenuSounds cues;
    private readonly Lazy<SoundBank?> bank;
    private readonly Dictionary<ScreenpackSoundCue, AudioStreamWav?> streams = new();
    private readonly Dictionary<SoundEntry, AudioStreamWav?> characterStreams = new(ReferenceEqualityComparer.Instance);
    private readonly List<Voice> voices = new();
    private readonly int capacity;
    private float gain;
    private long sequence;

    public GodotScreenpackMenuSound(Node host, DesktopStartupPlan startup)
    {
        this.host = host;
        this.startup = startup;
        mixBus = GodotDesktopSfx.BusFor(host);
        cues = ScreenpackMenuSounds.Load(startup);
        bank = new(LoadBank);
        capacity = Math.Clamp(Setting("WavChannels", 32), 1, 256);
        host.TreeExiting += ReleaseStreams;
    }

    public bool Move(string section) => Play(cues.Move(section));
    public bool Confirm(string section, string? itemId = null) => Play(cues.Confirm(section, itemId));
    public bool Cancel(string section) => Play(cues.Cancel(section));

    internal bool Play(ScreenpackSoundCue cue, bool restart = false)
    {
        RefreshGain();
        if (!cue.IsEnabled || !GodotObject.IsInstanceValid(host) || !host.IsInsideTree()
            || GetStream(cue) is not { } stream)
            return false;

        if (restart)
            foreach (var active in voices)
                if (active.Cue == cue && active.Player.Playing) active.Player.Stop();

        return Submit(cue, stream);
    }

    internal bool PlayCharacterWave(SoundEntry entry)
    {
        RefreshGain();
        if (!GodotObject.IsInstanceValid(host) || !host.IsInsideTree()) return false;
        if (!characterStreams.TryGetValue(entry, out var stream))
        {
            stream = AudioStreamWav.LoadFromBuffer(entry.PlaybackWave.ToArray());
            if (stream is null)
                GD.PushWarning($"Character selection sound {entry.Group},{entry.Number} could not be decoded.");
            else
                stream.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
            characterStreams.Add(entry, stream);
        }
        // A restart of a motif key must not stop a character that uses the same pair.
        return stream is not null && Submit(null, stream);
    }

    private bool Submit(ScreenpackSoundCue? cue, AudioStreamWav stream)
    {
        var voice = GetVoice();
        voice.Player.Stop();
        voice.Cue = cue;
        voice.Player.Stream = stream;
        voice.Player.VolumeLinear = gain;
        voice.Started = ++sequence;
        voice.Player.Play();
        return true;
    }

    internal (long Submitted, int Voices, int Playing, bool Mixer, double Gain) ReadPlayback()
    {
        int playing = 0;
        foreach (var voice in voices)
            if (GodotObject.IsInstanceValid(voice.Player) && voice.Player.Playing) playing++;
        return (sequence, voices.Count, playing, mixBus is not null, startup.Configuration.SoundMixerGain);
    }

    internal void StopPlayingVoices()
    {
        foreach (var voice in voices)
        {
            if (!GodotObject.IsInstanceValid(voice.Player)) continue;
            voice.Player.Stop();
            voice.Player.Stream = null;
        }
    }

    internal void RefreshGain()
    {
        float configuredGain = mixBus is null ? startup.Configuration.SoundEffectGain : 1;
        if (configuredGain == gain) return;
        gain = configuredGain;
        foreach (var active in voices)
            if (GodotObject.IsInstanceValid(active.Player)) active.Player.VolumeLinear = gain;
    }

    private AudioStreamWav? GetStream(ScreenpackSoundCue cue)
    {
        if (streams.TryGetValue(cue, out var stream)) return stream;
        if (bank.Value?.Get(cue.Group, cue.Number) is not { } entry) return null;
        stream = AudioStreamWav.LoadFromBuffer(entry.PlaybackWave.ToArray());
        if (stream is null)
            GD.PushWarning($"{startup.MotifPath}: Godot could not decode Screenpack sound {cue.Group},{cue.Number}.");
        else
            stream.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
        streams.Add(cue, stream);
        return stream;
    }

    private SoundBank? LoadBank() => ScreenpackMenuSounds.PrepareBank(startup, message => GD.PushWarning(message));

    private Voice GetVoice()
    {
        Voice? oldest = null;
        foreach (var voice in voices)
        {
            if (!voice.Player.Playing) return voice;
            if (oldest is null || voice.Started < oldest.Started) oldest = voice;
        }
        if (voices.Count == capacity) return oldest!;
        var player = new AudioStreamPlayer { Name = $"ScreenpackMenuSound{voices.Count + 1}" };
        if (mixBus is not null) player.Bus = mixBus;
        host.AddChild(player);
        var next = new Voice(player);
        voices.Add(next);
        return next;
    }

    private int Setting(string key, int fallback) =>
        int.TryParse(startup.Configuration.GetValue("Sound", key), NumberStyles.Integer, CultureInfo.InvariantCulture,
            out int value) ? value : fallback;

    private void ReleaseStreams()
    {
        foreach (var voice in voices)
        {
            if (!GodotObject.IsInstanceValid(voice.Player)) continue;
            voice.Player.Stop();
            voice.Player.Stream = null;
        }
        foreach (var stream in streams.Values) stream?.Dispose();
        streams.Clear();
        foreach (var stream in characterStreams.Values) stream?.Dispose();
        characterStreams.Clear();
    }

    private sealed class Voice(AudioStreamPlayer player)
    {
        public AudioStreamPlayer Player { get; } = player;
        public ScreenpackSoundCue? Cue { get; set; }
        public long Started { get; set; }
    }
}
