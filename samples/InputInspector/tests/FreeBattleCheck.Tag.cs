using System;
using System.IO;
using System.Threading.Tasks;
using Godot;

public partial class FreeBattleCheck
{
    private async Task CheckTag()
    {
        await WaitFor(() => FocusText() == "VS Mode", "VS Mode");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Quick Match", "Quick Match");
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "first team");
        await Press(Key.S);
        await Press(Key.F);
        await WaitFor(() => FocusText() == "North" && !Visible("TeamModeMenu"), "Tag P1 roster");
        await Press(Key.G);
        await WaitFor(() => FocusText() == "Ridge", "Tag P3 roster");
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "opponent team");
        await Press(Key.S);
        await Press(Key.G);
        await WaitFor(() => !Visible("TeamModeMenu"), "Tag P2 roster");
        await Press(Key.F);
        await Press(Key.G);
        await WaitFor(() => Visible("ScreenpackStageCaption"), "stage chooser");
        await Press(Key.D);
        await Press(Key.F);
        await WaitFor(() => Visible("ScreenpackStageCaption") && FocusText() is null, "Tag VS screen");
        await Press(Key.F);
        await WaitFor(() => PlaysTag(1) && !PlaysTag(3) && PlaysTag(2) && !PlaysTag(4),
            "both original Tag partners leave the stage", limit: 360);
        await SaveTagFrame("before-switch", SimulColors()[0], SimulColors()[2]);
        for (int attempt = 0; attempt < 10 && !PlaysTag(3); attempt++)
            await Press(Key.E);
        await WaitFor(() => PlaysTag(3) && !PlaysTag(1), "human switches to their original Tag partner", limit: 240);
        await SaveTagFrame("after-switch", SimulColors()[2], SimulColors()[0]);
        await Press(Key.D, frames: 5);
        for (int attempt = 0; attempt < 20 && !Visible("VictoryScreen"); attempt++)
            await Press(Key.F);
        await WaitFor(() => Visible("VictoryScreen"), "Tag Victory Screen", limit: 900);
        await Press(Key.Escape);
        await WaitFor(() => Visible("TeamModeMenu") && Fighters() == 0, "Tag settlement and reselection", limit: 900);
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Quick Match", "return to Quick Match");
        GD.Print("PASS Quick Match Tag switches its active fighter and settles before returning to selection");
    }

    private bool PlaysTag(int slot) => FindChild($"Fighter{slot}", owned: false) is Sprite2D { Texture: not null } fighter &&
        fighter.IsVisibleInTree();

    private async Task SaveTagFrame(string checkpoint, Color leader, Color partner)
    {
        var args = OS.GetCmdlineUserArgs();
        int index = Array.IndexOf(args, "--tag-evidence");
        if (index < 0) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (image.SavePng(Path.Combine(args[index + 1], checkpoint + ".png")) != Error.Ok)
            throw new IOException($"Couldn't save Tag frame {checkpoint}.");
        if (!HasRegionColor(leader, 10, 45) || !HasRegionColor(partner, 65, 110))
            throw new InvalidOperationException($"Tag HUD portraits are out of order at {checkpoint}.");

        bool HasRegionColor(Color color, int left, int right)
        {
            for (int y = 30; y < 58; y++)
                for (int x = left; x < right; x++)
                    if (image.GetPixel(x, y).IsEqualApprox(color)) return true;
            return false;
        }
    }
}
