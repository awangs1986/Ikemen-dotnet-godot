using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class FreeBattleCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            const string musicArg = "--versus-music=";
            if (OS.GetCmdlineUserArgs().FirstOrDefault(arg => arg.StartsWith(musicArg, StringComparison.Ordinal)) is { } variant)
            {
                await CheckVersusMusic(variant[musicArg.Length..]);
                DesktopExit.Quit(this, drainPlayback: true);
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--local-versus-rematch"))
            {
                await CheckLocalVersusRematch();
                DesktopExit.Quit(this, drainPlayback: true);
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--bonus-route"))
            {
                await CheckBonusGames();
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--simul-route"))
            {
                await CheckSimul();
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--tag-route"))
            {
                await CheckTag();
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--turns-route"))
            {
                await CheckTurns();
                GetTree().Quit();
                return;
            }
            if (OS.GetCmdlineUserArgs().Contains("--team-versus-route"))
            {
                await CheckTeamVersus();
                GetTree().Quit();
                return;
            }
            bool remapped = OS.GetCmdlineUserArgs().Contains("--controller-two");
            Key confirm = remapped ? Key.J : Key.F;
            Key enemyTeamConfirm = remapped ? Key.K : Key.G;
            Key inactiveConfirm = remapped ? Key.F : Key.J;
            Key stageNext = remapped ? Key.D : Key.Right;

            await WaitFor(() => FocusText() == "VS Mode", "VS Mode");
            await Press(confirm);
            await WaitFor(() => FocusText() == "Quick Match", "Quick Match");
            await Press(confirm);
            if (remapped)
            {
                await WaitFor(() => FocusText() == "Robot Duelist" && !Visible("TeamModeMenu"), "remapped first team confirmation");
                await Press(inactiveConfirm);
                if (Visible("TeamModeMenu")) throw new InvalidOperationException("The inactive controller selected a character.");
            }
            else
            {
                await WaitFor(() => Visible("TeamModeMenu") && Fighters() == 0, "Quick Match team selection");
                await Press(inactiveConfirm);
                if (!Visible("TeamModeMenu")) throw new InvalidOperationException("The inactive controller confirmed the first team.");
            }
            await SelectBoth(confirm, enemyTeamConfirm, firstTeamConfirmed: remapped);
            await Press(stageNext);
            await Press(confirm);
            await WaitFor(() => Visible("ScreenpackStageCaption") && FocusText() is null, "Versus presentation");
            if (OS.GetCmdlineUserArgs().Contains("--single-versus-skip"))
            {
                await CheckSingleVersusSkip(remapped, freeBattle: true);
                DesktopExit.Quit(this, drainPlayback: true);
                return;
            }
            await Press(Key.Escape);
            await WaitFor(() => Visible("TeamModeMenu") && Fighters() == 0, "reselection after Versus cancellation");
            await SelectBoth(confirm, enemyTeamConfirm);
            await Press(confirm);
            await WaitFor(() => Fighters() == 2, "both authored fighters in Quick Match");
            await Press(stageNext, frames: 5);
            GD.Print("quick-match inactive controller sampled");
            await Press(remapped ? Key.Right : Key.D, frames: 5);
            if (OS.GetCmdlineUserArgs().Contains("--expect-victory"))
            {
                await WaitFor(() => Visible("VictoryScreen"), "authored Victory Screen after settlement", limit: 900);
                await Press(Key.Escape);
                await WaitFor(() => !Visible("VictoryScreen"), "Victory Screen cancellation");
                GD.Print("PASS Free Battle presented the authored Victory Screen before returning to selection");
            }
            await WaitFor(() => Visible("TeamModeMenu") && Fighters() == 0, "reselection after settlement", limit: 900);
            await Press(Key.Escape);
            await WaitFor(() => FocusText() == "Quick Match", "return to the VS Mode submenu");
            SendKey(confirm, true);
            SendKey(confirm, false);
            await WaitFor(() => Visible("TeamModeMenu"), "team options after reopening");
            await Press(remapped ? Key.Down : Key.S);
            await Press(confirm);
            await WaitFor(() => !Visible("TeamModeMenu") && FocusText() == "Robot Duelist",
                "Tag roster after confirming the team");
            await Press(Key.Escape);
            await WaitFor(() => FocusText() == "Quick Match", "return after cancelling Tag selection");
            GD.Print("PASS Quick Match selects both teams and fighters, handles Versus cancellation, settles and returns to its menu");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error.Message);
            GetTree().Quit(1);
        }
    }

    private async Task CheckBonusGames()
    {
        await WaitFor(() => FocusText() == "Mission", "Mission");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Bonus Games", "Bonus Games");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Ridge", "first bonus opponent");
        await Press(Key.S);
        await WaitFor(() => FocusText() == "Vale", "second bonus opponent");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "North", "Bonus Games fighter selection");
        await Press(Key.F);
        await WaitFor(() => Fighters() == 2, "Bonus Games fight on its assigned stage");
        await WaitFor(() => MusicVoice()?.Stream is AudioStreamWav, "Bonus Games round music");
        var music = MusicVoice()!;
        var round = (AudioStreamWav)music.Stream;
        var (volumeScale, loopStart, loopEnd) = round.MixRate switch
        {
            48000 => (80, 100, 200),
            32000 => (70, 150, 250),
            _ => throw new InvalidOperationException($"Bonus Games round music has unexpected sample rate {round.MixRate}.")
        };
        var setup = FindChildren("*", "Node", true, false).OfType<VersusMode>().Single().Startup;
        if (round.LoopBegin != loopStart || round.LoopEnd != loopEnd ||
            !Mathf.IsEqualApprox(music.VolumeLinear, (float)setup.Configuration.BackgroundMusicGain(volumeScale)))
            throw new InvalidOperationException("Bonus Games round music did not keep the selected candidate's inline options.");
        await WaitFor(() => MusicVoice()?.Stream is AudioStreamWav { MixRate: 12000 }, "Bonus Games low-life music");
        await WaitFor(() => MusicVoice()?.Stream is AudioStreamWav { MixRate: 44100 }, "Bonus Games winner music", 1200);
        await WaitFor(() => Fighters() == 0 && FocusText() == "North", "Bonus Games reselection after settlement", 1200);
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Vale", "Bonus Games opponent menu after cancellation");
        GD.Print("PASS Bonus Games selects one fighter, fights the chosen opponent and returns to its menu");
    }

    private AudioStreamPlayer? MusicVoice() =>
        FindChildren("BackgroundMusic", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>().SingleOrDefault();

    private async Task SelectBoth(Key confirm, Key enemyTeamConfirm, bool firstTeamConfirmed = false)
    {
        if (!firstTeamConfirmed) await Press(confirm);
        await WaitFor(() => FocusText() == "Robot Duelist", "first character cursor");
        await Press(confirm);
        await WaitFor(() => Visible("TeamModeMenu"), "second team menu");
        await Press(confirm);
        if (!Visible("TeamModeMenu")) throw new InvalidOperationException("The first side's binding selected the second team.");
        await Press(enemyTeamConfirm);
        await WaitFor(() => !Visible("TeamModeMenu"), "second character cursor");
        await Press(confirm);
        await WaitFor(() => Visible("ScreenpackStageCaption"), "stage selection");
    }

    private string? FocusText() => (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private bool Visible(string name) => FindChildren(name, "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private int Fighters() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Count(fighter => fighter.IsVisibleInTree() && fighter.Texture is not null);

    private async Task WaitFor(Func<bool> condition, string checkpoint, int limit = 120)
    {
        for (int tick = 0; tick < limit && !condition(); tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        if (!condition()) throw new InvalidOperationException($"Timed out at {checkpoint}, focus {FocusText()}.");
    }

    private async Task Press(Key key, int frames = 1)
    {
        SendKey(key, true);
        for (int tick = 0; tick < frames; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        SendKey(key, false);
        for (int tick = 0; tick < 4; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }
}
