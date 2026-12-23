using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

/// <summary>Walks the Team Co-op title entry and drives its two characters on separate controls.</summary>
public partial class CooperativeArcadeCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            bool four = OS.GetCmdlineUserArgs().Contains("--four-cooperative-players");
            await WaitFor(() => FocusText() == "Camp", "title");
            await Press(Key.F);
            await WaitFor(() => FocusText() == "Team Co-op", "Arcade submenu");
            await Press(Key.F);
            await WaitFor(() => Visible("TeamModeMenu"), "cooperative team menu");
            await Press(Key.Escape);
            await WaitFor(() => FocusText() == "Team Co-op" && !Visible("TeamModeMenu"), "return to Team Co-op focus");
            await Press(Key.F);
            await WaitFor(() => Visible("TeamModeMenu"), "reopened cooperative team menu");

            if (four)
            {
                await Press(Key.Right);
                await Press(Key.Right);
            }
            await Press(Key.J); // P2 may confirm the shared team menu.
            await WaitFor(() => !Visible("TeamModeMenu"), "team format confirmation");
            await Press(Key.J);
            await Press(Key.F);
            await WaitFor(() => !Visible("TeamModeMenu"), "team still needs P2's pick");
            await Press(Key.F);
            if (Visible("TeamModeMenu"))
                throw new InvalidOperationException("P1 confirmed another controller's queued roster pick.");

            await Press(Key.Right);
            await Press(Key.Right); // Skip the empty cell to pick a different fighter.
            await Press(Key.J);
            if (four)
            {
                await Press(Key.V); // P4 is still queued while P3 is choosing.
                await Press(Key.B);
                if (Visible("TeamModeMenu"))
                    throw new InvalidOperationException("P4 selected a fighter before the third controller.");
                await Press(Key.V);
            }
            await WaitFor(() => Visible("TeamModeMenu"), "CPU team menu after all human picks");
            await Press(Key.J);
            await WaitFor(() => Visible("ArcadeVersus"), "official mode's VS screen");
            await Press(Key.G);
            await WaitFor(() => FighterCount() >= (four ? 5 : 3), "first cooperative fight");

            // Open control after the round announcement, then give each controller a separate turn.
            await AttackWith(1, Key.F);
            await AttackWith(2, Key.J);
            if (four)
            {
                await AttackWith(3, Key.B);
                await AttackWith(4, Key.V);
            }
            GD.Print($"PASS Team Co-op selects and plays with {(four ? 4 : 2)} independent controllers");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private string? FocusText() => (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private bool Visible(string name) => FindChildren(name, "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private int FighterCount() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Count(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null);

    private async Task AttackWith(int controller, Key key)
    {
        GD.Print($"P{controller} takes control");
        for (int press = 0; press < 15; press++) await Press(key);
    }

    private async Task WaitFor(Func<bool> predicate, string checkpoint)
    {
        for (int tick = 0; tick < 240 && !predicate(); tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (!predicate()) throw new InvalidOperationException($"Team Co-op timed out waiting for {checkpoint}, focus {FocusText()}.");
    }

    private async Task Press(Key key)
    {
        SendKey(key, true);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        SendKey(key, false);
        for (int tick = 0; tick < 5; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
    }
}
