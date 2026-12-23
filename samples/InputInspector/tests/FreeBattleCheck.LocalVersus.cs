using System;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class FreeBattleCheck
{
    private async Task CheckLocalVersusRematch()
    {
        await WaitFor(() => FocusText() == "VS Mode", "Local VS title");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Local VS", "Local VS menu");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Robot Duelist", "first roster");
        // Neither side will use its default cell; the second selection must remember both.
        await Press(Key.D);
        await WaitFor(() => FocusText() == "Hit Confirm", "P1 alternate fighter");
        await Press(Key.Left);
        await SelectLocalCharacters();
        await Press(Key.D);
        await Press(Key.F);
        if (OS.GetCmdlineUserArgs().Contains("--single-versus-skip"))
        {
            await WaitFor(() => Visible("ScreenpackStageCaption") && FocusText() is null, "single Local VS screen");
            await CheckSingleVersusSkip(OS.GetCmdlineUserArgs().Contains("--controller-two"), freeBattle: false);
            return;
        }
        if (OS.GetCmdlineUserArgs().Contains("--local-versus-cancel-preload"))
        {
            await WaitFor(() => Visible("ScreenpackStageCaption") && FocusText() is null, "VS preload page");
            await Press(Key.Escape);
            await WaitFor(() => Fighters() == 0 && FocusText() == "Hit Confirm", "preload cancellation to roster");
            for (int i = 0; i < 20; i++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
                if (Fighters() != 0 || FocusText() != "Hit Confirm")
                    throw new InvalidOperationException("The cancelled VS selection launched or changed the roster.");
            }
            GD.Print("PASS cancelled Local VS preload stays at roster");
            await SelectLocalCharacters();
            await Press(Key.F);
        }
        await WaitFor(() => Fighters() == 2, "first Local VS match", limit: 300);
        if (OS.GetCmdlineUserArgs().Contains("--local-versus-play-attack"))
            await LocalVersusAttack(Key.F);
        await WaitFor(() => Fighters() == 0 && FocusText() == "Hit Confirm", "first settlement to retained roster", limit: 900);
        await SelectLocalCharacters();
        await Press(Key.F);
        await WaitFor(() => Fighters() == 2, "second Local VS match", limit: 300);
        if (OS.GetCmdlineUserArgs().Contains("--local-versus-play-attack"))
            await LocalVersusAttack(Key.J);
        await WaitFor(() => Fighters() == 0 && FocusText() == "Hit Confirm", "second settlement to retained roster", limit: 900);
        await Press(Key.Escape);
        await WaitFor(() => FocusText() is "Local VS" or "VS Mode", "explicit cancel to title");
        GD.Print("PASS two Local VS matches keep both fighter cursors and the stage; only explicit cancel returns to title");
    }

    private async Task CheckSingleVersusSkip(bool second, bool freeBattle)
    {
        // The fixture binds done=a, skip=x and extends time well beyond the observation window.
        await Press(Key.Tab); // Original Start must no longer skip.
        await Press(second ? Key.I : Key.T); // Unrelated y on the active controller.
        if (freeBattle) await Press(second ? Key.R : Key.U); // The CPU side cannot skip.
        if (Fighters() != 0 || !Visible("ScreenpackStageCaption"))
            throw new InvalidOperationException("An unrelated or non-human VS input started the match.");
        await Press(second ? Key.U : Key.R);
        await WaitFor(() => Fighters() == 2, "human x left the VS screen before timeout", limit: 150);
        GD.Print($"PASS single VS skip controller={(second ? 2 : 1)} freeBattle={freeBattle}");
    }

    private async Task LocalVersusAttack(Key key)
    {
        for (int i = 0; i < 8; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await Press(key);
    }

    private async Task SelectLocalCharacters()
    {
        await Press(Key.F);
        await Press(Key.J);
        await WaitFor(() => Visible("ScreenpackStageCaption"), "stage selection");
    }
}
