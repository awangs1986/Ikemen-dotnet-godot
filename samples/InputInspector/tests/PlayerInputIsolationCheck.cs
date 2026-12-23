using System;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class PlayerInputIsolationCheck : Node
{
    public override void _Ready()
    {
        try
        {
            // A game can supply its own physical bindings before the host installs defaults.
            using var custom = new StringName(GodotInputSource.ActionName(2, InputBits.A));
            InputMap.AddAction(custom);
            using var keyboard = new InputEventKey { PhysicalKeycode = Key.V };
            InputMap.ActionAddEvent(custom, keyboard);
            using var joypad = new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.Guide };
            InputMap.ActionAddEvent(custom, joypad);
            void KeyEvent(bool pressed)
            {
                using var keyEvent = new InputEventKey { PhysicalKeycode = Key.V, Pressed = pressed };
                Input.ParseInputEvent(keyEvent);
                Input.FlushBufferedEvents();
            }
            using var joyEvent = new InputEventJoypadButton { Device = 1, ButtonIndex = JoyButton.Guide };

            var first = DefaultInputBindings.CreateSource(true);
            KeyEvent(true);
            var keyboardOnly = DefaultInputBindings.CreateSource(false);
            if (!keyboardOnly.Sample(0).Player2.HasFlag(InputBits.A))
                throw new Exception("A late keyboard-only game must see the physical key already held.");
            KeyEvent(false);
            joyEvent.Pressed = true;
            Input.ParseInputEvent(joyEvent);
            Input.FlushBufferedEvents();
            var late = DefaultInputBindings.CreateSource(true);
            if (!first.Sample(0).Player2.HasFlag(InputBits.A) || !late.Sample(0).Player2.HasFlag(InputBits.A)
                || keyboardOnly.Sample(0).Player2.HasFlag(InputBits.A))
                throw new Exception("Starting a keyboard-only game must not disable either joypad game.");
            KeyEvent(true);
            if (!keyboardOnly.Sample(1).Player2.HasFlag(InputBits.A))
                throw new Exception("A keyboard-only game must preserve its game's custom keyboard binding.");
            GD.Print("PASS simultaneous native games keep their own joystick policy, including late joypad registration");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error.ToString());
            GetTree().Quit(1);
        }
    }
}
