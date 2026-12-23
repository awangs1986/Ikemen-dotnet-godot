using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

/// <summary>Drives one peer of the public Arcade Co-op or Survival Co-op route.</summary>
public partial class RollbackArcadeCoopCheck : Node
{
    private string folder = "";
    private bool host;

    public override async void _Ready()
    {
        try
        {
            var arguments = OS.GetCmdlineUserArgs();
            folder = arguments[Array.IndexOf(arguments, "--coop-check-folder") + 1];
            host = arguments.Contains("--coop-check-host");
            bool survival = arguments.Contains("--coop-check-survival");
            bool turns = arguments.Contains("--coop-check-turns");
            string mode = survival ? "Survival Co-op" : "Arcade Co-op";
            await WaitFor(() => FocusText() == "Network", "title");
            await Press(Key.F);
            await WaitFor(() => FocusText() == "Host Game", "Network");
            if (host)
            {
                await Press(Key.F);
                Signal("listening");
            }
            else
            {
                await Press(Key.S);
                await WaitFor(() => FocusText() == "Join Game", "Join Game");
                await Press(Key.F);
                await WaitFor(() => FocusText() == "New Address", "address menu");
                await Press(Key.S);
                await WaitFor(() => FocusText() == "Loopback", "saved loopback");
                await WaitFor(() => Signaled("listening"), "host listener");
                await Press(Key.F);
            }
            await WaitFor(() => FocusText() == mode, "synchronized menu");
            GD.Print($"Joined synchronized {mode} menu.");
            if (host)
            {
                await Press(Key.F, 12);
                Signal("entered");
            }
            else await WaitFor(() => Signaled("entered"), "host selection");

            await WaitFor(() => Visible("TeamModeMenu"), "cooperative formation", ticks: 90);
            GD.Print($"PASS {mode} opens cooperative formation");
            await Rendezvous("formation");
            if (host) await Press(Key.F);
            await WaitFor(() => !Visible("TeamModeMenu"), "Simul selected");
            if (host)
            {
                await Press(Key.F, 10);
                Signal("first-pick");
            }
            else
            {
                await WaitFor(() => Signaled("first-pick"), "host roster choice");
                await Press(Key.D, 4);
                if (!survival) await Press(Key.D, 4);
                await Press(Key.F, 10);
            }
            await WaitFor(() => Visible("TeamModeMenu"), "CPU formation");
            await Rendezvous("cpu-formation");
            if (host)
            {
                if (turns) await Press(Key.S);
                await Press(Key.F);
            }
            if (survival)
            {
                await WalkSurvival(turns);
                GetTree().Quit();
                return;
            }
            await WaitFor(() => Visible("ArcadeVersus"), "VS screen");
            await Rendezvous("versus");
            if (host) await Press(Key.G);
            await WaitFor(() => FighterVisible(1) && FighterVisible(2) && FighterVisible(3), "P1, CPU, and P3 in fight");
            await Rendezvous("fight");
            await SendIndependentBattleInputs();
            await WaitFor(() => Visible("ArcadeContinue"), "Continue after CPU win", ticks: 1500);
            await Rendezvous("continue");
            if (!host)
            {
                await Press(Key.Tab, 12);
                Signal("guest-start");
            }
            await WaitFor(() => Signaled("guest-start"), "P2 Start was sent");
            await Wait(150);
            if (!Visible("ArcadeContinue"))
                throw new InvalidOperationException("P2 Start advanced the Continue screen.");
            GD.Print("PASS P2 Start leaves Continue open");
            await Rendezvous("p2-ignored");
            if (host) await Press(Key.Tab, 12);
            await WaitFor(() => Visible("TeamModeMenu"), "P1 accepts Continue and returns to roster");
            GD.Print("PASS P1 Start returns to cooperative formation");
            await Rendezvous("rematch");
            if (!host) await Press(Key.F, 12);
            await WaitFor(() => !Visible("TeamModeMenu"), "P2 selects formation over resumed TCP");
            GD.Print("PASS both peers received P2 confirmation on the resumed menu");
            await Rendezvous("done");
            await Press(Key.Escape);
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task WalkSurvival(bool turns)
    {
        await WaitFor(() => Visible("ScreenpackStageCaption"), "Survival stage selection");
        await Rendezvous("stage-selection");
        if (host) await Press(Key.F, 12);
        await WaitFor(() => Fighter(1) is not null && Fighter(2) is not null && Fighter(3) is not null,
            "first Survival encounter", ticks: turns ? 150 : 600);
        ulong firstFighter = Fighter(1)!.GetInstanceId();
        await Rendezvous("fight");
        await WaitFor(() => RoundMusic() is not null, "first Survival fight music");
        ulong initialTrack = RoundMusic()!.GetInstanceId();
        await SendIndependentBattleInputs();

        await WaitFor(() =>
        {
            RequireSurvivalScreens();
            if (Visible("SurvivalResults") || Visible("TeamModeMenu") || Visible("ScreenpackStageCaption"))
                throw new InvalidOperationException("A nonfinal Survival win opened Results or restarted selection.");
            return turns ? ReserveControlsAreOpen() : Fighter(1) is { } fighter && fighter.GetInstanceId() != firstFighter;
        }, turns ? "CPU reserve in the second round" : "second Survival encounter after a win", ticks: 1500);
        if (turns)
        {
            RequireUnfinishedSurvivalRun();
            GD.Print("PASS the CPU reserve enters the still-active Survival match");
            await Rendezvous("reserve-fight");
            if (!host)
            {
                SendAxis(-.5f);
                await Press(Key.F, 12);
                SendAxis(0f);
            }
        }
        else
        {
            await Wait(75);
            if (RoundMusic()?.GetInstanceId() != initialTrack)
                throw new InvalidOperationException("The authored Survival round track restarted after the first win.");
            RequireUnfinishedSurvivalRun();
            GD.Print("PASS the second Survival encounter starts on the existing music stream");
        }

        await WaitFor(() =>
        {
            RequireSurvivalScreens();
            return Visible("SurvivalResults");
        }, "Survival Results after a loss", ticks: 1500);
        await Rendezvous("results");
        if (!host)
        {
            await Press(Key.F, 12);
            Signal("guest-unbound");
        }
        await WaitFor(() => Signaled("guest-unbound"), "P2 sent an unbound Results key");
        await Wait(20);
        if (!Visible("SurvivalResults"))
            throw new InvalidOperationException("An unbound P2 action closed Survival Results.");
        RequireUnfinishedSurvivalRun();
        GD.Print("PASS an unbound P2 input leaves Survival Results open");
        await Rendezvous("before-results-cancel");
        if (!host) await Press(Key.G, 12);

        await WaitFor(() => FocusText() == "Survival Co-op" && !Visible("SurvivalResults"),
            "P2 closes Results and returns to the same synchronized server", ticks: 150);
        GD.Print("PASS P2 closes Survival Results and both peers return to the server menu");
        await Rendezvous("server-return");
        if (!host) await Press(Key.S, 12);
        await WaitFor(() => FocusText() == "Exit", "P2 moves both menus on resumed TCP");
        GD.Print("PASS both peers receive the guest's next TCP menu input");
        await Rendezvous("done");
        await Press(Key.Escape);
    }

    private bool ReserveControlsAreOpen()
    {
        string logPath = Path.Combine(folder, Role + ".log");
        if (!File.Exists(logPath)) return false;
        try
        {
            using var stream = new FileStream(logPath,
                FileMode.Open, System.IO.FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            while (reader.ReadLine() is { } line)
                if (line.StartsWith("turns-open match=1 round=2 slot=2 ", StringComparison.Ordinal))
                    return true;
            return false;
        }
        catch (FileNotFoundException)
        {
            return false;
        }
    }

    private async Task SendIndependentBattleInputs()
    {
        await Wait(75);
        if (host)
        {
            await Press(Key.F, 12);
            Signal("host-attack");
        }
        else
        {
            await WaitFor(() => Signaled("host-attack"), "host combat sample");
            SendAxis(.5f);
            await Press(Key.F, 12);
            SendAxis(0f);
        }
    }

    private void RequireSurvivalScreens()
    {
        if (Visible("ArcadeVersus") || Visible("ScreenpackVersus") || Visible("VictoryScreen") || Visible("ArcadeContinue"))
            throw new InvalidOperationException("Survival opened a VS, Victory, or Continue page.");
    }

    private void RequireUnfinishedSurvivalRun()
    {
        if (File.Exists(Path.Combine(folder, Role, "save", "stats.json")))
            throw new InvalidOperationException("Survival saved its run before terminal Results finished.");
    }

    private AudioStreamWav? RoundMusic() =>
        (FindChild("BackgroundMusic", recursive: true, owned: false) as AudioStreamPlayer)?.Stream as AudioStreamWav;

    private string Role => host ? "host" : "guest";
    private void Signal(string name) => File.WriteAllText(Path.Combine(folder, name), "");
    private bool Signaled(string name) => File.Exists(Path.Combine(folder, name));
    private async Task Rendezvous(string name)
    {
        Signal(Role + "-" + name);
        await WaitFor(() => Signaled("host-" + name) && Signaled("guest-" + name), "both at " + name);
    }
    private string? FocusText() => (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private bool Visible(string name) => FindChildren(name, "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private bool FighterVisible(int slot) => Fighter(slot) is not null;

    private Sprite2D? Fighter(int slot) => FindChildren($"Fighter{slot}", "Sprite2D", true, false).OfType<Sprite2D>()
        .FirstOrDefault(fighter => fighter.IsVisibleInTree() && fighter.Texture is not null && !fighter.IsQueuedForDeletion());

    private string[] VisibleText() => FindChildren("*", "Label", true, false).OfType<Label>()
        .Where(label => label.IsVisibleInTree() && !string.IsNullOrEmpty(label.Text))
        .Select(label => label.Text).Distinct().ToArray();

    private async Task WaitFor(Func<bool> predicate, string checkpoint, int ticks = 600)
    {
        for (int tick = 0; tick < ticks && !predicate(); tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (!predicate()) throw new InvalidOperationException(
            $"{Role} timed out at {checkpoint}. Focus: {FocusText()}. Visible text: {string.Join(", ", VisibleText())}");
    }

    private async Task Press(Key key, int hold = 3)
    {
        SendKey(key, true);
        await Wait(hold);
        SendKey(key, false);
        await Wait(6);
    }

    private async Task Wait(int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private static void SendKey(Key key, bool down)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = down };
        Input.ParseInputEvent(input);
    }

    private static void SendAxis(float value)
    {
        using var input = new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.RightX, AxisValue = value };
        Input.ParseInputEvent(input);
    }
}
