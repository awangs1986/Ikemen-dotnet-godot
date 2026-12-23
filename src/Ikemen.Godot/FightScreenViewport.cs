// Ikemen GO v1.0.0 fightscreen.go: FightScreen.setScale, Layout.calcLBRect and calcBarFillRect.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using Godot;
using Ikemen.Core;
using Ikemen.Core.States;

namespace Ikemen.Godot;

internal readonly struct FightScreenViewport
{
    public float Scale { get; }
    public float LayoutScale { get; }
    public Rect2 Screen { get; }
    public FighterPaletteEffect? AllPalette { get; }
    private readonly float originX, windowScale;

    public FightScreenViewport(System.Numerics.Vector2 local, Vector2 size, FighterPaletteEffect? allPalette = null)
    {
        Screen = new(Vector2.Zero, size);
        AllPalette = allPalette;
        float aspect = size.X / size.Y;
        windowScale = size.X / local.X;
        float widthAtFourByThree = Math.Min(local.X, local.Y * 4 / 3);
        float widthAtFightAspect = Math.Min(local.X, local.Y * aspect);
        float screenScale = size.Y / 240;
        LayoutScale = 320 / widthAtFourByThree * (widthAtFightAspect / local.X);
        Scale = LayoutScale * screenScale;
        originX = (widthAtFourByThree - widthAtFightAspect) / (2 * widthAtFourByThree) * 320 * screenScale
            + (size.X - 320 * screenScale) / 2;
    }

    public Vector2 At(Vector2 point) => point * Scale + new Vector2(originX, 0);

    public Rect2 Window(ScreenpackMenuWindow? source) => source is { } bounds
        ? new((int)(bounds.Left * windowScale), (int)(bounds.Top * windowScale),
            (int)((bounds.Right - bounds.Left) * windowScale), (int)((bounds.Bottom - bounds.Top) * windowScale))
        : Screen;

    public Rect2 FillWindow(Vector2 position, FightLifeBarRange horizontal, FightLifeBarRange vertical, float fill)
    {
        var anchor = At(position);
        var (x, width) = FillRange(anchor.X, horizontal, Screen.Size.X, fill);
        var (y, height) = FillRange(anchor.Y, vertical, Screen.Size.Y, fill);
        return new(x, y, width, height);
    }

    private (float Start, float Length) FillRange(float position, FightLifeBarRange range, float viewportLength, float fill)
    {
        if (!range.IsActive) return (0, viewportLength);
        float min = Math.Min(range.Start, range.End), max = Math.Max(range.Start, range.End);
        int length = (int)((max - min + 1) * Scale * fill + .5f);
        return range.Start <= range.End
            ? ((int)(position + min * Scale + .5f), length)
            : ((int)(position + (max + 1) * Scale + .5f) - length, length);
    }
}
