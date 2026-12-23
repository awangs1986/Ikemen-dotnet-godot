using System;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class InputInspector : Control
{
    private GodotInputSource _input = null!;
    private Label _tickLabel = null!;
    private Label _player1Bits = null!;
    private Label _player2Bits = null!;
    private Label _player1Held = null!;
    private Label _player2Held = null!;
    private long _tick;
    private TwoPlayerInputFrame _lastFrame;

    public event Action<TwoPlayerInputFrame>? FrameCaptured;
    public DesktopStartupPlan? Startup { get; private set; }

    public override void _Ready()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length == 0 || args.Contains("-ikemen-inspector"))
        {
            var window = GetWindow();
            window.ContentScaleSize = new Vector2I(1024, 410);
            if (DisplayServer.GetName() != "headless") window.Size = window.ContentScaleSize;
        }
        bool fromLauncher = args.FirstOrDefault() == "--ikemen-launch-root";
        if (!fromLauncher && !args.Contains("-ikemen-inspector")) DesktopStartup.WritePlatformBanner(Console.Error);
        if (args.Length > 0 && !args.Contains("-ikemen-inspector"))
        {
            string? selectedRoot = null;
            if (fromLauncher || args[0] == "--ikemen-root")
            {
                if (args.Length < 2)
                    throw new ArgumentException("--ikemen-root requires a content directory");
                selectedRoot = args[1];
                args = args[2..];
            }
            // Upstream handles help before resolving the macOS application bundle.
            var helpRoot = selectedRoot ?? Directory.GetCurrentDirectory();
            if (DesktopStartup.TryShowHelp(args, Console.In, Console.Out, helpRoot))
            {
                SetPhysicsProcess(false);
                GetTree().Quit();
                return;
            }
            var root = selectedRoot ?? DesktopStartup.DefaultContentRoot(OS.GetExecutablePath());
            try
            {
                Startup = GodotDesktopBootstrap.Start(GetWindow(), root, args, persist: fromLauncher);
            }
            catch (MissingSystemScriptException error)
            {
                GD.PushError(error.Message);
                SetPhysicsProcess(false);
                GetTree().Quit(MissingSystemScriptException.ExitStatus);
                return;
            }
        }

        _input = DefaultInputBindings.CreateSource(Startup?.JoystickEnabled ?? true);
        _tickLabel = GetNode<Label>("%Tick");
        _player1Bits = GetNode<Label>("%Player1Bits");
        _player2Bits = GetNode<Label>("%Player2Bits");
        _player1Held = GetNode<Label>("%Player1Held");
        _player2Held = GetNode<Label>("%Player2Held");
        DrawPlayer(_player1Bits, _player1Held, InputBits.None);
        DrawPlayer(_player2Bits, _player2Held, InputBits.None);
    }

    public override void _PhysicsProcess(double delta)
    {
        var frame = _input.Sample(_tick++);
        _tickLabel.Text = $"Tick {frame.Tick:D6}";
        if (frame.Player1 != _lastFrame.Player1)
        {
            DrawPlayer(_player1Bits, _player1Held, frame.Player1);
        }
        if (frame.Player2 != _lastFrame.Player2)
        {
            DrawPlayer(_player2Bits, _player2Held, frame.Player2);
        }

        _lastFrame = frame;
        FrameCaptured?.Invoke(frame);
    }

    private static void DrawPlayer(Label mask, Label held, InputBits bits)
    {
        mask.Text = $"0x{(short)bits:X4}";
        held.Text = bits == InputBits.None
            ? "Neutral"
            : string.Join(" + ", Enum.GetValues<InputBits>().Where(bit => bit != InputBits.None && (bits & bit) != 0));
    }

}
