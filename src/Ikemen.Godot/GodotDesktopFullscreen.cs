using System;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Switches the game window to desktop fullscreen and restores the previous client size.</summary>
public sealed class GodotDesktopFullscreen(Window window, DesktopVideoSettings settings)
{
    private Vector2I windowedSize = new(Math.Max(1, settings.WindowWidth), Math.Max(1, settings.WindowHeight));
    private Vector2I? windowedPosition;

    public void Set(bool enabled)
    {
        var mode = enabled ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;
        if (window.Mode == mode) return;
        if (DisplayServer.GetName() == "headless")
        {
            window.Mode = mode;
            return;
        }

        if (enabled)
        {
            windowedSize = window.Size;
            windowedPosition = window.Position;
            window.Mode = mode;
            Input.MouseMode = Input.MouseModeEnum.Hidden;
            return;
        }

        int screen = DisplayServer.WindowGetCurrentScreen(window.GetWindowId());
        window.Mode = mode;
        window.Borderless = settings.Borderless;
        window.Size = windowedSize;
        // SDL recenters on the current monitor only when WindowCentered is enabled.
        if (settings.CenterWindow)
            window.Position = DisplayServer.ScreenGetPosition(screen)
                + (DisplayServer.ScreenGetSize(screen) - windowedSize) / 2;
        else if (windowedPosition is { } position)
            window.Position = position;
        Input.MouseMode = Input.MouseModeEnum.Visible;
    }
}
