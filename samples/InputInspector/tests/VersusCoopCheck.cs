using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class VersusCoopCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            bool hidden = args.Contains("--versus-coop-hidden");
            bool concurrent = args.Contains("--versus-coop-concurrent");
            bool mixedTag = args.Contains("--versus-coop-mixed-tag");
            await WaitFor(() => FocusText() == "VS Mode", "title");
            await Press(Key.F);
            await WaitFor(() => FocusText() == "Duel", "VS Mode submenu");
            await Press(Key.S);
            await WaitFor(() => FocusText() == (hidden ? "Watch" : "Versus Co-op"), "co-op visibility");
            if (!hidden)
            {
                await Press(Key.F);
                await WaitFor(() => Visible("P1TeamModeMenu") && Visible("P2TeamModeMenu"), "both co-op team menus");
                await CheckMatch(concurrent, mixedTag);
            }
            string result = hidden ? "hides the title entry with three controllers"
                : mixedTag ? "switches right-side Tag control from P2 to P4 against a human Simul team"
                : concurrent ? "accepts both teammates ahead of their leads and settles the match"
                : "queues roster picks on each side and settles the four-player match";
            GD.Print($"PASS Versus Co-op {result}");
            if (GetTree().CurrentScene?.FindChildren("*", recursive: true, owned: false).OfType<VersusMode>().FirstOrDefault() is { } mode)
                mode.QuitGracefully();
            else GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task CheckMatch(bool concurrent, bool mixedTag)
    {
        // Secondary players can choose their own team's format.
        if (mixedTag) await Press(Key.X);
        await Press(Key.V);
        await WaitFor(() => Visible("P1TeamModeMenu") && !Visible("P2TeamModeMenu"), "P4 confirms the right team");
        await Press(Key.B);
        await WaitFor(() => !Visible("P1TeamModeMenu") && !Visible("P2TeamModeMenu"), "P3 confirms the left team");

        await Choose(Key.V);
        await Choose(Key.B);
        await Choose(Key.J);
        await Choose(Key.F);
        if (!concurrent)
        {
            if (Visible("ScreenpackStageCaption"))
                throw new InvalidOperationException("A queued teammate chose a fighter before the lead.");
            await Choose(Key.V);
            await Choose(Key.B);
        }
        await WaitFor(() => Visible("ScreenpackStageCaption") && FocusText() is not null, "stage selection after all four picks");
        await Press(Key.Z);
        await Press(Key.V);
        await WaitFor(() => Visible("ScreenpackStageCaption") && FocusText() is null, "VS screen");
        if (Visible("ScreenpackVersusOrder"))
            throw new InvalidOperationException("Versus Co-op displayed the optional team order selector.");
        await Press(Key.P);
        if (Fighters() != 0) throw new InvalidOperationException("A partner skipped the lead players' VS screen.");
        await Press(Key.G);
        await WaitFor(() => Fighters() == 4 || mixedTag && Fighters() == 3, "selected fighters");

        // Let RoundState become live, then use one controller's attack key at a time.
        for (int tick = 0; tick < 180; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (mixedTag)
        {
            await WaitFor(() => FighterVisible(2) && !FighterVisible(4), "the right Tag partner in standby");
            await AttackWith(2, Key.J);
            for (int attempt = 0; attempt < 10 && !FighterVisible(4); attempt++) await Press(Key.M);
            await WaitFor(() => !FighterVisible(2) && FighterVisible(4), "P2 tags in P4");
        }
        await AttackWith(4, Key.V);
        await AttackWith(3, Key.B);
        if (!mixedTag) await AttackWith(2, Key.J);
        await AttackWith(1, Key.F);
        if (!concurrent && !mixedTag) await CheckPause();
        await WaitFor(() => Visible("VictoryScreen"), "completed match and Victory Screen", limit: 1200);
        await Press(Key.P);
        await WaitFor(() => Visible("P1TeamModeMenu") && Visible("P2TeamModeMenu"), "select again after P4 closes Victory");
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Versus Co-op", "return to Versus Co-op title row");
    }

    private async Task CheckPause()
    {
        var fighter = (Sprite2D)FindChild("Fighter3", owned: false);
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Continue", "live battle Pause menu");
        Vector2 pausedPosition = fighter.Position;
        for (int tick = 0; tick < 660; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (FocusText() != "Continue" || Fighters() != 4 || fighter.Position != pausedPosition || Visible("VictoryScreen"))
            throw new InvalidOperationException("The current match advanced or closed while its Pause menu was open.");

        await Press(Key.S);
        await WaitFor(() => FocusText() == "Button Config", "Pause Button Config focus");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Key Config", "Pause Button Config submenu");
        await Press(Key.F);
        await WaitFor(() => Visible("ScreenpackKeyboardMenu"), "Pause Key Config editor");
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Key Config", "return from Key Config");
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Button Config", "return from Button Config");
        await Press(Key.S);
        await WaitFor(() => FocusText() == "Command List", "Pause Command List focus");
        await Press(Key.F);
        await WaitFor(() => Visible("ScreenpackCommandList"), "Pause Command List");
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Command List", "return from Command List");
        await Press(Key.Escape);
        await WaitFor(() => FocusText() is null && Fighters() == 4, "resume the same four fighters");
        if (!ReferenceEquals(fighter, FindChild("Fighter3", owned: false)))
            throw new InvalidOperationException("Resume replaced the current match.");
        GD.Print("PASS live battle Pause freezes and resumes the same match");
    }

    private async Task Choose(Key key)
    {
        await Press(key);
        await Press(key);
    }

    private async Task AttackWith(int player, Key key)
    {
        GD.Print($"P{player} takes control");
        await Press(key);
    }

    private int Fighters() => FindChildren("Fighter*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Count(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null);

    private bool FighterVisible(int slot) => FindChild($"Fighter{slot}", owned: false) is Sprite2D { Texture: not null } fighter
        && fighter.IsVisibleInTree();

    private string? FocusText() => (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private bool Visible(string name) => FindChildren(name, "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private async Task WaitFor(Func<bool> predicate, string checkpoint, int limit = 240)
    {
        for (int tick = 0; tick < limit && !predicate(); tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (!predicate()) throw new InvalidOperationException($"Versus Co-op timed out at {checkpoint}, focus {FocusText()}.");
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
