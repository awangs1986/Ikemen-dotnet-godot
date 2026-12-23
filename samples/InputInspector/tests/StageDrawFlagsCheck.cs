using System;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Checks actual Godot draw-node routing without requiring a display or GPU.</summary>
public partial class StageDrawFlagsCheck : Node
{
    public override void _Ready()
    {
        try
        {
            string root = OS.GetCmdlineUserArgs()[0];
            const string fighter = "chars/reference-walker/reference-walker.def";
            const string stage = "stages/reference-flat.def";
            const string config = "reference/config.ini";
            var match = MatchDefinition.Load(root, fighter, fighter, stage, "reference/fight.def", config).Start(783);
            var control = new Control();
            AddChild(control);
            var backdrop = new GodotScreenpackBackdrop(DesktopStartup.Load(root, ["-config", config], persist: false));
            backdrop.AttachStage(control, ScreenpackBackground.LoadStage(root, stage, "en"));
            var fill = control.GetNode<ColorRect>("StageClear");
            var behind = control.GetNode<Control>("StageBehindBackSprites");
            var background = control.GetNode<Control>("StageBackground");
            var foreground = control.GetNode<Control>("StageForeground");
            var expectedFill = Color.Color8(7, 19, 81);
            var frame = match.Step(new(match.NextFrame, default, default));
            foreach (var (hideBack, hideFront) in new[] { (false, false), (true, false), (true, true), (false, true), (false, false) })
            {
                backdrop.PresentStage(frame with { HideStageBackground = hideBack, HideStageForeground = hideFront });
                if (behind.Visible != !hideBack || background.Visible != !hideBack || foreground.Visible != !hideFront ||
                    fill.Color != (hideBack ? Colors.Black : expectedFill))
                    throw new InvalidOperationException($"Wrong stage planes or fill for NoBG={hideBack}, NoFG={hideFront}.");
            }
            GD.Print("PASS Godot headless NoBG masks both lower planes and uses black, NoFG independently masks the foreground");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PushError(error.ToString());
            GetTree().Quit(1);
        }
    }
}
