using System;
using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

internal readonly record struct GodotScreenpackViewport(float Scale, float ShiftX)
{
    public GodotScreenpackViewport(Vector2 viewport, System.Numerics.Vector2 localSize)
        : this(ScreenScale(viewport) * LocalScale(localSize), HorizontalShift(viewport, localSize)) =>
        PixelsPerVirtualUnit = ScreenScale(viewport);

    private float ShiftY { get; init; }
    public float PixelsPerVirtualUnit { get; private init; }

    public Vector2 At(Vector2 point) => point * Scale + new Vector2(ShiftX, ShiftY);

    public static GodotScreenpackViewport ForAnimation(Vector2 viewport, System.Numerics.Vector2 localSize)
    {
        // Anim.Draw centers in virtual 320×240 space after integer conversion, then scales to pixels.
        float aspect = viewport.X / viewport.Y;
        bool wide = aspect > 320f / 240;
        float gameWidth = wide ? 240 * aspect : 320;
        float gameHeight = wide ? 240 : 320 / aspect;
        float pixels = viewport.Y / gameHeight;
        float localWidth = Math.Min(localSize.X, localSize.Y * 4 / 3);
        int localCenter = (int)(Math.Floor(localSize.X / (localWidth / 320d) - 320) / 2);
        return new(pixels * (320 / localWidth), ((int)(gameWidth - 320) / 2 - localCenter) * pixels)
        {
            ShiftY = (int)(gameHeight - 240) * pixels,
            PixelsPerVirtualUnit = pixels,
        };
    }

    public Rect2 Clip(ScreenpackMenuWindow window) =>
        new(At(new(window.Left, window.Top)), new Vector2(window.Right - window.Left, window.Bottom - window.Top) * Scale);

    // Motif text and animation positions share a centered 320-by-240 virtual coordinate space.
    private static float LocalScale(System.Numerics.Vector2 localSize) =>
        320 / Math.Min(localSize.X, localSize.Y * 4 / 3);

    private static float ScreenScale(Vector2 viewport) => viewport.Y / 240;

    private static float HorizontalShift(Vector2 viewport, System.Numerics.Vector2 localSize)
    {
        float unit = ScreenScale(viewport);
        float localCenter = MathF.Truncate(MathF.Floor(localSize.X * LocalScale(localSize) - 320) / 2);
        return (viewport.X - 320 * unit) / 2 - localCenter * unit;
    }
}
