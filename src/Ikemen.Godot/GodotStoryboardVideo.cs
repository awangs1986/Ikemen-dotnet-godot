using System;
using Godot;
using Ikemen.Core;
using LocalSize = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>Places a background video on its storyboard plane.</summary>
internal sealed class GodotStoryboardVideo : IDisposable
{
    private readonly Control surface;
    private readonly StoryboardVideoLayer layer;
    private readonly StoryboardBackgroundPlayback playback;
    private readonly LocalSize localSize;
    private readonly TextureRect view;
    private readonly GodotBackgroundVideo media;

    public GodotStoryboardVideo(Control surface, StoryboardVideoLayer layer, StoryboardBackgroundPlayback playback,
        LocalSize localSize, DesktopStartupPlan? startup)
    {
        this.surface = surface;
        this.layer = layer;
        this.playback = playback;
        this.localSize = localSize;
        media = new(surface, layer, startup);
        view = new()
        {
            Name = "StoryboardVideo",
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            TextureFilter = CanvasItem.TextureFilterEnum.Linear,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.PremultAlpha },
        };
        surface.AddChild(view);
        surface.Resized += Layout;
    }

    public void Advance()
    {
        playback.Advance();
        Show();
    }

    public void Show()
    {
        view.Visible = playback.Visible && playback.Enabled;
        media.Present(playback.MediaTicks, view.Visible, playback.Enabled);
        if (ReferenceEquals(view.Texture, media.Texture)) return;
        view.Texture = media.Texture;
        Layout();
    }

    private void Layout()
    {
        if (media.Texture is not { } texture || surface.Size.X <= 0 || surface.Size.Y <= 0) return;
        var viewport = GodotScreenpackViewport.ForAnimation(surface.Size, localSize);
        view.Position = viewport.At(new(layer.Start.X, layer.Start.Y));
        view.Size = texture.GetSize() * viewport.Scale;
    }

    public void Dispose()
    {
        surface.Resized -= Layout;
        view.Texture = null;
        media.Dispose();
    }
}
