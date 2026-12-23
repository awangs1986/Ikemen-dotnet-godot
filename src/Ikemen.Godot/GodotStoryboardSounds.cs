// Ikemen GO v1.0.0 sound.go: Snd.play and SoundChannels.Play.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Keeps one-shot storyboard voices on the desktop host across scene changes.</summary>
internal sealed class GodotStoryboardSounds
{
    private readonly Node host;
    private readonly DesktopConfiguration configuration;
    private readonly StringName? mixBus;
    private readonly List<Voice> voices = new();
    private readonly int capacity;
    private long sequence;

    public GodotStoryboardSounds(Node host, DesktopConfiguration configuration)
    {
        this.host = host;
        this.configuration = configuration;
        mixBus = GodotDesktopSfx.BusFor(host);
        capacity = int.TryParse(configuration.GetValue("Sound", "WavChannels"), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int value) ? Math.Clamp(value, 1, 256) : 32;
        host.TreeExiting += Release;
    }

    public void Play(IReadOnlyList<StoryboardSound> cues)
    {
        float gain = mixBus is null ? configuration.SoundEffectGain : 1;
        if (gain <= 0) return;
        // The original gives all cues in one logic tick the same timestamp.
        // GetVoice keeps the first channel when the oldest timestamps tie.
        long started = ++sequence;
        foreach (var cue in cues) Play(cue, gain, started);
    }

    private void Play(StoryboardSound cue, float gain, long started)
    {
        var sample = cue.Sample;
        if (AudioStreamWav.LoadFromBuffer(sample.PlaybackWave.ToArray()) is not { } stream)
        {
            GD.PushWarning($"Godot could not decode storyboard sound {sample.Group},{sample.Number}.");
            return;
        }
        var voice = GetVoice();
        voice.Detach();
        voice.Stream = stream;
        voice.Player.Stream = stream;
        // The original calls the system player with loop count and panning local scale zero.
        stream.LoopMode = AudioStreamWav.LoopModeEnum.Disabled;
        voice.Player.VolumeLinear = cue.Gain * gain;
        voice.Started = started;
        if (cue.StartSample < sample.Samples)
            voice.Player.Play(cue.StartSample / (float)sample.SampleRate);
    }

    private Voice GetVoice()
    {
        Voice? oldest = null;
        foreach (var voice in voices)
        {
            if (!voice.Player.Playing) return voice;
            if (oldest is null || voice.Started < oldest.Started) oldest = voice;
        }
        if (voices.Count == capacity) return oldest!;
        var player = new AudioStreamPlayer { Name = $"StoryboardSound{voices.Count + 1}" };
        if (mixBus is not null) player.Bus = mixBus;
        host.AddChild(player);
        var next = new Voice(player);
        voices.Add(next);
        return next;
    }

    private void Release()
    {
        foreach (var voice in voices) voice.Detach();
        voices.Clear();
    }

    private sealed class Voice(AudioStreamPlayer player)
    {
        public AudioStreamPlayer Player { get; } = player;
        public AudioStreamWav? Stream { get; set; }
        public long Started { get; set; }

        public void Detach()
        {
            if (GodotObject.IsInstanceValid(Player))
            {
                Player.Stop();
                Player.Stream = null;
            }
            Stream?.Dispose();
            Stream = null;
        }
    }
}
