using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

/// <summary>Starts Survival from the title menu and observes two competitive matches.</summary>
public partial class SurvivalModeCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            string? musicRule = args.FirstOrDefault(arg => arg.StartsWith("--survival-music=", StringComparison.Ordinal))
                ?.Split('=', 2)[1];
            if (args.Contains("--survival-coop"))
            {
                await WalkCooperative();
                GD.Print("PASS Survival Co-op selects a human team, CPU format and stage before playing through its results");
                GetTree().Quit();
                return;
            }
            bool secondController = args.Contains("--survival-player2");
            Key confirm = secondController ? Key.J : Key.F;
            Key teamConfirm = secondController ? Key.K : Key.G;
            Key otherConfirm = secondController ? Key.F : Key.J;
            Key nextStage = secondController ? Key.Right : Key.D;

            await WaitFor(() => FocusText() == "Mission", "Mission");
            await Press(confirm);
            await WaitFor(() => FocusText() == "Survival", "Survival");
            await Press(confirm);
            await WaitFor(() => Visible("TeamModeMenu"), "P1 team mode");
            await Press(confirm);
            await WaitFor(() => FocusText() == "Robot Duelist", "P1 roster");
            await Press(confirm);
            await WaitFor(() => Visible("TeamModeMenu"), "CPU team mode after selecting P1");
            await Press(otherConfirm);
            if (!Visible("TeamModeMenu"))
                throw new InvalidOperationException("The other controller closed the CPU team menu.");
            await Press(teamConfirm);
            await WaitFor(() => Visible("ScreenpackStageCaption"), "stage without a CPU character pick");
            await Press(nextStage);
            await Press(confirm);
            await WaitFor(Fighters, "first Survival fight");
            if (Visible("ScreenpackVersus"))
                throw new InvalidOperationException("Survival opened a VS screen between stage selection and combat.");
            if (musicRule is not null) await CheckMusicHandoff(musicRule);
            await WaitFor(() => Visible("ScreenpackResultsText"), "Survival results after defeat", 1800);
            await Press(confirm);
            if (!Visible("ScreenpackResultsText"))
                throw new InvalidOperationException("An unbound result-screen button returned to the title menu.");
            await Press(teamConfirm);
            if (!Visible("ScreenpackResultsText"))
                throw new InvalidOperationException("Results did not finish the authored fade before returning to Mission.");
            await WaitFor(() => FocusText() == "Survival" && !Fighters(), "Mission after results", 40);
            GD.Print("PASS Survival chooses both teams with the initiating controller, selects a stage and returns after its results fade");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task CheckMusicHandoff(string rule)
    {
        await WaitFor(() => MusicStream()?.MixRate == 48000, "first-match music");
        ulong firstFighter = FighterId() ?? throw new InvalidOperationException("The first fighter is absent.");
        ulong firstStream = MusicStream()!.GetInstanceId();
        int secondRate = rule switch { "continue" => 48000, "roster" => 32000, _ => 22050 };
        if (rule is "after-life" or "after-victory")
        {
            await WaitFor(() => MusicStream()?.MixRate == secondRate && FighterId() == firstFighter,
                $"first-match {rule} music", 1200);
            firstStream = MusicStream()!.GetInstanceId();
        }
        await WaitFor(() => FighterId() is { } secondFighter && secondFighter != firstFighter &&
            MusicStream()?.MixRate == secondRate, "second-match music", 1800);
        bool continued = MusicStream()!.GetInstanceId() == firstStream;
        if (continued != (rule == "continue"))
            throw new InvalidOperationException($"Unexpected audio stream continuity for {rule}.");
        GD.Print($"PASS Survival match music {rule}");
    }

    private ulong? FighterId() => FindChildren("Fighter1", "Sprite2D", true, false).OfType<Sprite2D>()
        .FirstOrDefault(fighter => fighter.IsVisibleInTree() && !fighter.IsQueuedForDeletion())?.GetInstanceId();

    private AudioStreamWav? MusicStream() =>
        (FindChild("BackgroundMusic", recursive: true, owned: false) as AudioStreamPlayer)?.Stream as AudioStreamWav;

    private async Task WalkCooperative()
    {
        await WaitFor(() => FocusText() == "Mission", "Mission");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Survival", "Survival");
        await Press(Key.S);
        await WaitFor(() => FocusText() == "Survival Co-op", "Survival Co-op");
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "cooperative formation");
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Survival Co-op" && !Visible("TeamModeMenu"), "cancel to selected mission");
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "reopened cooperative formation");
        await Press(Key.J);
        await WaitFor(() => !Visible("TeamModeMenu"), "cooperative roster");
        await Press(Key.F);
        await Press(Key.J);
        await WaitFor(() => Visible("TeamModeMenu"), "CPU team format");
        await Press(Key.K);
        await WaitFor(() => Visible("ScreenpackStageCaption"), "stage selection");
        await Press(Key.Right);
        await Press(Key.J);
        await WaitFor(Fighters, "cooperative battle");
        if (Visible("ScreenpackVersus"))
            throw new InvalidOperationException("Survival Co-op should start after the character and stage selection.");
        await WaitFor(() => Visible("ScreenpackResultsText"), "cooperative results", 1800);
        await Press(Key.K);
        await WaitFor(() => FocusText() == "Survival Co-op" && !Fighters(), "Mission focus after cooperative results");
    }

    private string? FocusText() => (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private bool Visible(string name) => FindChildren(name, "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private bool Fighters() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Count(fighter => fighter.IsVisibleInTree() && fighter.Texture is not null) >= 2;

    private async Task WaitFor(Func<bool> predicate, string checkpoint, int limit = 120)
    {
        for (int tick = 0; tick < limit && !predicate(); tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (!predicate()) throw new InvalidOperationException($"Survival timed out waiting for {checkpoint}, focus {FocusText()}.");
    }

    private async Task Press(Key key)
    {
        SendKey(key, true);
        await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        SendKey(key, false);
        for (int tick = 0; tick < 4; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
    }
}
