using Godot;
using Ikemen.Core;
using Ikemen.Samples;
using Ikemen.Core.Combat;

/// <summary>Desktop debug settings that can carry across local matches.</summary>
internal sealed class DesktopFightDebugState
{
    internal DesktopDebugClipboardSelection Clipboard { get; } = new();
    private bool collisionDisplay;
    private bool wireframeDisplay;
    private float acceleration = 1;

    internal bool HideHud { get; private set; }
    internal bool? MaximumPowerOverride { get; private set; }

    internal DesktopFightDebugState(DesktopStartupPlan startup) =>
        HideHud = startup.CommandLine.ContainsKey("-togglelifebars");

    internal bool ToggleHud() => HideHud = !HideHud;

    internal void ToggleMaximumPower(FightingMatch match)
    {
        bool enabled = !match.MaximumPower;
        match.SetDebugMaximumPower(enabled);
        MaximumPowerOverride = enabled;
    }

    internal void ShowHud() => HideHud = false;

    internal void ResetAcceleration() => acceleration = 1;

    internal void ApplyAcceleration(FightingMatch match, DesktopMatchClock clock, int baseRate)
    {
        if (acceleration != 1) clock.SetLogicRate(match.SetDebugAcceleration(acceleration, baseRate));
    }

    internal void ChangeSpeed(FightingMatch match, DesktopMatchClock clock, int baseRate, double? adjustment)
    {
        // debug.lua performs the addition as a Lua number. setAccel stores the result as float32.
        acceleration = adjustment is { } delta
            ? (float)System.Math.Max(.01, acceleration + delta)
            : acceleration >= 4 ? .25f : acceleration * 2;
        clock.SetLogicRate(match.SetDebugAcceleration(acceleration, baseRate));
    }

    // debug.lua routes the visual switches through debugModeAllowed, not AllowDebugKeys.
    internal bool HandleDisplayInput(SpriteDuelPresentation view, InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false, CtrlPressed: true,
                AltPressed: false, ShiftPressed: false, MetaPressed: false } key) return false;
        switch (key.Keycode == Key.None ? key.PhysicalKeycode : key.Keycode)
        {
            case Key.C:
                view.SetDebugCollisions(collisionDisplay = !collisionDisplay);
                return true;
            case Key.W:
                view.SetDebugWireframe(wireframeDisplay = !wireframeDisplay);
                return true;
            default:
                return false;
        }
    }

    internal void DisableDisplay()
    {
        // runMatch clears the collision/clipboard switches but preserves the wireframe flag.
        Clipboard.Hide();
        collisionDisplay = false;
    }

    internal void ApplyDisplay(SpriteDuelPresentation view)
    {
        view.SetDebugWireframe(wireframeDisplay);
        view.SetDebugCollisions(collisionDisplay);
    }
}
