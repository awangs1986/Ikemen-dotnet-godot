using System;
using System.IO;
using Godot;

/// <summary>Records the desktop entry's Master bus as signed 16-bit and optionally float stereo PCM.</summary>
public partial class StoryboardSoundCapture : Node
{
    private AudioEffectCapture capture = null!;
    private BinaryWriter output = null!;
    private BinaryWriter? floatOutput;

    public override void _EnterTree()
    {
        var args = OS.GetCmdlineUserArgs();
        int index = Array.IndexOf(args, "--capture-storyboard-audio");
        output = new(File.Create(args[index + 1]));
        int floatIndex = Array.IndexOf(args, "--capture-storyboard-float");
        if (floatIndex >= 0) floatOutput = new(File.Create(args[floatIndex + 1]));
        // A cold desktop start can spend several seconds loading the first media source.
        capture = new() { BufferLength = 10 };
        AudioServer.AddBusEffect(0, capture);
        GD.Print(FormattableString.Invariant($"STORYBOARD_PCM_RATE {AudioServer.GetMixRate():0}"));
    }

    public override void _Process(double delta) => Drain();

    public override void _ExitTree()
    {
        Drain();
        GD.Print(FormattableString.Invariant($"STORYBOARD_PCM_DISCARDED {capture.GetDiscardedFrames()}"));
        for (int i = AudioServer.GetBusEffectCount(0) - 1; i >= 0; i--)
            if (AudioServer.GetBusEffect(0, i) == capture) AudioServer.RemoveBusEffect(0, i);
        output.Dispose();
        floatOutput?.Dispose();
        capture.Dispose();
    }

    private void Drain()
    {
        int samples = capture.GetFramesAvailable();
        if (samples == 0) return;
        foreach (var frame in capture.GetBuffer(samples))
        {
            output.Write(Pcm(frame.X));
            output.Write(Pcm(frame.Y));
            floatOutput?.Write(frame.X);
            floatOutput?.Write(frame.Y);
        }
    }

    private static short Pcm(float sample) => (short)Math.Clamp(MathF.Round(sample * 32768), short.MinValue, short.MaxValue);
}
