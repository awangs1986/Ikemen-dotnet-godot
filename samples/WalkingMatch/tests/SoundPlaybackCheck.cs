using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core.Combat;

public partial class SoundPlaybackCheck : Node
{
    private WalkingMatch match = null!;
    private AudioEffectCapture capture = null!;
    private readonly List<int> playedTicks = new();
    private int started, stopped, rendered, captured;
    private float peak;
    private ulong readyAt;

    public override void _Ready()
    {
        capture = new AudioEffectCapture { BufferLength = 1 };
        AudioServer.AddBusEffect(0, capture);
        readyAt = Time.GetTicksMsec();
    }

    public override void _Process(double delta)
    {
        rendered++;
        if (match is not null) return;
        if (capture.GetFramesAvailable() < 256)
        {
            if (Time.GetTicksMsec() - readyAt > 10000)
            {
                GD.PushError($"Audio device did not start mixing ({AudioServer.GetDriverName()}).");
                GetTree().Quit(1);
            }
            return;
        }
        capture.ClearBuffer();
        match = GD.Load<PackedScene>("res://WalkingMatch.tscn").Instantiate<WalkingMatch>();
        match.FrameAdvanced += Inspect;
        AddChild(match);
    }

    private void Inspect(CombatFrame frame)
    {
        try
        {
            int available = capture.GetFramesAvailable();
            if (available != 0)
                foreach (var sample in capture.GetBuffer(available))
                    peak = Math.Max(peak, Math.Max(Math.Abs(sample.X), Math.Abs(sample.Y)));
            captured += available;
            if (frame.SoundEvents.Count > 0)
            {
                playedTicks.Add(frame.Tick);
                var events = frame.SoundEvents.ToArray();
                Require(events.Length == 2 && events.Select(sound => sound.Slot).Order().SequenceEqual(new[] { 1, 2 }),
                    "Both independent fighter voices must exist.");
                var voices = events.Select(sound => FindVoice(sound.Slot, sound.Voice)).ToArray();
                Require(voices[0].GetInstanceId() != voices[1].GetInstanceId(), "Both slots use the same voice node.");
                for (int index = 0; index < voices.Length; index++)
                {
                    var voice = voices[index];
                    var sound = events[index];
                    Require(IsPlaying(voice) != sound.Stopped,
                        $"Unexpected voice state at tick {frame.Tick}, slot {sound.Slot}.");
                    if (sound.Stopped) { stopped++; continue; }
                    var stream = voice is AudioStreamPlayer mono ? mono.Stream : ((AudioStreamPlayer2D)voice).Stream;
                    Require(stream is AudioStreamWav, "Expected the original character WAV stream.");
                    var wav = (AudioStreamWav)stream!;
                    Require(wav.MixRate == 8000 && Math.Abs(wav.GetLength() - 0.1) < 1e-5 &&
                        wav.LoopMode == AudioStreamWav.LoopModeEnum.Forward && wav.LoopEnd == 800, "Incorrect WAVE stream.");
                    var gains = frame.SoundStereoGains?.Where(gain => gain.Slot == sound.Slot && gain.Voice == sound.Voice).ToArray();
                    if (voice is AudioStreamPlayer2D stereo)
                    {
                        Require(gains?.Length == 1, $"Missing stereo gains for slot {sound.Slot}.");
                        var (left, right) = gains![0].AtVolume(1);
                        float total = left + right;
                        float x = total > 0 ? 320 * right / total : 160;
                        Require(Math.Abs(stereo.VolumeLinear - total) < .0001f &&
                            Math.Abs(stereo.Position.X - x) < .0001f && stereo.Position.Y == 160,
                            $"Incorrect stereo gain or position for slot {sound.Slot}.");
                    }
                    else
                    {
                        Require(gains is null || gains.Length == 0, $"Stereo event routed to a mono voice for slot {sound.Slot}.");
                        Require(Math.Abs(((AudioStreamPlayer)voice).VolumeLinear - sound.VolumeScale / 100) < .0001f,
                            $"Incorrect voice gain for slot {sound.Slot}.");
                    }
                    started++;
                }
                var ids = voices.Where(IsPlaying).Select(PlaybackId).ToArray();
                Require(ids.Distinct().Count() == ids.Length, "Both slots share one playback instance.");
                Require(match.Sounds.Present(frame) == 0 && match.Sounds.Present(frame) == 0, "Repeated frame emitted sound.");
                Require(ids.SequenceEqual(voices.Where(IsPlaying).Select(PlaybackId)), "Repeated frame restarted a voice.");
            }
            if (frame.Tick < 45 || (peak == 0 && frame.Tick < 180)) return;
            Require(started == 4 && stopped == 2, $"Expected four starts and two stops, observed {started} and {stopped}.");
            Require(peak > .001f, $"No tone on master ({AudioServer.GetDriverName()}, {captured} mixed frames, peak {peak}).");
            GD.Print(FormattableString.Invariant($"SOUND_OK ticks={string.Join(',', playedTicks)} starts={started} stops={stopped} render_frames={rendered} mix_frames={captured} peak={peak:R}"));
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.Message);
            GetTree().Quit(1);
        }
    }

    private Node FindVoice(int slot, int voice)
    {
        string name = $"P{slot}_Voice{voice}";
        var mono = match.GetNodeOrNull<AudioStreamPlayer>(name);
        var stereo = match.GetNodeOrNull<AudioStreamPlayer2D>($"CombatStereo/{name}");
        Require((mono is null) != (stereo is null), $"Expected exactly one voice node for {name}.");
        return (Node?)mono ?? stereo!;
    }

    private static bool IsPlaying(Node voice) => voice switch
    {
        AudioStreamPlayer mono => mono.Playing,
        AudioStreamPlayer2D stereo => stereo.Playing,
        _ => throw new InvalidOperationException("Unknown sound voice.")
    };

    private static ulong PlaybackId(Node voice) => voice switch
    {
        AudioStreamPlayer mono => mono.GetStreamPlayback().GetInstanceId(),
        AudioStreamPlayer2D stereo => stereo.GetStreamPlayback().GetInstanceId(),
        _ => throw new InvalidOperationException("Unknown sound voice.")
    };

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }

    public override void _ExitTree()
    {
        if (match is not null) match.FrameAdvanced -= Inspect;
        for (int i = AudioServer.GetBusEffectCount(0) - 1; i >= 0; i--)
            if (AudioServer.GetBusEffect(0, i) == capture) AudioServer.RemoveBusEffect(0, i);
    }
}
