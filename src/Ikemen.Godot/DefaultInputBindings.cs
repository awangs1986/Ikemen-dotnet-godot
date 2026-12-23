using System;
using System.Globalization;
using System.Linq;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Supplies the desktop keyboard profile and preserves the sample InputMap API.</summary>
public static class DefaultInputBindings
{
    private static readonly (InputBits Bit, Key Player1, Key Player2, JoyButton Joypad)[] Bindings =
    [
        (InputBits.Up, Key.W, Key.Up, JoyButton.DpadUp),
        (InputBits.Down, Key.S, Key.Down, JoyButton.DpadDown),
        (InputBits.Left, Key.A, Key.Left, JoyButton.DpadLeft),
        (InputBits.Right, Key.D, Key.Right, JoyButton.DpadRight),
        (InputBits.A, Key.F, Key.J, JoyButton.A),
        (InputBits.B, Key.G, Key.K, JoyButton.B),
        (InputBits.C, Key.H, Key.L, JoyButton.RightShoulder),
        (InputBits.X, Key.R, Key.U, JoyButton.X),
        (InputBits.Y, Key.T, Key.I, JoyButton.Y),
        (InputBits.Z, Key.Y, Key.O, JoyButton.LeftShoulder),
        (InputBits.S, Key.Tab, Key.Enter, JoyButton.Start),
        (InputBits.D, Key.Q, Key.N, JoyButton.LeftStick),
        (InputBits.W, Key.E, Key.M, JoyButton.RightStick),
        (InputBits.M, Key.Space, Key.Slash, JoyButton.Back),
    ];

    // Compatibility for consumers using Register(policy) followed by new GodotInputSource().
    // Each source captures its policy once. Explicitly created sources do not change that default.
    internal static bool UseJoypadForNewSources { get; private set; } = true;

    public static GodotInputSource CreateSource(bool useJoypad = true)
    {
        EnsureBindings();
        return new GodotInputSource(useJoypad);
    }

    /// <summary>Captures the desktop game's effective input profiles for its configured player count.</summary>
    public static GodotInputSource CreateSource(DesktopStartupPlan startup)
    {
        ArgumentNullException.ThrowIfNull(startup);
        string configured = startup.Configuration.GetValue("Config", "Players");
        int playerCount = int.TryParse(configured, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
            ? Math.Clamp(count, 1, 8)
            : 2;
        var source = new GodotInputSource(playerCount);
        RefreshDesktop(source, startup);
        return source;
    }

    public static void RefreshDesktop(GodotInputSource source, DesktopStartupPlan startup)
    {
        RefreshKeyboard(source, startup);
        RefreshGamepad(source, startup);
    }

    internal static void RefreshGamepad(GodotInputSource source, DesktopStartupPlan startup)
    {
        for (int player = 1; player <= source.PlayerCount; player++)
            source.SetGamepadProfile(player, ReadGamepad(startup, player));
    }

    internal static void RefreshKeyboard(GodotInputSource source, DesktopStartupPlan startup)
    {
        for (int player = 1; player <= source.PlayerCount; player++)
            source.SetKeyboardProfile(player, ReadKeys(startup, player));
    }

    private static (InputBits Bit, DesktopKeyboardKey Key)[] ReadKeys(DesktopStartupPlan startup, int player) =>
        !startup.Configuration.IsKeyboardInputEnabled(player) ? [] :
        Bindings.Select(binding => (binding.Bit, Key: DesktopKeyboardKey.Parse(
            startup.Configuration.GetValue($"Keys_P{player}", Field(binding.Bit)))))
        .Where(binding => binding.Key.Code != Key.None).ToArray();

    private static DesktopGamepadProfile ReadGamepad(DesktopStartupPlan startup, int player)
    {
        var configuration = startup.Configuration;
        if (!startup.JoystickEnabled || configuration.JoypadInputDevice(player) is not { } device)
            return DesktopGamepadProfile.Disabled;
        string section = $"Joystick_P{player}";
        var thresholds = configuration.ControllerSensitivity;
        // The original assigns its ordinal pad index when a joystick profile is absent.
        if (!configuration.TryGetValue(section, "Joystick", out _) &&
            !configuration.TryGetValue(section, "GUID", out _) &&
            !configuration.TryGetValue(section, "RumbleOn", out _) &&
            !Bindings.Any(binding => configuration.TryGetValue(section, Field(binding.Bit), out _)))
            return new(player - 1, [], thresholds.Stick);

        var bindings = Bindings.Select(binding => DesktopGamepadBinding.Create(binding.Bit,
            configuration.GetValue(section, Field(binding.Bit)), thresholds))
            .Where(binding => binding.Bit != InputBits.None).ToArray();
        return new(device, bindings, thresholds.Stick);
    }

    private static string Field(InputBits bit) => bit switch
    {
        InputBits.S => "start",
        InputBits.M => "menu",
        _ => bit.ToString().ToLowerInvariant(),
    };

    public static void Register(bool useJoypad = true)
    {
        EnsureBindings();
        UseJoypadForNewSources = useJoypad;
    }

    private static void EnsureBindings()
    {
        foreach (var (bit, player1, player2, joypad) in Bindings)
        {
            Bind(1, bit, player1, joypad);
            Bind(2, bit, player2, joypad);
        }
    }

    internal static string NonJoypadActionName(int player, InputBits bit) =>
        GodotInputSource.ActionName(player, bit) + "_no_joypad";

    private static void Bind(int player, InputBits bit, Key key, JoyButton button)
    {
        using var action = new StringName(GodotInputSource.ActionName(player, bit));
        if (!InputMap.HasAction(action))
        {
            InputMap.AddAction(action);
            using var keyboard = new InputEventKey { PhysicalKeycode = key };
            InputMap.ActionAddEvent(action, keyboard);
            using var joypad = new InputEventJoypadButton { Device = player - 1, ButtonIndex = button };
            InputMap.ActionAddEvent(action, joypad);
        }

        // Godot keeps one physical action map per process. Mirror the game's non-joypad
        // bindings under another name so one match's policy never erases another's bindings.
        using var filtered = new StringName(NonJoypadActionName(player, bit));
        if (!InputMap.HasAction(filtered))
            InputMap.AddAction(filtered, InputMap.ActionGetDeadzone(action));
        foreach (var mapped in InputMap.ActionGetEvents(action))
            if (mapped is not (InputEventJoypadButton or InputEventJoypadMotion) && !InputMap.ActionHasEvent(filtered, mapped))
                InputMap.ActionAddEvent(filtered, mapped);
        foreach (var mapped in InputMap.ActionGetEvents(filtered))
            if (mapped is InputEventJoypadButton or InputEventJoypadMotion || !InputMap.ActionHasEvent(action, mapped))
                InputMap.ActionEraseEvent(filtered, mapped);
    }
}
