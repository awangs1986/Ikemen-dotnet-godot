using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

/// <summary>Observes the actual WebM owner under the dummy driver. No pixel/voice capture.</summary>
public partial class DesktopMediaScheduleCheck : Node
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Type MediaOwner = typeof(WebmVideoDecoder).Assembly.GetType("Ikemen.Godot.GodotBackgroundVideo", true)!;
    private static readonly Type Cursor = typeof(WebmVideoDecoder).Assembly.GetType("Ikemen.Godot.WebmAudioCursor", true)!;
    private delegate int ReadAudio<T>(Span<float> left, Span<float> right, out T start);
    private static object? Field(object o, string key) => o.GetType().GetField(key, Private)!.GetValue(o);
    private static bool Flag(object o, string key) => (bool)Field(o, key)!;
    private static long Ticks(object o, string key) => ((TimeSpan)Field(o, key)!).Ticks;
    private static void Show(IDisposable owner, long tick, bool playing = true) =>
        MediaOwner.GetMethod("Present")!.Invoke(owner, [tick, false, playing, true, null]);
    private static void Rewind(IDisposable owner) => MediaOwner.GetMethod("Rewind")!.Invoke(owner, null);

    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (DisplayServer.GetName() != "headless" || args.Length != 4 || args[0] != "-nosound" || args[1] != "-nojoy")
                throw new ArgumentException("Use --headless --audio-driver Dummy -- -nosound -nojoy ISOLATED_ROOT NEW_JSON");
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", plan => plan);
            var plan = modes.Open(args[2], ["-nosound", "-nojoy"], persist: false);
            var stories = new List<object>();
            foreach (string name in new[] { "logo", "credits" })
                foreach (var action in new[] { StoryboardCommand.SkipScene, StoryboardCommand.Cancel, StoryboardCommand.None })
                    stories.Add(Story(plan, name, action));
            var results = new { clips = new[] { Observe(args[2], "ik_logo"), Observe(args[2], "ik_credits") }, stories };
            using (var output = new FileStream(args[3], FileMode.CreateNew, System.IO.FileAccess.Write))
                JsonSerializer.Serialize(output, results);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error.ToString());
            GetTree().Quit(1);
        }
    }

    private object Story(DesktopStartupPlan startup, string name, StoryboardCommand action)
    {
        var story = ScreenpackStoryboard.Load(startup, $"data/ikemen1/{name}.def")
            ?? throw new InvalidDataException($"Missing stock {name}.");
        // No desktop music object: neither WebM nor the separate credits song opens a sound device.
        var surface = new Control();
        AddChild(surface);
        try
        {
            var host = new GodotScreenpackStoryboard(surface, story, music: null!);
            var state = (StoryboardPlayback)Field(host, "playback")!;
            IDisposable[] Media() => ((System.Collections.IEnumerable)Field(host, "videos")!).Cast<object>()
                .Select(v => (IDisposable)Field(v, "media")!).ToArray();
            var events = new List<object>();
            var previous = Media();
            bool sent = false;
            for (int tick = 0; tick < 4000; ++tick)
            {
                int scene = state.SceneIndex, time = state.Time;
                var command = StoryboardCommand.None;
                if (action != StoryboardCommand.None && previous.Length > 0 && time == 3 && !sent)
                {
                    command = action;
                    sent = true;
                }
                bool active = host.Advance(command);
                var current = Media();
                if (tick == 0 || scene != state.SceneIndex || command != StoryboardCommand.None || !active)
                    events.Add(new
                    {
                        tick, scene, time, active, command = command.ToString(), after = state.SceneIndex,
                        before = previous.Length, now = current.Length,
                        retired = previous.Except(current).Select(m => new
                        {
                            disposed = Flag(m, "disposed"), released = Released(m), elapsed = Ticks(m, "lastFrameTime")
                        }).ToArray()
                    });
                previous = current;
                if (!active) return new { name, action = action.ToString(), sent, events };
            }
            throw new InvalidDataException($"No end for story {name}.");
        }
        finally { surface.Free(); }
    }

    private static bool Released(IDisposable owner) =>
        new[] { "decoder", "next", "nextPixels", "displayPixels", "audio", "voice" }.All(k => Field(owner, k) is null)
        && MediaOwner.GetProperty("Texture", Private)!.GetValue(owner) is null;

    private static object Sample(IDisposable owner, int tick)
    {
        // Time values are signed 100ns units. Do not infer "live" from the last decoded PTS.
        var next = (WebmVideoFrame?)Field(owner, "next");
        return new
        {
            tick, origin = Ticks(owner, "firstFrameTime"), epoch = Ticks(owner, "loopStart"),
            elapsed = Ticks(owner, "lastFrameTime"), duration = Ticks(owner, "lastFrameDuration"),
            nextPts = next?.PresentationTime.Ticks, hasFrame = Flag(owner, "hasFrame"),
            ended = Flag(owner, "ended"), disposed = Flag(owner, "disposed"), released = Released(owner),
            live = Field(owner, "decoder") is not null, buffer = Field(owner, "displayPixels") is not null
        };
    }

    private object Observe(string root, string name)
    {
        var layer = new StoryboardVideoLayer(root, $"video/{name}.webm", default, 0, StoryboardVideoScale.Native, false);
        var data = layer.ReadMedia();
        IDisposable Open(bool loop = false) =>
            (IDisposable)Activator.CreateInstance(MediaOwner, this, layer with { Loop = loop }, null)!;
        using var clip = Open();
        var decoder = (WebmVideoDecoder)Field(clip, "decoder")!;
        bool hasAudio = (bool)typeof(WebmVideoDecoder).GetProperty("HasAudioTrack", Private)!.GetValue(decoder)!;
        if (Flag(clip, "audioEnabled")) throw new InvalidOperationException("No audio sink authorized.");
        var ticks = new List<object>();
        for (int tick = 0; tick < 4000; ++tick)
        {
            Show(clip, tick);
            ticks.Add(Sample(clip, tick));
            if (Flag(clip, "ended")) break;
        }
        if (!Flag(clip, "ended")) throw new InvalidDataException("No terminal cue.");
        Rewind(clip);
        Show(clip, 0);
        var finished = Sample(clip, 0);
        using var second = Open();
        Show(second, 23);
        var seek = Sample(second, 23);
        Show(second, 97, false);
        var pause = Sample(second, 97);
        Rewind(second);
        var reset = Sample(second, 0);
        Show(second, 0);
        var first = Sample(second, 0);
        second.Dispose();
        second.Dispose();
        Rewind(second);
        Show(second, 67);
        var stopped = Sample(second, 67);
        using var repeated = Open(true);
        var wraps = new List<object>();
        // Advance in a jump, then step through the actual wrap (including one lookahead).
        for (int tick = ticks.Count - 5; tick <= ticks.Count + 2; ++tick)
        {
            Show(repeated, tick);
            wraps.Add(Sample(repeated, tick));
        }
        var audio = InspectAudio(data, TimeSpan.FromTicks(Ticks(clip, "firstFrameTime")));
        return new { name, sha256 = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant(),
            hasAudio, audio, ticks, finished, seek, pause, reset, first, stopped, wraps };
    }

    private static object? InspectAudio(byte[] bytes, TimeSpan origin)
    {
        using var audio = (IDisposable?)Cursor.GetMethod("TryOpen", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [bytes, origin]);
        if (audio is null) return null;
        var point = Cursor.BaseType!.GetProperty("WriteHead", Private)!.PropertyType;
        return typeof(DesktopMediaScheduleCheck).GetMethod(nameof(Count), BindingFlags.NonPublic | BindingFlags.Static)!
            .MakeGenericMethod(point).Invoke(null, [audio]);
    }

    private static object Count<T>(IDisposable audio)
    {
        var pull = Cursor.BaseType!.GetMethod("Read", Private)!.CreateDelegate<ReadAudio<T>>(audio);
        var rate = (int)Cursor.GetProperty("SampleRate", Private)!.GetValue(audio)!;
        int samples = 0, nonzero = 0;
        var left = new float[1009];
        var right = new float[1009];
        while (true)
        {
            int n = pull(left, right, out T start);
            if ((long)typeof(T).GetProperty("Frame")!.GetValue(start)! != samples)
                throw new InvalidDataException("Non-contiguous WebM audio cursor.");
            if (n == 0) break;
            for (int i = 0; i < n; ++i)
                if (left[i] != 0 || right[i] != 0) nonzero++;
            samples += n;
            if (samples > 60 * rate) throw new InvalidDataException("Stock audio exceeded one minute.");
        }
        return new { rate, samples, nonzero, afterEnd = pull(left, right, out _) };
    }
}
