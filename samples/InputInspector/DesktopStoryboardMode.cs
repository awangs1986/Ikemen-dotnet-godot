using Godot;
using Ikemen.Core;
using Ikemen.Godot;

/// <summary>Runs the standalone storyboard selected by the original desktop command line.</summary>
public partial class DesktopStoryboardMode : Node
{
    public DesktopStartupPlan Startup { get; init; } = null!;

    private DesktopStoryboardSequence? playback;
    private GodotInputSource devices = null!;
    private GodotDesktopScreenshots screenshots = null!;

    public override void _Ready()
    {
        devices = DefaultInputBindings.CreateSource(Startup);
        screenshots = new(Startup);
        playback = new(this, Startup, new GodotDesktopMusic(this, Startup), devices, [Startup.Storyboard ?? ""]);
        if (!playback.Advance()) Quit();
    }

    public override void _PhysicsProcess(double delta)
    {
        if (playback is not null && !playback.Advance()) Quit();
    }

    private void Quit()
    {
        SetPhysicsProcess(false);
        SetProcessInput(false);
        // Standalone storyboards may have a WebM or BGM stream even when no SFX mixer exists.
        DesktopExit.Quit(this, drainPlayback: true);
    }

    public override void _Input(InputEvent input)
    {
        if (playback is null) return;
        screenshots.ObserveInput(input, GetWindow());
        GodotInputSource.ObserveKeyboard(input);
        devices.ObserveController(input);
        playback.HandleInput(input);
    }

    public override void _Notification(int what)
    {
        if (what == NotificationWMWindowFocusOut) GodotInputSource.ReleaseKeyboardModifiers();
    }
}
