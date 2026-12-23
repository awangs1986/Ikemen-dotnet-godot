using System;
using Godot;
using Ikemen.Core;

public partial class StartupHostCheck : Node
{
    public override void _EnterTree()
    {
        using var action = new StringName("ikemen_p2_x");
        InputMap.AddAction(action);
        using var joypad = new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.X };
        InputMap.ActionAddEvent(action, joypad);
    }

    public override void _Ready()
    {
        var inspector = GetNode<InputInspector>("InputInspector");
        var window = GetWindow();
        var plan = inspector.Startup;
        if (plan is null || plan.MotifPath != "data/port37-alpha/system.def"
            || plan.JoystickEnabled || plan.Video.Fullscreen || window.Borderless
            || window.ContentScaleSize != new Vector2I(800, 600)
            || window.Mode != Window.ModeEnum.Windowed)
        {
            GD.PrintErr($"FAIL desktop startup fixture: motif={plan?.MotifPath} joy={plan?.JoystickEnabled} fullscreen={plan?.Video.Fullscreen} borderless={window.Borderless} canvas={window.ContentScaleSize} mode={window.Mode}");
            GetTree().Quit(1);
            return;
        }

        var expectedSize = new Vector2I(320, 240);
        if (DisplayServer.GetName() != "headless" && window.Size != expectedSize)
        {
            GD.PrintErr($"FAIL desktop startup window size {window.Size}; expected {expectedSize}");
            GetTree().Quit(1);
            return;
        }

        inspector.FrameCaptured += frame =>
        {
            if (frame.Player1 != InputBits.A || frame.Player2 != InputBits.None)
            {
                GD.PrintErr($"FAIL -nojoy input: P1={frame.Player1}, P2={frame.Player2}");
                GetTree().Quit(1);
                return;
            }
            GD.Print($"PASS desktop startup theme={plan.MotifPath} canvas={window.ContentScaleSize} window={window.Size} nojoy={plan.JoystickEnabled}");
            GetTree().Quit();
        };
        using var defaultJoy = new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.B, Pressed = true };
        using var customJoy = new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.X, Pressed = true };
        using var key = new InputEventKey { PhysicalKeycode = Key.F, Pressed = true };
        Input.ParseInputEvent(defaultJoy);
        Input.ParseInputEvent(customJoy);
        Input.ParseInputEvent(key);
        Input.FlushBufferedEvents();
    }
}
