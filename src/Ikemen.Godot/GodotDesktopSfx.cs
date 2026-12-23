using System.Runtime.CompilerServices;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Owns the optional native sound-effects mixer for one desktop scene.</summary>
public static class GodotDesktopSfx
{
    private static readonly ConditionalWeakTable<Node, Route> Routes = new();
    private static readonly StringName EffectType = "IkemenSfxEffect";
    private static readonly StringName Configure = "configure";
    private static readonly StringName Master = "Master";

    /// <summary>Routes this host's sound effects through the native mixer when it is installed.</summary>
    public static void Attach(Node host, DesktopConfiguration settings)
    {
        if (Routes.TryGetValue(host, out var existing))
        {
            existing.Apply(settings);
            return;
        }
        if (!ClassDB.ClassExists(EffectType) || !ClassDB.CanInstantiate(EffectType)) return;
        var instance = ClassDB.Instantiate(EffectType).AsGodotObject();
        if (instance is not AudioEffect effect || !effect.HasMethod(Configure))
        {
            instance?.Dispose();
            return;
        }

        // The original mixer keeps processing zero samples between cues. A tiny
        // silent WAV keeps Godot's dedicated bus active without replaying audio.
        const int frames = 256;
        var silence = new AudioStreamWav
        {
            Format = AudioStreamWav.FormatEnum.Format16Bits, Stereo = true,
            MixRate = (int)AudioServer.GetMixRate(), Data = new byte[frames * 4],
            LoopMode = AudioStreamWav.LoopModeEnum.Forward, LoopBegin = 0, LoopEnd = frames,
        };
        var name = new StringName($"Ikemen SFX {host.GetInstanceId()}");
        var pilot = new AudioStreamPlayer
        {
            Name = "SoundMixerClock", Bus = name, Stream = silence,
            ProcessMode = Node.ProcessModeEnum.Always, PlaybackType = AudioServer.PlaybackType.Stream,
        };
        var route = new Route(name, effect, pilot);
        route.Apply(settings);
        AudioServer.AddBus();
        int bus = AudioServer.BusCount - 1;
        AudioServer.SetBusName(bus, route.Bus);
        AudioServer.SetBusSend(bus, Master);
        AudioServer.AddBusEffect(bus, effect);
        Routes.Add(host, route);
        host.AddChild(pilot);
        pilot.Play();
        host.TreeExiting += Release;

        void Release()
        {
            host.TreeExiting -= Release;
            Routes.Remove(host);
            route.StopClock();
            int index = AudioServer.GetBusIndex(route.Bus);
            if (index > 0) AudioServer.RemoveBus(index);
            silence.Dispose();
            effect.Dispose();
            route.Bus.Dispose();
        }
    }

    /// <summary>Applies live volume and Audio Ducking settings to the host's sound-effects mixer.</summary>
    public static void Refresh(Node host, DesktopConfiguration settings) => Find(host)?.Apply(settings);

    /// <summary>Determines whether this desktop game owns an active native sound-effects route.</summary>
    public static bool HasMixer(Node host) => Find(host) is not null;

    /// <summary>Stops the silent mixer clock before the game loop exits, allowing Godot to retire its playback.</summary>
    public static bool StopMixerClock(Node host) => Find(host)?.StopClock() == true;

    internal static StringName? BusFor(Node host) => Find(host)?.Bus;

    private static Route? Find(Node host)
    {
        for (Node? ancestor = host; ancestor is not null; ancestor = ancestor.GetParent())
            if (Routes.TryGetValue(ancestor, out var route)) return route;
        return null;
    }

    private sealed record Route(StringName Bus, AudioEffect Effect, AudioStreamPlayer Clock)
    {
        public void Apply(DesktopConfiguration settings) =>
            Effect.Call(Configure, settings.AudioDucking, settings.SoundMixerGain, (int)AudioServer.GetMixRate());

        public bool StopClock()
        {
            if (!GodotObject.IsInstanceValid(Clock) || Clock.Stream is null) return false;
            Clock.Stop();
            Clock.Stream = null;
            return true;
        }
    }
}
