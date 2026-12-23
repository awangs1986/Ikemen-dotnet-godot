using System;
using Godot;
using Ikemen.Core;
using NumericsVector2 = System.Numerics.Vector2;

namespace Ikemen.Godot;

/// <summary>Draws the title footer's authored rectangle and three text sprites.</summary>
internal static class GodotScreenpackMenuFooter
{
    public static void Attach(Control screen, ScreenpackMenuFooter footer, GodotScreenpackText text)
    {
        AttachOverlay(screen, footer.Overlay);
        AttachText(screen, footer.Title, text, "ScreenpackFooterTitle");
        AttachText(screen, footer.Info, text, "ScreenpackFooterInfo");
        AttachText(screen, footer.Version, text, "ScreenpackFooterVersion");
    }

    internal static void AttachOverlay(Control screen, ScreenpackFooterOverlay overlay, string name = "ScreenpackFooterOverlay")
    {
        if (overlay is { SourceAlpha: 255, DestinationAlpha: 0 })
        {
            AddOverlayPass(screen, name, overlay.Layer, () => overlay, SourceColor, additive: false);
            return;
        }

        // FillRect draws source × source alpha plus destination × destination alpha.
        if (overlay.DestinationAlpha < 255)
            AddOverlayPass(screen, name + "Destination", overlay.Layer, () => overlay, DestinationColor, additive: false);
        if (overlay.SourceAlpha > 0)
            AddOverlayPass(screen, name + "Source", overlay.Layer, () => overlay, SourceColor, additive: true);
    }

    internal static Action AttachAnimatedOverlay(Control screen, string name, int layer, Func<ScreenpackFooterOverlay?> sample)
    {
        var destination = AddOverlayPass(screen, name + "Destination", layer, sample, DestinationColor, additive: false);
        var source = AddOverlayPass(screen, name + "Source", layer, sample, SourceColor, additive: true);
        return destination.QueueRedraw + (Action)source.QueueRedraw;
    }

    private static Color SourceColor(ScreenpackFooterOverlay overlay) =>
        Color.Color8(overlay.Red, overlay.Green, overlay.Blue, overlay.SourceAlpha);

    private static Color DestinationColor(ScreenpackFooterOverlay overlay) =>
        Color.Color8(0, 0, 0, (byte)(255 - overlay.DestinationAlpha));

    private static Control AddOverlayPass(Control screen, string name, int layer, Func<ScreenpackFooterOverlay?> sample,
        Func<ScreenpackFooterOverlay, Color> tint, bool additive)
    {
        var canvas = AddControl(screen, name, DrawLayer(layer));
        if (additive)
        {
            CanvasItemMaterial? material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
            canvas.Material = material;
            canvas.TreeExiting += () =>
            {
                if (GodotObject.IsInstanceValid(canvas)) canvas.Material = null;
                var owned = material;
                material = null;
                owned?.Dispose();
            };
        }
        canvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        canvas.Resized += canvas.QueueRedraw;
        WatchViewport(canvas, canvas.QueueRedraw);
        canvas.Draw += () =>
        {
            if (sample() is not { } rectangle) return;
            var color = tint(rectangle);
            if (color.A == 0) return;
            var window = Bounds(screen, rectangle.LocalSize, rectangle.Window, isOverlay: true);
            if (window.HasArea()) canvas.DrawRect(window, color);
        };
        return canvas;
    }

    internal static Action? AttachText(Control screen, ScreenpackFooterText caption, GodotScreenpackText text,
        string name, Func<string?>? overrideContent = null)
    {
        var style = caption.Style;
        if ((caption.Text.Length == 0 && overrideContent is null) || style.Font.IsDisabled || style.Scale.X == 0 || style.Scale.Y == 0)
            return null;

        var clip = AddControl(screen, name, DrawLayer(style.Layer));
        clip.ClipContents = true;
        var canvas = AddControl(clip, "Glyphs");
        bool smoothBitmap = style.BitmapLinearSampling && text.IsBitmap(style);
        canvas.TextureFilter = smoothBitmap ? CanvasItem.TextureFilterEnum.Linear : CanvasItem.TextureFilterEnum.Nearest;
        if (smoothBitmap)
        {
            ShaderMaterial? material = GodotScreenpackText.CreateFilteredBitmapMaterial();
            canvas.Material = material;
            canvas.TreeExiting += () =>
            {
                if (GodotObject.IsInstanceValid(canvas)) canvas.Material = null;
                var owned = material;
                material = null;
                if (owned is null) return;
                var shader = owned.Shader;
                owned.Shader = null;
                shader?.Dispose();
                owned.Dispose();
            };
        }
        canvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        canvas.Draw += () =>
        {
            var coordinates = new GodotScreenpackViewport(screen.Size, style.LocalSize);
            text.Draw(canvas, style, overrideContent?.Invoke() ?? caption.Text,
                coordinates.At(Vector2.Zero) - clip.Position, coordinates.Scale);
        };
        screen.Resized += Refresh;
        WatchViewport(clip, Refresh);
        Refresh();
        return canvas.QueueRedraw;

        void Refresh()
        {
            var window = Bounds(screen, style.LocalSize, style.Window);
            clip.Position = window.Position;
            clip.Size = window.Size;
            clip.Visible = window.HasArea();
            canvas.QueueRedraw();
        }
    }

    private static Rect2 Bounds(Control screen, NumericsVector2 localSize, ScreenpackMenuWindow? window, bool isOverlay = false)
    {
        var visible = new Rect2(Vector2.Zero, screen.Size);
        if (window is not { } bounds) return visible;
        if (!visible.HasArea()) return default;
        Vector2 stretch = screen.GetViewport().GetStretchTransform().Scale.Abs();
        Rect2 projected;
        if (isOverlay)
            projected = ProjectOverlay(visible.Size * stretch, localSize, bounds);
        else
        {
            var clip = new GodotScreenpackViewport(screen.Size, localSize).Clip(bounds);
            projected = new Rect2(clip.Position * stretch, clip.Size * stretch);
        }
        Vector2 origin = projected.Position;
        Vector2 size = projected.Size;
        var rounded = new Rect2(
            new Vector2(MathF.Truncate(origin.X), MathF.Truncate(origin.Y)) / stretch,
            new Vector2(MathF.Truncate(size.X + 0.5f), MathF.Truncate(size.Y + 0.5f)) / stretch);
        if (isOverlay) rounded = rounded.Abs();
        return rounded.HasArea() ? rounded.Intersection(visible) : default;
    }

    private static Rect2 ProjectOverlay(Vector2 viewport, NumericsVector2 localSize, ScreenpackMenuWindow window)
    {
        // Rect.drawWindow truncates the aspect-space origin after multiplying by pixel scale.
        float aspect = viewport.X / viewport.Y;
        bool wide = aspect > 320f / 240;
        var gameSize = wide ? new Vector2(240 * aspect, 240) : new Vector2(320, 320 / aspect);
        Vector2 pixelScale = viewport / gameSize;
        float localWidth = Math.Min(localSize.X, localSize.Y * 4 / 3);
        float localScale = localWidth / 320;
        float offsetX = (int)(Math.Floor(localSize.X / (localWidth / 320d) - 320) / 2);
        var position = new Vector2(
            window.Left / localScale - offsetX + (gameSize.X - 320) / 2,
            window.Top / localScale + (gameSize.Y - 240));
        var size = new Vector2(window.Right - window.Left, window.Bottom - window.Top) / localScale;
        return new Rect2(position * pixelScale, size * pixelScale);
    }

    private static void WatchViewport(Control canvas, Action refresh)
    {
        var viewport = canvas.GetViewport();
        viewport.SizeChanged += refresh;
        canvas.TreeExiting += () => viewport.SizeChanged -= refresh;
    }

    // BG0, menu elements and BG1 already map to Z -1, 0 and 1.
    private static int DrawLayer(int layer) => layer < 0 ? -2 : Math.Min(layer, 2);

    private static Control AddControl(Control parent, string name, int layer = 0)
    {
        var control = new Control { Name = name, ZIndex = layer, MouseFilter = Control.MouseFilterEnum.Ignore };
        parent.AddChild(control);
        return control;
    }
}
