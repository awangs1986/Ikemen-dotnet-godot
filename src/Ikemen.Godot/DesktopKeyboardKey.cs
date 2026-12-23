// Ikemen GO v1.0.0 input_sdl.go: KeyToStringLUT and StringToKey.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using Godot;

namespace Ikemen.Godot;

internal readonly record struct DesktopKeyboardKey(Key Code, KeyLocation Location = KeyLocation.Unspecified)
{
    private static readonly HashSet<DesktopKeyboardKey> HeldModifiers = [];

    public static DesktopKeyboardKey Parse(string name)
    {
        if (name is [>= 'a' and <= 'z' and var letter]) return new((Key)((int)Key.A + letter - 'a'));
        if (name is [>= '0' and <= '9' and var digit]) return new((Key)((int)Key.Key0 + digit - '0'));
        if (name is ['K', 'P', '_', >= '0' and <= '9' and var keypad]) return new((Key)((int)Key.Kp0 + keypad - '0'));
        if (name.Length is 2 or 3 && name[0] == 'F'
            && int.TryParse(name.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out int function)
            && function is >= 1 and <= 24 && name[1] != '0')
            return new((Key)((int)Key.F1 + function - 1));

        // Godot has no independent keycode for SDL KP_EQUALS.
        return Named.GetValueOrDefault(name);
    }

    internal static string? NameOf(InputEventKey input)
    {
        int code = (int)input.Keycode;
        if (input.Keycode is >= Key.A and <= Key.Z) return ((char)('a' + code - (int)Key.A)).ToString();
        if (input.Keycode is >= Key.Key0 and <= Key.Key9) return ((char)('0' + code - (int)Key.Key0)).ToString();
        if (input.Keycode is >= Key.Kp0 and <= Key.Kp9) return "KP_" + (code - (int)Key.Kp0).ToString(CultureInfo.InvariantCulture);
        if (input.Keycode is >= Key.F1 and <= Key.F24) return "F" + (code - (int)Key.F1 + 1).ToString(CultureInfo.InvariantCulture);
        var location = input.Keycode is Key.Ctrl or Key.Shift or Key.Alt or Key.Meta ? input.Location : KeyLocation.Unspecified;
        return Names.GetValueOrDefault(new(input.Keycode, location));
    }

    private static readonly Dictionary<string, DesktopKeyboardKey> Named = new(StringComparer.Ordinal)
    {
        ["RETURN"] = new(Key.Enter),
        ["ESCAPE"] = new(Key.Escape),
        ["BACKSPACE"] = new(Key.Backspace),
        ["TAB"] = new(Key.Tab),
        ["SPACE"] = new(Key.Space),
        ["QUOTE"] = new(Key.Apostrophe),
        ["COMMA"] = new(Key.Comma),
        ["MINUS"] = new(Key.Minus),
        ["PERIOD"] = new(Key.Period),
        ["SLASH"] = new(Key.Slash),
        ["SEMICOLON"] = new(Key.Semicolon),
        ["EQUALS"] = new(Key.Equal),
        ["LBRACKET"] = new(Key.Bracketleft),
        ["BACKSLASH"] = new(Key.Backslash),
        ["RBRACKET"] = new(Key.Bracketright),
        ["BACKQUOTE"] = new(Key.Quoteleft),
        ["CAPSLOCK"] = new(Key.Capslock),
        ["PRINTSCREEN"] = new(Key.Print),
        ["SCROLLLOCK"] = new(Key.Scrolllock),
        ["PAUSE"] = new(Key.Pause),
        ["INSERT"] = new(Key.Insert),
        ["HOME"] = new(Key.Home),
        ["PAGEUP"] = new(Key.Pageup),
        ["DELETE"] = new(Key.Delete),
        ["END"] = new(Key.End),
        ["PAGEDOWN"] = new(Key.Pagedown),
        ["RIGHT"] = new(Key.Right),
        ["LEFT"] = new(Key.Left),
        ["DOWN"] = new(Key.Down),
        ["UP"] = new(Key.Up),
        ["NUMLOCKCLEAR"] = new(Key.Numlock),
        ["KP_DIVIDE"] = new(Key.KpDivide),
        ["KP_MULTIPLY"] = new(Key.KpMultiply),
        ["KP_MINUS"] = new(Key.KpSubtract),
        ["KP_PLUS"] = new(Key.KpAdd),
        ["KP_ENTER"] = new(Key.KpEnter),
        ["KP_PERIOD"] = new(Key.KpPeriod),
        ["MENU"] = new(Key.Menu),
        ["LCTRL"] = new(Key.Ctrl, KeyLocation.Left),
        ["RCTRL"] = new(Key.Ctrl, KeyLocation.Right),
        ["LSHIFT"] = new(Key.Shift, KeyLocation.Left),
        ["RSHIFT"] = new(Key.Shift, KeyLocation.Right),
        ["LALT"] = new(Key.Alt, KeyLocation.Left),
        ["RALT"] = new(Key.Alt, KeyLocation.Right),
        ["LGUI"] = new(Key.Meta, KeyLocation.Left),
        ["RGUI"] = new(Key.Meta, KeyLocation.Right),
    };

    private static readonly Dictionary<DesktopKeyboardKey, string> Names = InvertNames();

    private static Dictionary<DesktopKeyboardKey, string> InvertNames()
    {
        var names = new Dictionary<DesktopKeyboardKey, string>();
        foreach (var (name, key) in Named) names.Add(key, name);
        return names;
    }

    public bool Matches(InputEventKey input) => Code == input.Keycode &&
        (Location == KeyLocation.Unspecified || Location == input.Location);

    public bool IsHeld => Location == KeyLocation.Unspecified ? Input.IsKeyPressed(Code) : HeldModifiers.Contains(this);

    public static void Observe(InputEvent input)
    {
        // Godot's InputMap and aggregate key state match a modifier without its location.
        if (input is not InputEventKey key || key.Location == KeyLocation.Unspecified
            || key.Keycode is not (Key.Ctrl or Key.Shift or Key.Alt or Key.Meta))
            return;
        var binding = new DesktopKeyboardKey(key.Keycode, key.Location);
        if (key.Pressed) HeldModifiers.Add(binding);
        else HeldModifiers.Remove(binding);
    }

    public static void ClearModifiers() => HeldModifiers.Clear();
}
