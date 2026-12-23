using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

/// <summary>Plays a public recording through the same title and Replay Select as the desktop game.</summary>
public partial class DesktopReplayCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            await WaitFor(() => FocusText() == "ARCADE", "the original title");
            await WaitFrames(45);
            for (int index = 0; index < 5; index++) await Press(Key.Down);
            await WaitFor(() => FocusText() == "WATCH MODE", "WATCH MODE on the title");
            await Press(Key.Z);
            for (int index = 0; index < 2; index++) await Press(Key.Down);
            await WaitFor(() => FocusText() == "REPLAY", "REPLAY in WATCH MODE");
            await Press(Key.Z);
            await WaitFor(() => FocusText() == "coop-reference", "the recording in Replay Select");
            await Press(Key.Z);
            string mode = OS.GetEnvironment("IKEMEN_DESKTOP_REPLAY_CASE");
            switch (mode)
            {
                case "versus-simul":
                    await WaitFor(() => VisibleFighter(3) && VisibleFighter(4), "both Simul partners in combat", ticks: 25_000);
                    break;
                case "versus-tag":
                    await WaitFor(() => VisibleFighter(3) && VisibleFighter(4), "both Tag partners in combat", ticks: 25_000);
                    break;
                case "versus-turns":
                    await WaitFor(() => VisibleFighter(1) && VisibleFighter(2), "the Turns leads in combat", ticks: 25_000);
                    await WaitFor(() => ActiveLineup() is { } lineup && (lineup.First > 0 || lineup.Second > 0),
                        "a Turns reserve entering combat", ticks: 25_000);
                    await WaitFor(() => VisibleFighter(1) && VisibleFighter(2), "the Turns replacement in combat", ticks: 5_000);
                    break;
                case "versus-random-roster":
                    await WaitFor(() => VisibleFighter(1) && VisibleFighter(2), "the confirmed roster picks in combat", ticks: 25_000);
                    _ = RequireMatchPaths("the confirmed roster picks");
                    break;
                case "versus-random-stage":
                    await WaitFor(() => VisibleFighter(1) && VisibleFighter(2), "the first random stage fight", ticks: 25_000);
                    var firstRandomMatch = RequireMatchPaths("the first random stage fight");
                    await WaitFor(() => Visible("P1TeamModeMenu"), "team selection after the first random stage fight", ticks: 12_000);
                    await WaitFor(() => VisibleFighter(1) && VisibleFighter(2), "the second random stage fight", ticks: 25_000);
                    var secondRandomMatch = RequireMatchPaths("the second random stage fight");
                    if (string.Equals(firstRandomMatch.Stage, secondRandomMatch.Stage, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException(
                            $"Random stage replay reused stage '{firstRandomMatch.Stage}' instead of picking a distinct stage.");
                    break;
                case "survival":
                    await WaitFor(() => Visible("SurvivalResults"), "Survival Co-op results", ticks: 12_000);
                    await WaitFor(() => FocusText() == "SURVIVAL CO-OP", "the synchronized menu after Survival results");
                    break;
                case "survival-next":
                    await WaitFor(() => Visible("SurvivalResults"), "Survival results after the second match", ticks: 12_000);
                    break;
                case "escape":
                    await WaitFor(() => Visible("SurvivalResults"), "Survival results before Escape", ticks: 12_000);
                    await Press(Key.Escape);
                    break;
                case "continue":
                    await WaitFor(() => Visible("ArcadeContinue"), "Arcade Co-op Continue", ticks: 12_000);
                    await WaitFor(() => Visible("TeamModeMenu"), "cooperative team selection after Continue", ticks: 5_000);
                    break;
                case "arcade":
                    await WaitFor(() => Visible("VictoryScreen"), "Arcade Co-op Victory", ticks: 10_000);
                    break;
                case "arcade-turns-vs":
                case "arcade-turns-skip":
                    await WaitFor(() => Visible("ArcadeVersus"), "Arcade Co-op Turns VS Screen", ticks: 10_000);
                    break;
                default:
                    throw new ArgumentException("Unknown desktop replay case: " + mode);
            }
            await WaitFor(() => FocusText() == "coop-reference", "the recording list after EOF", ticks: 12_000);
            GD.Print($"PASS desktop replay ({mode}) returns to Replay Select");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private string? FocusText() =>
        (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private VersusMode? ActiveVersusMode() =>
        GetNode<DesktopGame>("DesktopGame").GameViewport?.GetChildren().OfType<VersusMode>().FirstOrDefault();

    private (int First, int Second)? ActiveLineup() => ActiveVersusMode()?.ActiveLineup;

    private (string Player1, string Player2, string Stage) RequireMatchPaths(string checkpoint)
    {
        if (ActiveVersusMode()?.ActiveMatchPaths is not { } match ||
            string.IsNullOrWhiteSpace(match.Player1) ||
            string.IsNullOrWhiteSpace(match.Player2) ||
            string.IsNullOrWhiteSpace(match.Stage))
            throw new InvalidOperationException($"Replay did not load valid fighter and stage paths for {checkpoint}.");
        return match;
    }

    private bool Visible(string name) => FindChildren(name, "Control", recursive: true, owned: false)
        .OfType<Control>().Any(control => control.IsVisibleInTree());

    private bool VisibleFighter(int slot) => FindChildren($"Fighter{slot}", "Sprite2D", recursive: true, owned: false)
        .OfType<Sprite2D>().Any(fighter => fighter.IsVisibleInTree() && fighter.Texture is not null);

    private async Task WaitFor(Func<bool> predicate, string checkpoint, int ticks = 900)
    {
        for (int tick = 0; tick < ticks && !predicate(); tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (!predicate()) throw new InvalidOperationException($"Replay did not reach {checkpoint}. Menu focus: {FocusText()}.");
    }

    private async Task Press(Key key)
    {
        SendKey(key, true);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        SendKey(key, false);
        await WaitFrames(45);
    }

    private async Task WaitFrames(int frames)
    {
        for (int tick = 0; tick < frames; tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
    }
}
