// Ikemen GO v1.0.0 input.go: debug-only shortcuts and external/script/debug.lua.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Applies the desktop debug-only shortcuts to one live local fight.</summary>
public sealed class GodotFightDebugKeys(DesktopGameplayOptions options, FightingMatch match, Window window, Action toggleHud,
    Action? toggleMaximumPower)
{
    public GodotFightDebugKeys(DesktopGameplayOptions options, FightingMatch match, Window window, Action toggleHud)
        : this(options, match, window, toggleHud, null) { }

    /// <summary>A null adjustment requests the stock doubling cycle.</summary>
    public Action<double?>? ChangeSpeed { get; init; }

    /// <summary>Playback shortcuts are registered with DebugKey=false in the stock game.</summary>
    public Action<FightPlaybackCommand>? Playback { get; init; }

    /// <summary>Ctrl+Alt+1 through 9. Keypad digits are separate keys.</summary>
    public Action<int>? TogglePlayer { get; init; }

    /// <summary>Closes the active pause menu when a hotkey invokes closeMenu() (debug.lua:40,115).</summary>
    public Action? CloseMenu { get; init; }

    /// <summary>Overrides the default Shift+F4 reload action when the host coordinates reload and menu close.</summary>
    public Func<bool>? Reload { get; init; }

    /// <summary>
    /// Handles only the DebugKeys-gated Shift+F4 reload shortcut (debug.lua:40).
    /// Upstream input.go:135-141 evaluates shortcuts regardless of pause state.
    /// </summary>
    public bool HandleReloadInput(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false, MetaPressed: false,
                AltPressed: false, CtrlPressed: false, ShiftPressed: true } key)
            return false;
        var code = key.Keycode == Key.None ? key.PhysicalKeycode : key.Keycode;
        if (code != Key.F4 || options.Get(DesktopGameplayOption.DebugKeys) == 0)
            return false;
        return TriggerReload();
    }

    private bool TriggerReload()
    {
        bool accepted = Reload is not null ? Reload() : match.RequestDebugReload();
        if (accepted) CloseMenu?.Invoke();
        return accepted;
    }

    public bool HandleInput(InputEvent input)
    {
        if (input is not InputEventKey { Pressed: true, Echo: false, MetaPressed: false } key)
            return false;

        var code = key.Keycode == Key.None ? key.PhysicalKeycode : key.Keycode;
        if (key.AltPressed)
        {
            if (!key.CtrlPressed || key.ShiftPressed || code is < Key.Key1 or > Key.Key9 ||
                TogglePlayer is null || options.Get(DesktopGameplayOption.DebugKeys) == 0) return false;
            TogglePlayer((int)code - (int)Key.Key0);
            return true;
        }
        if (!key.CtrlPressed && !key.ShiftPressed && Playback is { } playback)
        {
            switch (code)
            {
                case Key.Pause: playback(FightPlaybackCommand.Pause); return true;
                case Key.Scrolllock: playback(FightPlaybackCommand.Step); return true;
                case Key.F10: playback(FightPlaybackCommand.Save); return true;
                case Key.F9: playback(FightPlaybackCommand.Load); return true;
            }
        }
        if (options.Get(DesktopGameplayOption.DebugKeys) == 0) return false;
        switch (code, key.CtrlPressed, key.ShiftPressed)
        {
            case (Key.S, true, false) when ChangeSpeed is not null:
                ChangeSpeed(null);
                break;
            case (Key.KpAdd or Key.KpSubtract, true, false) when ChangeSpeed is not null:
                ChangeSpeed(code == Key.KpAdd ? .01 : -.01);
                break;
            case (Key.F1, var control, false):
                match.SetDebugLife(0, side: control ? 1 : 2);
                break;
            case (Key.F2, false, false):
                match.SetDebugLife(1);
                break;
            case (Key.F2, true, false):
                match.SetDebugLife(1, side: 1);
                break;
            case (Key.F2, false, true):
                match.SetDebugLife(1, side: 2);
                break;
            case (Key.F3, false, false):
                match.FillDebugMeters();
                break;
            case (Key.F3, true, true):
                if (toggleMaximumPower is null) match.SetDebugMaximumPower(!match.MaximumPower);
                else toggleMaximumPower();
                break;
            case (Key.F4, false, false):
                return match.RequestDebugRoundReset();
            case (Key.F4, false, true):
                return TriggerReload();
            case (Key.F5, false, false):
                match.ExpireDebugTimer();
                break;
            case (Key.F8, false, false):
                match.ClearDebugConsole();
                break;
            case (Key.Space, false, false):
                match.RefillDebugMatch();
                break;
            case (Key.I, true, false):
                match.RequestDebugStanding();
                break;
            case (Key.L, true, false):
                toggleHud();
                break;
            case (Key.V, true, false):
                options.ToggleDebugVSync();
                GodotDesktopBootstrap.SetVSync(window, options.Get(DesktopGameplayOption.VSync) != 0);
                break;
            default:
                return false;
        }

        return true;
    }
}
