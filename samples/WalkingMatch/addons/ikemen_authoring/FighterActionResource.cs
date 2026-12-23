using Godot;
using Godot.Collections;

namespace Ikemen.Authoring;

[GlobalClass]
public partial class FighterActionResource : Resource
{
    [Export] public int ActionNumber { get; set; }
    [Export] public int LoopFromElement { get; set; } = -1;
    [Export] public Array<FighterActionElement> Elements { get; set; } = new();
}
