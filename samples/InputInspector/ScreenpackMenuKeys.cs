using System;
using Ikemen.Core;
using Ikemen.Godot;

internal sealed record ScreenpackMenuKeys(InputBits Next, InputBits Previous, InputBits Done,
    InputBits Cancel, InputBits Add, InputBits Subtract, InputBits Hiscore = InputBits.None)
{
    public static ScreenpackMenuKeys Load(DesktopStartupPlan startup, string section, string? inheritedSection = null)
    {
        // Ikemen GO v1.0.0 defaultMotif.ini, [Title Info] and [Option Info].
        bool title = section == "Title Info";
        return new(Read("next", title ? "D, R" : "D"), Read("previous", title ? "U, L" : "U"),
            Read("done", "a, b, c, x, y, z, s"), Read("cancel", "m"),
            Read("add", title ? "" : "R"), Read("subtract", title ? "" : "L"), Read("hiscore", title ? "s" : ""));

        InputBits Read(string command, string defaults)
        {
            string key = $"menu.{command}.key";
            var motif = startup.Motif;
            // f_replay passes only navigation through replay_info to f_menuCommonCalc.
            // Its uiRawInput accepts digital directions spelled as left-stick tokens.
            bool replayDirection = section == ScreenpackReplayMenu.Section && command is ("next" or "previous");
            return TryRead(section, out var raw) || inheritedSection is not null && TryRead(inheritedSection, out raw)
                ? ParseBindings(raw, replayDirection) : ParseMask(defaults);

            bool TryRead(string source, out string rawValue) =>
                motif.TryGetValue($"{startup.Language}.{source}", key, out rawValue)
                || motif.TryGetValue(source, key, out rawValue);
        }
    }

    internal static GodotScreenpackKeyboardMenu OpenKeyboard(GodotScreenpackMenu view, DesktopStartupPlan startup,
        GodotInputSource devices, ScreenpackMenuItem item, Action changed, Action closed)
    {
        var theme = new ScreenpackKeyboardMenu(startup, item.Label, joystick: item.Id == "gamepad");
        var options = Load(startup, "Option Info");
        view.PlayConfirm(item.Id);
        return view.OpenKeyboard(devices, theme,
            new(ParseMask(theme.NextKeys), ParseMask(theme.PreviousKeys), ParseMask(theme.DoneKeys),
                options.Cancel, options.Add, options.Subtract), changed, closed);
    }

    internal static string ReadValue(DesktopStartupPlan startup, string section, string key)
    {
        string localized = startup.Motif.GetValue($"{startup.Language}.{section}", key);
        return localized.Length == 0 ? startup.Motif.GetValue(section, key) : localized;
    }

    internal static InputBits ReadMask(DesktopStartupPlan startup, string section, string key) =>
        ParseMask(ReadValue(startup, section, key));

    internal static InputBits ParseMask(string keys) => ParseBindings(keys, replayDirection: false);

    private static InputBits ParseBindings(string keys, bool replayDirection)
    {
        var mask = InputBits.None;
        foreach (var token in keys.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
            mask |= token switch
            {
                "LS_Y-" when replayDirection => InputBits.Up,
                "LS_Y+" when replayDirection => InputBits.Down,
                "LS_X-" when replayDirection => InputBits.Left,
                "LS_X+" when replayDirection => InputBits.Right,
                "U" => InputBits.Up, "D" => InputBits.Down, "L" or "B" => InputBits.Left, "R" or "F" => InputBits.Right,
                "a" => InputBits.A, "b" => InputBits.B, "c" => InputBits.C, "x" => InputBits.X, "y" => InputBits.Y,
                "z" => InputBits.Z, "s" => InputBits.S, "d" => InputBits.D, "w" => InputBits.W, "m" => InputBits.M,
                _ => InputBits.None
            };
        return mask;
    }
}
