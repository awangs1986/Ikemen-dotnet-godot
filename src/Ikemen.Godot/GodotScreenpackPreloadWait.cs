using System;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Displays the motif's animation and caption while selection assets are still loading.</summary>
public sealed class GodotScreenpackPreloadWait : IDisposable
{
    private readonly ColorRect surface;
    private int tick;

    public GodotScreenpackPreloadWait(Node host, ScreenpackAssets assets, ScreenpackLoadingWait layout)
    {
        surface = new() { Name = "DesktopPreloadWait", Color = Colors.Black, MouseFilter = Control.MouseFilterEnum.Ignore };
        host.AddChild(surface);
        surface.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var sprites = new GodotScreenpackSprite(assets);
        surface.Draw += () =>
        {
            var coordinates = new GodotScreenpackViewport(surface.Size, layout.Caption.Style.LocalSize);
            sprites.Draw(surface, layout.Artwork, coordinates.At(Vector2.Zero), coordinates.Scale, tick);
        };
        GodotScreenpackMenuFooter.AttachText(surface, layout.Caption, new(assets.Startup), "ScreenpackPreloadCaption");
    }

    public void Advance()
    {
        tick++;
        surface.QueueRedraw();
    }

    public void Dispose()
    {
        surface.Hide();
        surface.QueueFree();
    }
}
