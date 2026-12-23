using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;

public partial class FreeBattleCheck
{
    private async Task CheckSimul()
    {
        await WaitFor(() => FocusText() == "VS Mode", "VS Mode");
        await Press(Key.F);
        await WaitFor(() => FocusText() == "Quick Match", "Quick Match");
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "first team");
        await Press(Key.S);
        await Press(Key.F);
        await WaitFor(() => FocusText() == "North" && !Visible("TeamModeMenu"), "Simul P1 roster");
        await Press(Key.G);
        await WaitFor(() => FocusText() == "Ridge", "Simul P3 roster");
        await Press(Key.F);
        await WaitFor(() => Visible("TeamModeMenu"), "opponent team");
        await Press(Key.S);
        await Press(Key.G);
        await WaitFor(() => !Visible("TeamModeMenu"), "Simul P2 roster");
        await Press(Key.F);
        await Press(Key.G);
        await WaitFor(() => Visible("ScreenpackStageCaption"), "stage chooser");
        await Press(Key.D);
        await Press(Key.F);
        await WaitFor(() => Visible("ScreenpackStageCaption") && FocusText() is null, "Simul VS screen");
        await Press(Key.F);
        await WaitFor(() => Fighters() == 4, "four real Simul fighters", limit: 240);
        if (OS.GetCmdlineUserArgs().Contains("--simul-selection-only"))
        {
            // Let the real fighters enter active play and emit their slot/palette
            // witnesses. Do not require playback or a rendering backend in this check.
            for (int frame = 0; frame < 240; frame++)
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            GD.Print("PASS Quick Match Simul entered battle with four selected fighters");
            return;
        }

        // DefaultConfig enables StereoEffects=1, so MatchSoundPlayer spawns AudioStreamPlayer2D for panned voices.
        await WaitFor(() => FindChildren("P*_Voice*", "", true, false)
            .Count(node => node is AudioStreamPlayer { Stream: AudioStreamWav }
                or AudioStreamPlayer2D { Stream: AudioStreamWav }) == 4, "four fighter sound banks");
        await SaveSimulFrame();
        CheckSimulFighters();
        await Press(Key.D, frames: 5);
        await Press(Key.Left, frames: 5);
        for (int attempt = 0; attempt < 12 && Fighters() > 0 && !Visible("VictoryScreen"); attempt++)
            await Press(Key.F);
        if (OS.GetCmdlineUserArgs().Contains("--simul-victory"))
        {
            await WaitFor(() => Visible("VictoryScreen"), "Simul Victory Screen", limit: 900);
            await Press(Key.Escape);
            await WaitFor(() => !Visible("VictoryScreen"), "cancel the authored Victory Screen");
        }
        await WaitFor(() => Visible("TeamModeMenu") && Fighters() == 0, "Simul settlement and reselection", limit: 900);
        await Press(Key.Escape);
        await WaitFor(() => FocusText() == "Quick Match", "return to Quick Match");
        GD.Print("PASS Quick Match Simul selects and presents four fighters, accepts fight input and returns");
    }

    private static Color[] SimulColors() => [Color.Color8(37, 215, 99), Color.Color8(147, 68, 212),
        Color.Color8(230, 63, 37), Color.Color8(246, 211, 46)];

    private void CheckSimulFighters()
    {
        var colors = SimulColors();
        int[] rates = [8000, 16000, 12000, 24000];
        for (int index = 0; index < colors.Length; index++)
        {
            int slot = index + 1;
            var fighter = (Sprite2D?)FindChild($"Fighter{slot}", owned: false);
            using var art = fighter?.Texture?.GetImage();
            if (art is null || !HasColor(art, colors[index], art.GetHeight()))
                throw new InvalidOperationException($"The displayed fighter for slot {slot} did not use its selected palette.");
            var voiceNode = FindChildren($"P{slot}_Voice*", "", true, false)
                .FirstOrDefault(node => node is AudioStreamPlayer or AudioStreamPlayer2D);
            var stream = voiceNode switch
            {
                AudioStreamPlayer mono => mono.Stream,
                AudioStreamPlayer2D stereo => stereo.Stream,
                _ => null,
            };
            if (stream is not AudioStreamWav sample || sample.MixRate != rates[index])
                throw new InvalidOperationException($"The fighter in slot {slot} did not use its own sound bank.");
        }
    }

    private async Task SaveSimulFrame()
    {
        var args = OS.GetCmdlineUserArgs();
        int index = Array.IndexOf(args, "--simul-evidence");
        if (index < 0) return;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = GetViewport().GetTexture().GetImage();
        if (image.SavePng(Path.Combine(args[index + 1], "battle.png")) != Error.Ok)
            throw new IOException("Couldn't save Simul battle.");
        if (image.GetPixel(image.GetWidth() - 1, image.GetHeight() - 1) != Colors.Black)
            throw new InvalidOperationException("The stage without authored graphics did not keep its original black backdrop.");
        foreach (var color in SimulColors())
            if (!HasColor(image, color, image.GetHeight() / 3))
                throw new InvalidOperationException($"Missing Simul HUD color {color}.");
    }
}
