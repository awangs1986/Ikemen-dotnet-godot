using System.Collections.Generic;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Draws the Screenpack's loading and ready artwork over a VS or waiting screen.</summary>
public sealed class GodotScreenpackVersusLoading
{
    public enum State { Loading, Ready, Waiting }

    private readonly Dictionary<State, Control[]> layers = new();
    private State? current;
    private int tick;

    public GodotScreenpackVersusLoading(Control surface, DesktopStartupPlan startup, ScreenpackVersusLayout layout,
        GodotScreenpackSprite sprites)
    {
        var fonts = new GodotScreenpackText(startup);
        var projection = new GodotScreenpackProjection();
        surface.TreeExiting += () =>
        {
            projection.Dispose();
            fonts.Dispose();
        };
        Add(State.Loading, layout.Loading);
        Add(State.Ready, layout.Loaded);
        Add(State.Waiting, layout.LoadingWait);

        void Add(State state, ScreenpackVersusLoadingArtwork? art)
        {
            if (art is null) return;
            var views = new List<Control>();
            var picture = art.Sprite;
            if (picture.Sprite.Animation >= 0 || picture.Sprite.Group >= 0)
                views.Add(GodotScreenpackCanvas.Add(surface, surface, picture.Window, picture.LocalSize, picture.Layer,
                    (canvas, origin) =>
                    {
                        var viewport = new GodotScreenpackViewport(surface.Size, picture.LocalSize);
                        sprites.DrawLayer(projection, canvas, picture.Sprite, viewport.At(Vector2.Zero) - origin,
                            viewport.Scale, tick);
                    }));
            var style = art.Text;
            if (!style.Font.IsDisabled && art.Caption.Length > 0)
                views.Add(GodotScreenpackCanvas.Add(surface, surface, style.Window, style.LocalSize, style.Layer,
                    (canvas, origin) =>
                    {
                        var viewport = new GodotScreenpackViewport(surface.Size, style.LocalSize);
                        fonts.Draw(canvas, style, art.Caption, viewport.At(Vector2.Zero) - origin, viewport.Scale);
                    }));
            foreach (var view in views)
            {
                view.Name = "VersusLoad" + state;
                view.Hide();
            }
            layers.Add(state, views.ToArray());
        }
    }

    public void Present(State state)
    {
        if (current != state)
        {
            if (current is { } previous && layers.TryGetValue(previous, out var hidden))
                foreach (var layer in hidden) layer.Hide();
            current = state;
            tick = 0;
        }
        if (layers.TryGetValue(state, out var visible))
            foreach (var layer in visible)
            {
                layer.Show();
                layer.QueueRedraw();
            }
        tick++;
    }
}
