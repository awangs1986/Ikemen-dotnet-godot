// Compiled only in the disposable 3D acceptance project. The 2D sample has no extension dependency.
#if AUTHORED_SKELETAL_PROBE
using System;
using System.Collections.Generic;
using Godot;
using Ikemen.Core.Combat;
using Ikemen.Skeletal3D;

public partial class AuthoredPresentationProbe : MoveWorkshop
{
    public override void _Ready()
    {
        base._Ready();
        try
        {
            var match = ActiveMatch ?? throw new InvalidOperationException(ValidationMessage);
            var skin = new SkeletalSkin(GD.Load<PackedScene>("res://art/RobotExpressive.glb"),
                "AnimationPlayer", "RootNode/RobotArmature/Skeleton3D", new Dictionary<int, SkeletalClipMap>
            {
                [0] = new("Idle", 0, 0.25, 0.55, 1),
                [120] = new("Standing", 0, 1), [130] = new("Standing", 0, 1),
                [140] = new("Standing", 0, 1), [150] = new("Standing", 0, 1),
                [5000] = new("Idle", 0, 1), [5001] = new("Idle", 0, 1),
                [200] = new("Punch", 0, 0.25, 0.5, 0.75, 1),
                [220] = new("Punch", 0, 0.2, 0.45, 0.8, 1),
            });
            var layer = new Node2D();
            AddChild(layer);
            var first = new SkeletalFighterPresenter(layer, skin);
            var second = new SkeletalFighterPresenter(layer, skin);
            match.FrameAdvanced += frame =>
            {
                try
                {
                    Check(first, frame.Player1);
                    Check(second, frame.Player2);
                    GD.Print($"AUTHORED_SKELETAL_FRAME {frame.Frame}");
                }
                catch (Exception failure)
                {
                    GD.PushError(failure.ToString());
                    GetTree().Quit(1);
                }
            };
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            GetTree().Quit(1);
        }
    }

    private static void Check(SkeletalFighterPresenter view, FighterFrame frame)
    {
        view.Present(frame);
        if (view.Image.Visible != (frame.Presented is { Element: not null }) ||
            view.Image.Position != new Vector2(frame.Position.X, frame.Position.Y) * frame.StageScale ||
            !double.IsFinite(view.ClipSeconds) ||
            (view.Image.Visible && frame.Action is 200 or 220 && view.Clip != "Punch"))
            throw new InvalidOperationException($"Fighter {frame.Slot}, action {frame.Action}: incorrect pose request.");
    }
}
#endif
