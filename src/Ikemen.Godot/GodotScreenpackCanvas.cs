using System;
using Godot;
using Ikemen.Core;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

internal static class GodotScreenpackCanvas
{
    public static Control Add(Control surface, Control parent, ScreenpackMenuWindow? clip,
        MotifVector localSize, int layer, Action<Control, Vector2> draw)
    {
        var plane = new Control { ZIndex = Math.Clamp(layer, -4095, 4095), MouseFilter = Control.MouseFilterEnum.Ignore };
        parent.AddChild(plane);
        Control canvas = plane;
        if (clip is { } bounds)
        {
            plane.ClipContents = true;
            canvas = new Control { MouseFilter = Control.MouseFilterEnum.Ignore };
            plane.AddChild(canvas);
            surface.Resized += ResizeClip;
            canvas.TreeExiting += () =>
            {
                if (GodotObject.IsInstanceValid(surface)) surface.Resized -= ResizeClip;
            };
            ResizeClip();

            void ResizeClip()
            {
                var viewport = new GodotScreenpackViewport(surface.Size, localSize);
                var area = viewport.Clip(bounds).Intersection(new(Vector2.Zero, surface.Size));
                plane.Position = area.Position;
                plane.Size = area.Size;
                plane.Visible = area.HasArea();
                canvas.QueueRedraw();
            }
        }
        else canvas.Resized += canvas.QueueRedraw;

        canvas.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        canvas.TextureFilter = CanvasItem.TextureFilterEnum.Nearest;
        canvas.Draw += () => draw(canvas, plane.Position);
        return canvas;
    }
}
