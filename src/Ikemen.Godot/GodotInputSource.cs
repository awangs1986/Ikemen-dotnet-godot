using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Reads player input using the desktop profile or a consumer's InputMap actions.</summary>
public sealed class GodotInputSource
{
    private readonly record struct InputProfile(
        (InputBits Bit, StringName Action)[] Actions,
        (InputBits Bit, DesktopKeyboardKey Key)[] Keyboard,
        DesktopGamepadProfile Gamepad);

    private InputProfile[] profiles;
    private HashSet<DesktopKeyboardKey>? virtualHeld;
    private readonly Dictionary<(int Device, JoyAxis Axis), float> previousAxes = new();
    private ulong motionId;
    private float previousMotion;

    public GodotInputSource() : this(DefaultInputBindings.UseJoypadForNewSources) { }

    internal GodotInputSource(bool useJoypad) : this(2)
    {
        for (int i = 0; i < profiles.Length; i++)
        {
            var gamepad = useJoypad ? new(i, []) : DesktopGamepadProfile.Disabled;
            profiles[i] = new(ReadActionNames(i + 1, useJoypad), [], gamepad);
        }
    }

    internal GodotInputSource(int playerCount)
    {
        profiles = new InputProfile[playerCount];
        Array.Fill(profiles, new([], [], DesktopGamepadProfile.Disabled));
    }

    /// <summary>Number of one-based input profiles captured by this source.</summary>
    public int PlayerCount => profiles.Length;

    /// <summary>Reloads the desktop bindings and player count without replacing the live input source.</summary>
    public void ReloadDesktopProfiles(DesktopStartupPlan startup)
    {
        // A Players change can run inside FlushBufferedEvents. Keep the keys sent on this
        // frame so the next sample releases them, even when the new bindings differ.
        profiles = DefaultInputBindings.CreateSource(startup).profiles;
    }

    internal void SetGamepadProfile(int player, DesktopGamepadProfile gamepad) =>
        profiles[player - 1] = profiles[player - 1] with { Gamepad = gamepad };

    /// <summary>Save the previous analog value before routing one event through the desktop menus.</summary>
    public void ObserveController(InputEvent input)
    {
        if (input is not InputEventJoypadMotion motion) return;
        var key = (motion.Device, motion.Axis);
        previousMotion = previousAxes.GetValueOrDefault(key);
        previousAxes[key] = motion.AxisValue;
        motionId = motion.GetInstanceId();
    }

    internal void SetKeyboardProfile(int player, (InputBits, DesktopKeyboardKey)[] keyboard) =>
        profiles[player - 1] = profiles[player - 1] with { Keyboard = keyboard };

    /// <summary>Routes acceptance input through the configured desktop keyboard bindings.</summary>
    public void ApplyVirtualKeyboard(InputBits first, InputBits second)
    {
        var next = new HashSet<DesktopKeyboardKey>();
        for (int player = 0; player < Math.Min(2, profiles.Length); player++)
        {
            var buttons = player == 0 ? first : second;
            foreach (var (bit, key) in profiles[player].Keyboard)
                if ((buttons & bit) != 0) next.Add(key);
        }
        var previous = virtualHeld ?? new HashSet<DesktopKeyboardKey>();
        virtualHeld = next;
        foreach (var key in previous)
            if (!next.Contains(key)) Send(key, false);
        foreach (var key in next)
            if (!previous.Contains(key)) Send(key, true);
        Input.FlushBufferedEvents();

        static void Send(DesktopKeyboardKey key, bool pressed)
        {
            using var input = new InputEventKey
            {
                Keycode = key.Code, PhysicalKeycode = key.Code, Location = key.Location, Pressed = pressed
            };
            Input.ParseInputEvent(input);
        }
    }

    /// <summary>Records sided modifier events before the host consumes them.</summary>
    public static void ObserveKeyboard(InputEvent input) => DesktopKeyboardKey.Observe(input);

    public static void ReleaseKeyboardModifiers() => DesktopKeyboardKey.ClearModifiers();

    public static string ActionName(int player, InputBits bit) =>
        $"ikemen_p{player}_{bit.ToString().ToLowerInvariant()}";

    public TwoPlayerInputFrame Sample(long tick)
    {
        var first = SamplePlayer(1);
        var second = SamplePlayer(2);
        return new(tick, first.Buttons, second.Buttons) { Analog1 = first.Analog, Analog2 = second.Analog };
    }

    /// <summary>Samples the buttons and axes for a one-based input profile. An unavailable slot is neutral.</summary>
    public (InputBits Buttons, PlayerAnalogInput Analog) SamplePlayer(int player)
    {
        if (player <= 0 || player > PlayerCount) return default;
        var profile = profiles[player - 1];
        return (ReadBits(profile), ReadAnalog(profile.Gamepad.Device));
    }

    /// <summary>Samples local menu inputs, including the optional left-stick direction overlay.</summary>
    public TwoPlayerInputFrame SampleMenu(long tick)
    {
        var first = SampleMenuPlayer(1);
        var second = SampleMenuPlayer(2);
        return new(tick, first.Buttons, second.Buttons) { Analog1 = first.Analog, Analog2 = second.Analog };
    }

    /// <summary>Samples a local menu controller without changing its battle mappings.</summary>
    public (InputBits Buttons, PlayerAnalogInput Analog) SampleMenuPlayer(int player)
    {
        var (buttons, analog) = SamplePlayer(player);
        if (player > 0 && player <= PlayerCount && profiles[player - 1].Gamepad.MenuStickThreshold is { } threshold)
            buttons |= analog.MenuDirections(threshold);
        return (buttons, analog);
    }

    /// <summary>Matches a press against the first two local input profiles.</summary>
    public bool MatchesPress(InputEvent input, InputBits alternatives, bool allowEcho = false) =>
        MatchesPress(1, input, alternatives, allowEcho) || MatchesPress(2, input, alternatives, allowEcho);

    /// <summary>Matches a press from any configured local input profile.</summary>
    public bool MatchesAnyPress(InputEvent input, InputBits alternatives, bool allowEcho = false)
    {
        for (int player = 1; player <= PlayerCount; player++)
            if (MatchesPress(player, input, alternatives, allowEcho)) return true;
        return false;
    }

    public bool MatchesPress(int player, InputEvent input, InputBits alternatives, bool allowEcho = false)
    {
        if (player <= 0 || player > PlayerCount) return false;
        var profile = profiles[player - 1];
        foreach (var (bit, action) in profile.Actions)
            if ((alternatives & bit) != 0 && input.IsActionPressed(action, allowEcho)) return true;
        if (input is not InputEventJoypadMotion && (!input.IsPressed() || (!allowEcho && input.IsEcho()))) return false;
        if (input is InputEventKey key)
        {
            foreach (var (bit, keyboard) in profile.Keyboard)
                if ((alternatives & bit) != 0 && keyboard.Matches(key)) return true;
        }
        else if (input is InputEventJoypadButton or InputEventJoypadMotion)
        {
            var gamepad = profile.Gamepad;
            if (input.Device != gamepad.Device || gamepad.Device < 0) return false;
            float previous = input is InputEventJoypadMotion && input.GetInstanceId() == motionId ? previousMotion : 0;
            foreach (var binding in gamepad.Bindings)
                if ((alternatives & binding.Bit) != 0 && binding.Matches(input, previous)) return true;
            if (input is InputEventJoypadMotion motion && gamepad.MenuStickThreshold is { } threshold)
            {
                var direction = DesktopGamepadBinding.MenuAxisDirection(motion.Axis,
                    DesktopGamepadBinding.QuantizeAxis(motion.AxisValue), threshold);
                var priorDirection = DesktopGamepadBinding.MenuAxisDirection(motion.Axis,
                    DesktopGamepadBinding.QuantizeAxis(previous), threshold);
                if ((alternatives & direction) != 0 && direction != priorDirection) return true;
            }
        }
        return false;
    }

    private static (InputBits, StringName)[] ReadActionNames(int player, bool useJoypad)
    {
        var actions = new List<(InputBits, StringName)>();
        foreach (var bit in Enum.GetValues<InputBits>())
        {
            if (bit == InputBits.None)
            {
                continue;
            }

            var action = new StringName(useJoypad ? ActionName(player, bit) : DefaultInputBindings.NonJoypadActionName(player, bit));
            if (InputMap.HasAction(action))
            {
                actions.Add((bit, action));
            }
            else
            {
                action.Dispose();
            }
        }

        return actions.ToArray();
    }

    private static InputBits ReadBits(InputProfile profile)
    {
        var bits = InputBits.None;
        foreach (var (bit, action) in profile.Actions)
            if (Input.IsActionPressed(action)) bits |= bit;
        foreach (var (bit, key) in profile.Keyboard)
            if (key.IsHeld) bits |= bit;
        var gamepad = profile.Gamepad;
        if (gamepad.Device >= 0)
            foreach (var binding in gamepad.Bindings)
                if (binding.IsHeld(gamepad.Device)) bits |= binding.Bit;
        return bits;
    }

    private static PlayerAnalogInput ReadAnalog(int device)
    {
        if (device < 0) return default;
        return new(Axis(JoyAxis.LeftX), Axis(JoyAxis.LeftY), Axis(JoyAxis.RightX), Axis(JoyAxis.RightY),
            Axis(JoyAxis.TriggerLeft), Axis(JoyAxis.TriggerRight));

        sbyte Axis(JoyAxis axis) => DesktopGamepadBinding.QuantizeAxis(Input.GetJoyAxis(device, axis));
    }
}
