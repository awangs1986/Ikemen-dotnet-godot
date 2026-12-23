using System;
using System.Globalization;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Applies the desktop startup plan to a Godot root window.</summary>
public static class GodotDesktopBootstrap
{
    public static DesktopStartupPlan Start(Window window, string contentRoot, string[] arguments, bool persist)
    {
        var plan = DesktopStartup.Load(contentRoot, arguments, persist, ReadStartupLocale());
        ApplyWindow(window, plan);
        return plan;
    }

    public static string ReadStartupLocale()
    {
        if (OperatingSystem.IsLinux())
        {
            // A malformed process locale can make .NET recursively fail while initializing its
            // error strings. The game still resolves its own language from the original env values.
            string? locale = System.Environment.GetEnvironmentVariable("LC_ALL");
            if (string.IsNullOrEmpty(locale))
                locale = System.Environment.GetEnvironmentVariable("LANG");
            if (!string.IsNullOrEmpty(locale) &&
                (locale[0] is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z') ||
                 !string.Equals(locale, locale.Trim(), StringComparison.Ordinal)))
            {
                CultureInfo.DefaultThreadCurrentCulture ??= CultureInfo.InvariantCulture;
                CultureInfo.DefaultThreadCurrentUICulture ??= CultureInfo.InvariantCulture;
            }
        }
        return DesktopStartup.DetectSystemLocale(OS.GetLocale());
    }

    public static void ApplyWindow(Window window, DesktopStartupPlan plan)
    {
        var video = plan.Video;
        // The launcher continues with a zero or negative game axis. Godot accepts zero to disable scaling.
        window.ContentScaleSize = new Vector2I(Math.Max(0, video.GameWidth), Math.Max(0, video.GameHeight));
        window.ContentScaleMode = Window.ContentScaleModeEnum.CanvasItems;
        SetKeepAspect(window, video.KeepAspect);
        SetMsaa(window, video.Msaa);
        window.Title = plan.Configuration.GetValue("Config", "WindowTitle");
        window.Borderless = video.Borderless;
        window.Unresizable = false;
        window.Mode = video.Fullscreen ? Window.ModeEnum.Fullscreen : Window.ModeEnum.Windowed;
        Engine.MaxFps = DesktopGameplayOptions.InterfaceRenderFramerate;

        if (DisplayServer.GetName() == "headless")
            return;

        SetVSync(window, video.VSync);
        if (video.Fullscreen)
        {
            Input.MouseMode = Input.MouseModeEnum.Hidden;
            return;
        }

        Input.MouseMode = Input.MouseModeEnum.Visible;
        // SDL positions using the original request, then creates a window at least one pixel on each axis.
        var requestedSize = new Vector2I(video.WindowWidth, video.WindowHeight);
        window.MinSize = Vector2I.Zero;
        window.Size = new Vector2I(Math.Max(1, requestedSize.X), Math.Max(1, requestedSize.Y));
        var isX11 = DisplayServer.GetName() == "X11";
        if (!video.CenterWindow && !isX11)
            return;

        var windowId = window.GetWindowId();
        var screen = isX11 ? DisplayServer.GetPrimaryScreen() : DisplayServer.WindowGetCurrentScreen(windowId);
        var position = DisplayServer.ScreenGetPosition(screen)
            + (DisplayServer.ScreenGetSize(screen) - requestedSize) / 2;
        // SDL centers the frame at creation. WindowCentered adds a second move that centers its client area.
        if (!video.CenterWindow && !video.Borderless)
            position += DisplayServer.WindowGetPosition(windowId) - window.GetPositionWithDecorations();
        window.Position = position;
    }

    public static void SetKeepAspect(Window window, bool enabled) => window.ContentScaleAspect =
        enabled ? Window.ContentScaleAspectEnum.Keep : Window.ContentScaleAspectEnum.Ignore;

    public static Viewport.Msaa ToGodotMsaa(int samples) => samples switch
    {
        >= 8 => Viewport.Msaa.Msaa8X,
        >= 4 => Viewport.Msaa.Msaa4X,
        >= 2 => Viewport.Msaa.Msaa2X,
        _ => Viewport.Msaa.Disabled,
    };

    public static void SetMsaa(Viewport viewport, int samples)
    {
        var msaa = ToGodotMsaa(samples);
        viewport.Msaa2D = msaa;
        viewport.Msaa3D = msaa;
    }

    public static void SetVSync(Window window, bool enabled)
    {
        if (DisplayServer.GetName() == "headless") return;
        var mode = enabled ? DisplayServer.VSyncMode.Enabled : DisplayServer.VSyncMode.Disabled;
        DisplayServer.WindowSetVsyncMode(mode, window.GetWindowId());
    }
}
