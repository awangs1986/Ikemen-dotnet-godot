using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Routes logical match vibration requests to the local player's configured Godot joypad.</summary>
public sealed class GodotForceFeedback : IDisposable
{
    private readonly ForceFeedbackTimeline timeline = new();
    private readonly DesktopConfiguration configuration;
    private readonly IReadOnlyDictionary<int, int> profilesBySlot;
    private readonly HashSet<int> used = new();

    public GodotForceFeedback(DesktopConfiguration configuration, int firstProfile, int secondProfile)
        : this(configuration, new Dictionary<int, int> { [1] = firstProfile, [2] = secondProfile }) { }

    public GodotForceFeedback(DesktopConfiguration configuration, IReadOnlyDictionary<int, int> profilesBySlot)
    {
        this.configuration = configuration;
        this.profilesBySlot = new Dictionary<int, int>(profilesBySlot);
    }

    public void Present(CombatFrame frame)
    {
        // Legacy state belongs to the remapped player, not a physical pad. Multiple profiles can
        // use the same pad with different RumbleOn flags or independent envelopes.
        foreach (var pulse in timeline.Advance(frame.ForceFeedback, ResolveProfile))
        {
            int profile = pulse.Device;
            if (configuration.JoypadInputDevice(profile) is not int device ||
                configuration.JoypadRumbleProfile(profile) is not { RumbleEnabled: true } ||
                !Input.GetConnectedJoypads().Contains(device)) continue;
            used.Add(device);
            if (pulse.Ticks == 0 || (pulse.Low == 0 && pulse.High == 0)) Input.StopJoyVibration(device);
            else
            {
                // SDL uses ceil(1000/60) and adds half of that frame as the normal-speed buffer.
                uint milliseconds = unchecked(pulse.Ticks * 17 + 8);
                if (milliseconds == 0) Input.StopJoyVibration(device);
                else Input.StartJoyVibration(device, pulse.High / 65535f, pulse.Low / 65535f, milliseconds / 1000f);
            }
        }
    }

    private int? ResolveProfile(int slot) =>
        profilesBySlot.TryGetValue(slot, out int profile) && profile > 0 ? profile : null;

    public void Dispose()
    {
        foreach (int device in used) Input.StopJoyVibration(device);
        used.Clear();
    }
}
