// Ikemen GO v1.0.0 input.go OnKeyPressed and image.go captureScreen.
using System;
using System.Globalization;
using System.IO;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Saves the rendered desktop client image on the original F12 shortcut.</summary>
public sealed class GodotDesktopScreenshots(DesktopStartupPlan startup)
{
    private int captureNumber;

    public void ObserveInput(InputEvent input, Viewport viewport)
    {
        if (input is not InputEventKey { Keycode: Key.F12, Pressed: true, Echo: false } ||
            DisplayServer.GetName() == "headless")
            return;

        try
        {
            Capture(viewport);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            GD.PushWarning($"Unable to save screenshot: {error.Message}");
        }
    }

    private void Capture(Viewport viewport)
    {
        var config = startup.Configuration;
        var configuredFolder = config.GetValue("Config", "ScreenshotFolder");
        string folder = configuredFolder.Length == 0 ? startup.ContentRoot
            : Path.GetFullPath(configuredFolder, startup.ContentRoot);
        if (!Directory.Exists(folder))
            return;

        string title = config.GetValue("Config", "WindowTitle");
        foreach (char character in "<>:\"/\\|?*")
            title = title.Replace(character, '_');
        title = title.Trim().Replace(' ', '_');
        if (title.Length == 0) title = "ikemen";

        for (int slot = captureNumber; slot < 999; slot++)
        {
            string path = Path.Combine(folder, title + slot.ToString("D3", CultureInfo.InvariantCulture) + ".png");
            if (File.Exists(path) || Directory.Exists(path)) continue;
            using var image = viewport.GetTexture().GetImage();
            if (image is null || image.IsEmpty())
                return;

            image.Convert(Image.Format.Rgb8);
            byte[] png = EncodeClient(viewport, image);
            if (png.Length == 0) return;
            using var file = new FileStream(path, FileMode.CreateNew, System.IO.FileAccess.Write);
            file.Write(png);
            captureNumber = slot;
            return;
        }
    }

    private byte[] EncodeClient(Viewport viewport, Image image)
    {
        var source = image.GetSize();
        if (viewport is not Window window || window.Size == source || window.Size.X < 1 || window.Size.Y < 1)
            return image.SavePngToBuffer();

        var client = window.Size;
        var drawn = client;
        if (window.ContentScaleAspect == Window.ContentScaleAspectEnum.Keep)
        {
            double scale = Math.Min((double)client.X / source.X, (double)client.Y / source.Y);
            drawn = new(Math.Clamp((int)Math.Round(source.X * scale), 1, client.X),
                Math.Clamp((int)Math.Round(source.Y * scale), 1, client.Y));
        }
        if (source != drawn)
        {
            bool linear = new DesktopGameplayOptions(startup).Get(DesktopGameplayOption.WindowScaleMode) != 0;
            image.Resize(drawn.X, drawn.Y, linear ? Image.Interpolation.Bilinear : Image.Interpolation.Nearest);
        }
        if (drawn == client) return image.SavePngToBuffer();

        // The window inserts its bars after drawing the viewport texture.
        using var padded = Image.CreateEmpty(client.X, client.Y, false, Image.Format.Rgb8);
        padded.Fill(Colors.Black);
        padded.BlitRect(image, new Rect2I(Vector2I.Zero, drawn), (client - drawn) / 2);
        return padded.SavePngToBuffer();
    }
}
