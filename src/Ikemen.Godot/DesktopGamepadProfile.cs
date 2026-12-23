// Ikemen GO v1.0.0 input.go GetJoystickState and input_sdl.go ButtonToStringLUT.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

internal readonly record struct DesktopGamepadBinding(InputBits Bit, JoyButton? Button, JoyAxis? Axis = null,
    int Direction = 1, float Threshold = .5f)
{
    // Original polling prioritizes stick movement, then triggers, then the last held SDL button.
    private static readonly string[] CapturePriority =
    [
        "RS_Y+", "RS_Y-", "RS_X+", "RS_X-", "LS_Y+", "LS_Y-", "LS_X+", "LS_X-", "LT", "RT",
        "DP_R", "DP_L", "DP_D", "DP_U", "RB", "LB", "RS", "LS", "START", "HOME", "BACK",
        "Y", "X", "B", "A",
    ];

    internal static string? ReadCapture(int device, float stickThreshold)
    {
        foreach (string token in CapturePriority)
            if (Create(InputBits.A, token, (stickThreshold, 0)).IsHeld(device)) return token;
        return null;
    }

    internal static string ReadGuid(int device)
    {
        string guid = Input.GetJoyGuid(device);
        return guid.Length == 32
            ? "03000000" + guid[8..12] + "0000" + guid[16..20] + "0000" + guid[24..28] + "0000"
            : "";
    }

    internal bool IsHeld(int device) => Button is { } button ? Input.IsJoyButtonPressed(device, button)
        : Axis is { } axis && AxisPressed(Input.GetJoyAxis(device, axis));

    internal bool Matches(InputEvent input, float previous) => input switch
    {
        InputEventJoypadButton button => Button == button.ButtonIndex && button.Pressed,
        InputEventJoypadMotion motion => Axis == motion.Axis && AxisPressed(motion.AxisValue) && !AxisPressed(previous),
        _ => false,
    };

    private bool AxisPressed(float value)
    {
        int sample = QuantizeAxis(value);
        float normalized = sample / (sample < 0 ? 128f : 127f);
        if (Direction < 0 && normalized >= 0) return false;
        return normalized * Direction > Threshold;
    }

    internal static sbyte QuantizeAxis(float value) =>
        (sbyte)(System.Math.Clamp(value, -1f, 1f) * (value < 0 ? 128f : 127f));

    // input.go CommandList.InputUpdate: UI readers also accept the left stick,
    // independently of the configured D-pad (or any other directional mapping).
    internal static InputBits MenuAxisDirection(JoyAxis axis, sbyte sample, float threshold)
    {
        float value = sample / (sample < 0 ? 128f : 127f);
        return axis switch
        {
            JoyAxis.LeftX when value > threshold => InputBits.Right,
            JoyAxis.LeftX when value < -threshold => InputBits.Left,
            JoyAxis.LeftY when value > threshold => InputBits.Down,
            JoyAxis.LeftY when value < -threshold => InputBits.Up,
            _ => InputBits.None
        };
    }

    internal static DesktopGamepadBinding Create(InputBits bit, string token, (float Stick, float Trigger) thresholds)
    {
        return token switch
        {
            "A" => ButtonBinding(JoyButton.A), "B" => ButtonBinding(JoyButton.B),
            "X" => ButtonBinding(JoyButton.X), "Y" => ButtonBinding(JoyButton.Y),
            "BACK" => ButtonBinding(JoyButton.Back), "HOME" => ButtonBinding(JoyButton.Guide),
            "START" => ButtonBinding(JoyButton.Start), "LS" => ButtonBinding(JoyButton.LeftStick),
            "RS" => ButtonBinding(JoyButton.RightStick), "LB" => ButtonBinding(JoyButton.LeftShoulder),
            "RB" => ButtonBinding(JoyButton.RightShoulder),
            "DP_U" => ButtonBinding(JoyButton.DpadUp), "DP_D" => ButtonBinding(JoyButton.DpadDown),
            "DP_L" => ButtonBinding(JoyButton.DpadLeft), "DP_R" => ButtonBinding(JoyButton.DpadRight),
            "LS_X-" => Stick(JoyAxis.LeftX, -1), "LS_X+" => Stick(JoyAxis.LeftX, 1),
            "LS_Y-" => Stick(JoyAxis.LeftY, -1), "LS_Y+" => Stick(JoyAxis.LeftY, 1),
            "RS_X-" => Stick(JoyAxis.RightX, -1), "RS_X+" => Stick(JoyAxis.RightX, 1),
            "RS_Y-" => Stick(JoyAxis.RightY, -1), "RS_Y+" => Stick(JoyAxis.RightY, 1),
            "LT" => new(bit, null, JoyAxis.TriggerLeft, Threshold: thresholds.Trigger),
            "RT" => new(bit, null, JoyAxis.TriggerRight, Threshold: thresholds.Trigger),
            _ => default,
        };

        DesktopGamepadBinding ButtonBinding(JoyButton button) => new(bit, button);
        DesktopGamepadBinding Stick(JoyAxis axis, int direction) => new(bit, null, axis, direction, thresholds.Stick);
    }
}

internal readonly record struct DesktopGamepadProfile(int Device, DesktopGamepadBinding[] Bindings,
    float? MenuStickThreshold = null)
{
    internal static DesktopGamepadProfile Disabled => new(-1, []);
}
