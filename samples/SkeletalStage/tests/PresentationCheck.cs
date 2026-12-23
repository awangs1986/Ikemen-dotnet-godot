using System;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Skeletal3D;

public partial class PresentationCheck : Node2D
{
    public override void _Ready()
    {
        try
        {
            string root = OS.GetCmdlineUserArgs()[0];
            const string fighter = "chars/reference-walker/reference-walker.def";
            var match = MatchDefinition.Load(root, fighter, fighter, "stages/reference-flat.def",
                "reference/fight.def", "reference/config.ini").Start(1729);
            var skin = RobotSkin.Load();
            var view = new SkeletalFighterPresenter(this, skin);
            CombatFrame frame = null!;
            for (int i = 0; i <= 7; i++)
                frame = match.Step(new(i, i < 6 ? InputBits.None : InputBits.Right, InputBits.None));
            view.Present(frame.Player1);
            if (view.Clip != "Walking" || Math.Abs(view.ClipSeconds - 0.0958333333) > 0.00001
                || view.Image.Position != new Vector2(-54.5f, 0))
                throw new Exception("Expected the original walking draw element and foot at frame 7");
            GD.Print("PASS real match walking uses the displayed element and authoritative foot");
            GetTree().Quit();
        }
        catch (Exception error) { GD.PushError(error.ToString()); GetTree().Quit(1); }
    }
}
