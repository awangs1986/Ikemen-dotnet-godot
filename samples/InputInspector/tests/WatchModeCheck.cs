using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

/// <summary>Uses the first controller for both selections, then observes the match and its return path.</summary>
public partial class WatchModeCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            bool secondController = args.Contains("--watch-player2");
            bool holdEntry = args.Contains("--watch-held-entry");
            bool carryEntry = args.Contains("--watch-expect-carried-confirm");
            bool selectWhileFading = args.Contains("--watch-select-while-fading");
            Key confirm = secondController ? Key.J : Key.F;
            Key otherConfirm = secondController ? Key.F : Key.J;
            Key enemyTeamConfirm = secondController ? Key.K : Key.G;
            Key nextStage = secondController ? Key.Right : Key.D;
            await WaitFor(() => FocusText() == "Viewing Hall", "Watch entry");
            await Press(confirm);
            await WaitFor(() => FocusText() == "CPU Match", "CPU Match entry");
            if (args.Contains("--watch-teams"))
            {
                await CheckTeams();
                GetTree().Quit();
                return;
            }
            if (holdEntry) await Press(confirm, frames: 8);
            else if (args.Contains("--watch-short-entry")) Tap(confirm);
            else await Press(confirm);
            if (!carryEntry)
            {
                await WaitFor(() => Visible("TeamModeMenu"), "first team menu");
                await Press(otherConfirm);
                if (!Visible("TeamModeMenu")) throw new InvalidOperationException("The wrong controller selected the first team.");
                await Press(confirm);
                if (selectWhileFading && Visible("TeamModeMenu"))
                    throw new InvalidOperationException("The team confirmation was lost during the select fade.");
            }
            await WaitFor(() => FocusText() == "Robot Duelist", "first character cursor");
            await Press(otherConfirm);
            if (Visible("TeamModeMenu")) throw new InvalidOperationException("The wrong controller selected the first character.");
            await Press(confirm);
            if (selectWhileFading)
            {
                bool PaletteOpen() => FindChildren("*", "Button", true, false).OfType<Button>()
                    .Any(button => button.IsVisibleInTree() && button.Text == "Robot Duelist" && button.Disabled);
                if (!PaletteOpen() || Visible("TeamModeMenu"))
                    throw new InvalidOperationException("The two-color fighter must open its palette menu during the select fade.");
                await Press(confirm, frames: 8);
                if (!PaletteOpen() || Visible("TeamModeMenu"))
                    throw new InvalidOperationException("The character button confirmed a palette assigned to a different key.");
                await Press(enemyTeamConfirm);
            }
            await WaitFor(() => Visible("TeamModeMenu"), "second team menu");
            await Press(confirm);
            if (!Visible("TeamModeMenu")) throw new InvalidOperationException("The first team's binding also selected the second team.");
            await Press(enemyTeamConfirm);
            await WaitFor(() => !Visible("TeamModeMenu"), "second character cursor");
            await Press(confirm);
            await WaitFor(() => Visible("ScreenpackStageCaption"), "stage chooser");
            await Press(nextStage);
            await Press(confirm);
            await WaitFor(() => Fighters() == 2, "both selected fighters in a watch match");
            await WaitFor(() => Visible("TeamModeMenu") && Fighters() == 0, "team selection after settlement", 900);
            await Press(Key.Escape);
            await WaitFor(() => FocusText() == "CPU Match", "return to the Watch menu");
            GD.Print("PASS CPU Match chooses both sides, reaches the authored stage, settles, and returns through the roster");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error.Message);
            GetTree().Quit(1);
        }
    }

    private async Task CheckTeams()
    {
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "first team menu");
        await Press(Key.S);
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Robot Duelist", "first member on side one");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Hit Confirm", "next distinct member on side one");
        await Press(Key.F);

        await WaitFor(() => Visible("TeamModeMenu"), "second team menu");
        await Press(Key.S);
        await Press(Key.G);
        await WaitFor(() => FocusText() == "Hit Confirm", "first member on side two");
        await Press(Key.F);
        // The battle log checks the slot chosen by the roster cursor after skipping duplicates.
        await Press(Key.F);

        await WaitFor(() => Visible("ScreenpackStageCaption"), "stage chooser");
        await Press(Key.F);
        // No order or battle input is needed after the stage selection.
        await WaitFor(() => Fighters() >= 2, "CPU teams after the versus timer", limit: 300);
        await WaitFor(() => Visible("TeamModeMenu") && Fighters() == 0, "team selection after settlement", limit: 1600);
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "CPU Match", "return to CPU Match");
        GD.Print("PASS CPU Match advances the observed teams in selection order and returns after settlement");
    }

    private string? FocusText() => (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private bool Visible(string name) => FindChildren(name, "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private int Fighters() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Count(fighter => fighter.Visible && fighter.IsVisibleInTree() && fighter.Texture is not null);

    private async Task WaitFor(Func<bool> predicate, string checkpoint, int limit = 120)
    {
        for (int tick = 0; tick < limit && !predicate(); tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (!predicate()) throw new InvalidOperationException($"Watch mode timed out waiting for {checkpoint}, focus {FocusText()}.");
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
    }

    private static void Tap(Key key)
    {
        SendKey(key, true);
        SendKey(key, false);
        Input.FlushBufferedEvents();
    }

    private async Task Press(Key key, int frames = 1)
    {
        SendKey(key, true);
        for (int tick = 0; tick < frames; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        SendKey(key, false);
        for (int tick = 0; tick < 4; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }
}
