using System;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class StoryboardBgmFallbackCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            AudioEffectCapture? tap = args.Length >= 3 ? new() { BufferLength = 1.0f } : null;
            if (tap is not null) AudioServer.AddBusEffect(0, tap);
            var startup = DesktopStartup.Load(args[0], ["-config", "reference/config.ini"], false);
            var storyboard = ScreenpackStoryboard.Load(startup, "reference/story/sample.def")!;
            var surface = new Control();
            AddChild(surface);
            var audio = new GodotDesktopMusic(this, startup);
            var host = new GodotScreenpackStoryboard(surface, storyboard, audio, startup);
            host.Advance(StoryboardCommand.None);
            var first = audio.CaptureScriptState();
            if (first.FileName != "reference/story/start.wav" || !Playing())
                throw new InvalidOperationException($"First scene failed to start a real stream: {first.FileName} playing={Playing()}.");
            if (tap is not null) await CapturePcm(tap, args[2], "before", expectedTone: 441);
            for (int tick = 1; tick < 10; tick++)
                host.Advance(StoryboardCommand.None);
            var next = audio.CaptureScriptState();
            bool playing = Playing();
            GD.Print($"story-bgm-host {args[1]} first={first.FileName} next={next.FileName} playing={playing}");
            string file = args[1] switch
            {
                "empty" => "reference/story/start.wav",
                "omitted" => "reference/story/next.wav",
                "fallback" => "data/sound/local.wav",
                "missing" => "absent.wav",
                _ => throw new ArgumentException(args[1]),
            };
            if (next.FileName != file || playing == (args[1] == "missing"))
                throw new InvalidOperationException($"Native expected {file}, playing={args[1] != "missing"}.");
            if (tap is not null)
                await CapturePcm(tap, args[2], "after", args[1] switch
                {
                    "empty" => 441,
                    "omitted" => 882,
                    "fallback" => 660,
                    "missing" => 0,
                    _ => throw new ArgumentException(args[1]),
                });
            GetTree().Quit(0);

            bool Playing() => GetChildren().OfType<AudioStreamPlayer>().Any(player => player.Playing);
        }
        catch (Exception ex)
        {
            GD.PushError(ex.ToString());
            GetTree().Quit(1);
        }
    }

    private async System.Threading.Tasks.Task CapturePcm(AudioEffectCapture tap, string folder, string phase, int expectedTone)
    {
        // Ignore queued crossfade/mixer buffers. The test observes a steady-state
        // software stream, not the latency of the real device or window refresh.
        float rate = AudioServer.GetMixRate();
        int minimum = (int)(rate * 0.10f);
        tap.ClearBuffer();
        await WaitForFrames(minimum);
        tap.ClearBuffer();
        await WaitForFrames(minimum);
        int frames = tap.GetFramesAvailable();
        var samples = tap.GetBuffer(frames);
        if (frames < rate * 0.10f || tap.GetDiscardedFrames() != 0)
            throw new InvalidDataException($"Invalid mixer sample {phase}: {frames} frames at {rate} Hz.");
        using (var file = new BinaryWriter(File.Create(Path.Combine(folder, phase + ".f32"))))
        {
            foreach (var sample in samples)
            {
                file.Write(sample.X);
                file.Write(sample.Y);
            }
        }

        double peak = samples.Max(sample => Math.Max(Math.Abs(sample.X), Math.Abs(sample.Y)));
        var tones = new[] { 441, 660, 882 }.ToDictionary(f => f, f => ToneAmplitude(samples, rate, f));
        double wanted = expectedTone == 0 ? 0 : tones[expectedTone];
        double leaked = tones.Where(tone => tone.Key != expectedTone).Max(tone => tone.Value);
        GD.Print(FormattableString.Invariant($"software-mix {phase} rate={rate} frames={frames} expected={expectedTone} peak={peak:F6} wanted={wanted:F6} residual={leaked:F6}"));
        if (expectedTone == 0 ? peak > 0.003 : wanted < 0.01 || leaked > wanted * 0.2)
            throw new InvalidDataException($"Wrong mixer output in {phase} (expected {expectedTone} Hz).");

        async System.Threading.Tasks.Task WaitForFrames(int count)
        {
            ulong deadline = Time.GetTicksMsec() + 600;
            while (tap.GetFramesAvailable() < count && Time.GetTicksMsec() < deadline)
                await ToSignal(GetTree().CreateTimer(0.015), SceneTreeTimer.SignalName.Timeout);
            if (tap.GetFramesAvailable() < count)
                throw new InvalidDataException($"Mixer did not supply {count} frames in {phase}.");
        }
    }

    private static double ToneAmplitude(Vector2[] samples, float rate, int frequency)
    {
        double real = 0, imaginary = 0, totalWeight = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            double weight = 0.5 - 0.5 * Math.Cos(Math.Tau * i / (samples.Length - 1));
            double angle = Math.Tau * frequency * i / rate;
            real += weight * samples[i].X * Math.Cos(angle);
            imaginary += weight * samples[i].X * Math.Sin(angle);
            totalWeight += weight;
        }
        return 2 * Math.Sqrt(real * real + imaginary * imaginary) / totalWeight;
    }
}
