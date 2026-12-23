using Godot;

namespace Ikemen.Authoring;

[GlobalClass]
public partial class FighterInputCommand : Resource
{
    [Export] public string CommandName { get; set; } = "";
    [Export] public string Sequence { get; set; } = "";
    [Export] public int Time { get; set; } = 15;
    [Export] public int BufferTime { get; set; } = 1;
    [Export] public bool BufferHitPause { get; set; } = true;
    [Export] public int EnterStateOnControl { get; set; } = -1;
}
