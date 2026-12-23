using System;

namespace Ikemen.Core;

internal enum BackgroundVisibilityAction { Visible, Enable }

internal sealed record StoryboardBackgroundControl(BackgroundVisibilityAction Action, int Start, int End, int Loop,
    bool Value, int[] Targets)
{
    internal bool Affects(int id) => Targets is [-1] || id >= 0 && Array.IndexOf(Targets, id) >= 0;

    internal bool AppliesAt(long tick)
    {
        if (Start < 0 || tick < Start || Loop >= 0 && Start >= Loop) return false;
        return Loop > 0 ? (tick - Start) % Loop <= Math.Min(End, Loop) - Start : tick <= End;
    }
}

/// <summary>Persistent BGCtrl gates and enabled time for one layer of a storyboard background.</summary>
public sealed class StoryboardBackgroundPlayback
{
    private readonly StoryboardBackgroundControl[] controls;
    private long tick;

    public StoryboardBackgroundPlayback() : this([]) { }

    internal StoryboardBackgroundPlayback(StoryboardBackgroundControl[] controls)
    {
        this.controls = controls;
        ApplyControls();
    }

    public bool Visible { get; private set; } = true;
    public bool Enabled { get; private set; } = true;
    public bool HasControls => controls.Length != 0;
    public long MediaTicks { get; private set; }

    public void Advance()
    {
        // The preceding interval ran under the previous tick's enable state.
        if (Enabled) MediaTicks++;
        tick++;
        ApplyControls();
    }

    private void ApplyControls()
    {
        foreach (var control in controls)
        {
            if (!control.AppliesAt(tick)) continue;
            if (control.Action == BackgroundVisibilityAction.Visible) Visible = control.Value;
            else Enabled = control.Value;
        }
    }
}
