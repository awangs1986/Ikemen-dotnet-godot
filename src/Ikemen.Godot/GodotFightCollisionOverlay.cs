// Ikemen GO v1.0.0 char.go DebugClsn.Add/draw and system.go drawTop.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

/// <summary>Draws the current collision layers above the fight fade, with additive color and no sprite interpolation.</summary>
public sealed class GodotFightCollisionOverlay
{
    private readonly Node2D layer = new()
    {
        Name = "DebugCollisionLayer", ZIndex = GodotFightDrawOrder.RoundFade + 2,
        Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add }
    };
    private readonly List<ColorRect> pool = new();

    public GodotFightCollisionOverlay(Node parent) => parent.AddChild(layer);

    public void Hide() => layer.Hide();

    public void Present(IReadOnlyList<DebugCollisionBox> boxes, CombatFrame frame, float center, float ground, float scale)
    {
        // Char.cueDebugDraw uses the gameplay camera, not the scripted draw zoom, depth or shake.
        layer.Position = new(center - (frame.ViewLeft + frame.ViewRight) * .5f * frame.CameraScale * scale,
            ground - frame.CameraY * scale);
        layer.Scale = Vector2.One * frame.CameraScale * scale;
        layer.Show();
        int used = 0;
        foreach (var box in boxes)
        {
            var t = box.Transform;
            var b = box.Local;
            float sx = t.ScaleX * t.Facing, sy = t.ScaleY;
            float x1 = b.Left * sx, x2 = b.Right * sx, y1 = b.Top * sy, y2 = b.Bottom * sy;
            if (x1 == x2 || y1 == y2) continue;
            if (pool.Count == used)
            {
                var rect = new ColorRect { MouseFilter = Control.MouseFilterEnum.Ignore, UseParentMaterial = true };
                layer.AddChild(rect);
                pool.Add(rect);
            }
            var node = pool[used++];
            var corner = new Vector2(Math.Min(x1, x2), Math.Min(y1, y2));
            node.Size = new(Math.Abs(x2 - x1), Math.Abs(y2 - y1));
            node.PivotOffset = -corner;
            node.Position = new Vector2(t.X, t.Y) + corner;
            node.RotationDegrees = -t.AngleDegrees * t.Facing;
            node.Color = ColorFor(box.Kind);
            node.Show();
        }
        for (int i = used; i < pool.Count; i++) pool[i].Hide();
    }

    // Go's palette values are packed ABGR, not HTML RGBA.
    private static Color ColorFor(DebugCollisionKind kind) => kind switch
    {
        DebugCollisionKind.Hit => Color.Color8(255, 0, 0),
        DebugCollisionKind.Reversal => Color.Color8(192, 64, 0),
        DebugCollisionKind.Inactive => Color.Color8(128, 0, 0),
        DebugCollisionKind.Hurt => Color.Color8(0, 0, 255),
        DebugCollisionKind.Partial => Color.Color8(0, 128, 128),
        DebugCollisionKind.Invincible => Color.Color8(0, 64, 0),
        DebugCollisionKind.Guard => Color.Color8(64, 0, 192),
        DebugCollisionKind.Standby => Color.Color8(64, 64, 64),
        DebugCollisionKind.Size => Color.Color8(48, 48, 48),
        DebugCollisionKind.Origin => Colors.White,
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
