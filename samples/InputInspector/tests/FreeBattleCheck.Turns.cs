using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class FreeBattleCheck
{
    private async Task CheckTurns()
    {
        bool remap = OS.GetCmdlineUserArgs().Contains("--turns-explicit-remap");
        var starter = Color.Color8(230, 63, 37);
        var reserveNative = Color.Color8(44, 78, 230);
        var reserveSelected = Color.Color8(37, 215, 99);
        var opponentNative = Color.Color8(147, 68, 212);
        var opponentSelected = Color.Color8(248, 100, 202);
        var reserve = remap ? reserveSelected : reserveNative;
        var opponent = remap ? opponentSelected : opponentNative;
        await WaitFor(() => FocusText() == "VS Mode", "VS Mode");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Quick Match", "Quick Match");
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "first team");
        await Press(Key.S);
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Reserve", "first team member");
        await Press(Key.G);
        await WaitFor(() => FocusText() == "Starter", "original cursor advance past the reserved first member");
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "second team");
        await Press(Key.G);
        await WaitFor(() => !Visible("TeamModeMenu"), "CPU roster");
        await Press(Key.G);
        await WaitFor(() => Visible("ScreenpackStageCaption"), "stage chooser");
        await Press(Key.D);
        await Press(Key.F);
        await WaitFor(() => Visible("ScreenpackStageCaption") && FocusText() is null, "Versus order");
        await Press(Key.G);
        if (Fighters() != 0) throw new InvalidOperationException("Choosing order should leave the VS screen awaiting confirmation.");
        await Press(Key.F);
        await WaitFor(() => FighterHasColor(1, starter) && Fighters() == 2, "reordered starter sprite");
        if (!FighterHasColor(2, opponent))
            throw new InvalidOperationException($"The round-one Single opponent has the wrong battle palette. Expected {opponent}.");
        await SaveTurnsFrame("starter", starter, opponent);
        await WaitFor(() => FighterHasColor(1, reserveNative) || FighterHasColor(1, reserveSelected),
            "reserve replacement sprite", limit: 900);
        if (!FighterHasColor(1, reserve) || !FighterHasColor(2, opponent))
            throw new InvalidOperationException($"The rotated battle palettes are incorrect. Expected reserve {reserve}, opponent {opponent}.");
        await SaveTurnsFrame("reserve", reserve, opponent);
        for (int attempt = 0; attempt < 12 && Fighters() != 0; attempt++) await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu") && Fighters() == 0, "settlement and reselection", limit: 900);
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Quick Match", "return to Quick Match");
        GD.Print("PASS Quick Match picks both Turns members and their palettes, changes their VS order, rotates on knockout, and returns");
    }

    private bool FighterHasColor(int side, Color color)
    {
        var fighter = FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
            .Where(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null)
            .OrderBy(sprite => sprite.Position.X).ElementAtOrDefault(side - 1);
        using var image = fighter?.Texture?.GetImage();
        return image is not null && HasColor(image, color, image.GetHeight());
    }

    private async Task SaveTurnsFrame(string name, Color first, Color second)
    {
        var args = OS.GetCmdlineUserArgs();
        int index = Array.IndexOf(args, "--turns-evidence");
        if (index < 0) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        string file = Path.Combine(args[index + 1], name + ".png");
        if (image.SavePng(file) != Error.Ok) throw new IOException($"Couldn't save {file}.");
        if (!HasColor(image, first, image.GetHeight() / 4) || !HasColor(image, second, image.GetHeight() / 4))
            throw new InvalidOperationException($"The rendered HUD does not share the battle palettes at {name}.");
    }

    private static bool HasColor(Image image, Color color, int height)
    {
        for (int y = 0; y < height; y++)
            for (int x = 0; x < image.GetWidth(); x++)
                if (image.GetPixel(x, y) is { A8: > 0 } pixel &&
                    pixel.R8 == color.R8 && pixel.G8 == color.G8 && pixel.B8 == color.B8)
                    return true;
        return false;
    }
}
