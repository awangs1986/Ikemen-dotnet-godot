using Godot;
using Ikemen.Godot;

/// <summary>Lets the audio server retire stopped playbacks before quitting the desktop game.</summary>
internal static class DesktopExit
{
    private static readonly StringName Quitting = "_ikemen_desktop_quitting";

    public static async void Quit(Node host, int status = 0, bool drainPlayback = false)
    {
        var tree = host.GetTree();
        if (tree.HasMeta(Quitting)) return;
        tree.SetMeta(Quitting, true);
        if (GodotDesktopSfx.StopMixerClock(host) || drainPlayback)
        {
            ulong stoppedAt = Time.GetTicksUsec();
            // Wait synchronously for two real AudioServer mix-clock resets
            // (GetTimeSinceLastMix drops) without burning --disable-render-loop
            // frames toward --quit-after before the audio thread finishes mixing.
            const ulong maximumWaitMicroseconds = 500_000;
            double previousSince = AudioServer.GetTimeSinceLastMix();
            int mixesObserved = 0;
            while (Time.GetTicksUsec() - stoppedAt < maximumWaitMicroseconds)
            {
                OS.DelayMsec(10);
                double since = AudioServer.GetTimeSinceLastMix();
                if (since < previousSince)
                {
                    mixesObserved++;
                    if (mixesObserved >= 2) break;
                }
                previousSince = since;
            }
            if (!GodotObject.IsInstanceValid(host) || !host.IsInsideTree()) return;
            for (int settle = 0; settle < 2; settle++)
            {
                await host.ToSignal(tree, SceneTree.SignalName.ProcessFrame);
                if (!GodotObject.IsInstanceValid(host) || !host.IsInsideTree()) return;
            }
        }
        tree.Quit(status);
    }
}
