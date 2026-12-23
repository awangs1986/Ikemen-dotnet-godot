using Godot;
using Godot.Collections;

namespace Ikemen.Authoring;

/// <summary>Commands, attacks and replacement AIR actions for a character with existing body states and media.</summary>
[GlobalClass]
public partial class FighterMovesResource : Resource
{
    [Export] public Array<FighterInputCommand> Commands { get; set; } = new();
    [Export] public Array<FighterMoveResource> Moves { get; set; } = new();
    [Export] public Array<FighterActionResource> Actions { get; set; } = new();
}
