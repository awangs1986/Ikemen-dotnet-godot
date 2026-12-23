using System.Text.Json;
using Godot;
using Ikemen.Core;

public partial class InputReplayCheck : Node
{
    private long _nextTick;
    private int _renderFrames;

    public override void _Ready()
    {
        var inspector = GetNode<InputInspector>("InputInspector");
        inspector.FrameCaptured += OnFrameCaptured;
        GetTree().PhysicsFrame += FeedInputs;
    }

    public override void _Process(double delta)
    {
        _renderFrames++;
    }

    public override void _ExitTree()
    {
        GetTree().PhysicsFrame -= FeedInputs;
    }

    private void FeedInputs()
    {
        switch (_nextTick)
        {
            case 1:
                Keyboard(Key.D, true);
                Keyboard(Key.F, true);
                break;
            case 3:
                Keyboard(Key.F, false);
                break;
            case 4:
                Keyboard(Key.Left, true);
                Joypad(1, JoyButton.B, true);
                break;
            case 5:
                Joypad(0, JoyButton.DpadUp, true);
                break;
            case 6:
                Keyboard(Key.Left, false);
                Joypad(1, JoyButton.B, false);
                break;
            case 7:
                Keyboard(Key.D, false);
                Joypad(0, JoyButton.DpadUp, false);
                break;
        }

        Input.FlushBufferedEvents();
    }

    private void OnFrameCaptured(TwoPlayerInputFrame frame)
    {
        GD.Print($"INPUT_FRAME {JsonSerializer.Serialize(frame)}");
        _nextTick = frame.Tick + 1;
        if (_nextTick == 60)
        {
            GD.Print($"RENDER_FRAMES {_renderFrames}");
            GetTree().Quit();
        }
    }

    private static void Keyboard(Key key, bool pressed)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
    }

    private static void Joypad(int device, JoyButton button, bool pressed)
    {
        using var input = new InputEventJoypadButton
        {
            Device = device,
            ButtonIndex = button,
            Pressed = pressed,
        };
        Input.ParseInputEvent(input);
    }
}
