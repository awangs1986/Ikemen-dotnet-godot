using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class SpriteMatchCheck : Node2D
{
    private const string Character = "chars/reference-walker/reference-walker.def";
    private readonly Dictionary<int, SpriteFrames> actions = new();
    private readonly Sprite2D[] sprites = [new(), new()];
    private int frames;

    public override void _Ready()
    {
        var host = GetNode<WalkingMatch>("Match");
        host.Hide(); // The real host continues to run physics; only its diagnostic markers are hidden.
        foreach (var sprite in sprites) AddChild(sprite);
        host.FrameAdvanced += Present;
    }

    private void Present(CombatFrame frame)
    {
        foreach (var fighter in new[] { frame.Player1, frame.Player2 })
        {
            if (!actions.TryGetValue(fighter.Action, out var action))
            {
                var imported = new SpriteActionImporter().Reload(OS.GetEnvironment("IKEMEN_PURE_SPRITE_ROOT"),
                    Character, "reference/config.ini", fighter.Action, 1);
                actions.Add(fighter.Action, action = imported.Frames);
            }
            var foot = new Vector2(480, 360) + new Vector2(fighter.Position.X, fighter.Position.Y) * fighter.StageScale * 3;
            var sprite = sprites[fighter.Slot - 1];
            SpriteActionImporter.Present(sprite, action, fighter.Presented!.Value.ElementIndex, foot, fighter.Facing,
                3 * fighter.StageScale);
            if (sprite.Texture is null || sprite.Texture.GetWidth() != 4 || sprite.Texture.GetHeight() != 6)
                throw new InvalidOperationException("Expected the two original indexed fighter sprites.");
        }
        if (++frames == 18) GD.Print("PASS 18 real sprite-only match frames with the optional assembly and model absent");
    }
}
