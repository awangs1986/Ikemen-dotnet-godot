using Godot;
using Ikemen.Core;

namespace Ikemen.Godot;

/// <summary>Paints an authored fade over a complete viewport or fight area.</summary>
public sealed class GodotScreenpackFade
{
    private readonly Node2D canvas = new() { Name = "ScreenpackFade" };
    private readonly Node2D color = new() { Name = "ScreenpackFadeColor" };
    private readonly GodotScreenpackSprite? sprites;
    private readonly System.Numerics.Vector2 localSize;
    private ScreenpackFadeStyle style;
    private Vector2 size;
    private byte alpha;
    private int? animationTick;

    public GodotScreenpackFade(Node parent, int depth, GodotScreenpackSprite? sprites,
        System.Numerics.Vector2 animationLocalSize)
    {
        this.sprites = sprites;
        localSize = animationLocalSize;
        canvas.ZIndex = depth;
        canvas.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        parent.AddChild(canvas);
        canvas.Draw += Draw;
        canvas.AddChild(color);
        var material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        color.Material = material;
        color.TreeExiting += material.Dispose;
        color.Draw += DrawColor;
    }

    public int AnimationLength(int action) => action < 0 ? 0 : sprites?.AnimationLength(action) ?? 0;

    public void Present(ScreenpackFadeStyle style, byte alpha, int? animationTick, Vector2 size)
    {
        if ((this.style, this.alpha, this.animationTick, this.size) == (style, alpha, animationTick, size)) return;
        (this.style, this.alpha, this.animationTick, this.size) = (style, alpha, animationTick, size);
        canvas.QueueRedraw();
        color.QueueRedraw();
    }

    public void Clear() => Present(default, 0, null, size);

    private void Draw()
    {
        if (size.X <= 0 || size.Y <= 0) return;
        if (animationTick is { } tick)
        {
            var coordinates = style.AnimationLocalSize;
            if (coordinates.X <= 0 || coordinates.Y <= 0) coordinates = localSize;
            var viewport = GodotScreenpackViewport.ForAnimation(size, coordinates);
            sprites?.DrawAnimation(canvas, style.Animation, viewport.At(Vector2.Zero), viewport.Scale, tick);
        }
        else if (alpha > 0)
        {
            canvas.DrawRect(new(Vector2.Zero, size), alpha == 255
                ? Color.Color8(style.Red, style.Green, style.Blue) : Color.Color8(0, 0, 0, alpha));
        }
    }

    private void DrawColor()
    {
        if (size.X <= 0 || size.Y <= 0 || animationTick is not null || alpha is 0 or 255 ||
            (style.Red | style.Green | style.Blue) == 0) return;

        // FillRect scales the destination and adds the fade color in separate 8-bit blend passes.
        color.DrawRect(new(Vector2.Zero, size), Color.Color8(style.Red, style.Green, style.Blue, alpha));
    }
}
