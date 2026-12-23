using Godot;
using Godot.Collections;

namespace Ikemen.Authoring;

[GlobalClass]
public partial class FighterActionElement : Resource
{
    [Export] public Vector2I Sprite { get; set; }
    [Export] public Vector2I Offset { get; set; }
    [Export] public int Ticks { get; set; } = 1;
    [Export] public bool FlipHorizontal { get; set; }
    [Export] public bool FlipVertical { get; set; }
    // Coordinates in the character's local system: left, top, right, bottom.
    [Export] public Array<Vector4I> AttackBoxes { get; set; } = new();
    [Export] public Array<Vector4I> HurtBoxes { get; set; } = new();
}
