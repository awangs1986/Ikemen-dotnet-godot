using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core.Sprites;

/// <summary>Exercises original settings in the regular menu and observes the next Arcade match.</summary>
public partial class ArcadeGameSettingsCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            string root = args[1];
            if (args.Contains("--red-life"))
            {
                await CheckRedLife(root, args.Contains("--return-without-saving"), args.Contains("--reopen"));
                GetTree().Quit();
                return;
            }
            if (args.Contains("--turns-recovery"))
            {
                await CheckTurnsRecovery(root, args.Contains("--return-without-saving"),
                    args.Contains("--reopen"), args.Contains("--legacy-off-grid"));
                GetTree().Quit();
                return;
            }
            if (args.Contains("--point-bars"))
            {
                await CheckPointBars(root, args.Contains("--guard-bar"), args.Contains("--stun-bar"));
                GetTree().Quit();
                return;
            }
            bool ramp = args.Contains("--arcade-ramping"), team = args.Contains("--palette-team");
            bool active = args.Contains("--palette-random") || args.Contains("--arcade-ramping-on");
            bool save = !args.Contains("--return-without-saving");
            string option = ramp ? "AI Ramping" : "Arcade Palette";
            string on = option + (ramp ? "    Variable" : "    Shuffle");
            string off = option + (ramp ? "    Fixed" : "    Preferred");
            string configKey = ramp ? "AI.Ramping" : "AI.RandomColor";
            await Enter("Options");
            await Enter("Game Settings");
            await FocusItem(off);
            await Press(Key.D);
            await WaitFor(() => FocusText() == on, "add toggles the option");
            await Press(Key.A);
            await WaitFor(() => FocusText() == off, "subtract toggles the option");
            await Press(Key.F);
            await WaitFor(() => FocusText() == on, "confirm toggles the option");
            if (!active)
            {
                await Press(Key.F);
                await WaitFor(() => FocusText() == off, "restore the original option");
            }
            CheckSaved(root, configKey, expected: false);
            await Press(Key.Escape);
            await Enter(save ? "Save and Return" : "Return Without Saving");
            await FocusItem(team ? "Team Arcade" : "Arcade");
            CheckSaved(root, configKey, save && active);
            await StartArcadeFight(team);

            if (ramp)
            {
                int level = active ? 3 : 5;
                await CheckAiLevel(root, level);
                GD.Print($"PASS Arcade AI Ramping {(active ? "on" : "off")} reaches AILevel {level} with {(save ? "saved" : "in-session")} settings");
            }
            else
            {
                CheckFighters(root, active);
                GD.Print($"PASS {(team ? "Team Arcade Single" : "Arcade")} {(active ? "Random" : "Default")} saves and reaches the combat palettes");
            }
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task StartArcadeFight(bool team)
    {
        await Press(Key.F);
        if (team) await ConfirmSingleTeam("player team mode chooser");
        await Enter("Grove");
        if (team) await ConfirmSingleTeam("CPU team mode chooser after player selection");
        await WaitFor(() => Visible("ArcadeVersus"), "Arcade VS Screen");
        SendKey(Key.F, true);
        try { await WaitFor(() => Fighters().Length == 2, "actual match sprites"); }
        finally { SendKey(Key.F, false); }
    }

    private async Task ConfirmSingleTeam(string checkpoint)
    {
        await WaitFor(() => Visible("TeamModeMenu") && !Visible("TeamSelectionFade"), checkpoint);
        await Press(Key.F);
    }

    private static void CheckSaved(string root, string key, bool expected)
    {
        string[] setting = File.ReadLines(Path.Combine(root, "save/config.ini"))
            .Select(line => line.Split('=', 2, StringSplitOptions.TrimEntries))
            .Single(parts => parts.Length == 2 && parts[0].Equals(key, StringComparison.OrdinalIgnoreCase));
        if ((setting[1] is "1" or "true") != expected)
            throw new InvalidDataException($"Unexpected saved {key}, expected {expected}.");
    }

    private async Task CheckAiLevel(string root, int expected)
    {
        string path = Path.Combine(root, "chars/hit-confirm/robot.sff");
        var sprites = IndexedSpriteArchive.Decode(File.ReadAllBytes(path), path);
        // The authored CPU state selects an image only when its live AILevel matches the action.
        int imageIndex = expected == 3 ? 0 : 1;
        var pixels = sprites.Rgba(sprites.Find(20, imageIndex)!, 2);
        await WaitFor(() =>
        {
            using var image = Fighters().MaxBy(fighter => fighter.Position.X)?.Texture.GetImage();
            return image is not null && image.GetData().SequenceEqual(pixels);
        }, $"CPU animation from AILevel {expected}");
    }

    private void CheckFighters(string root, bool random)
    {
        string path = Path.Combine(root, "chars/hit-confirm/robot.sff");
        var sprites = IndexedSpriteArchive.Decode(File.ReadAllBytes(path), path);
        var idle = sprites.Find(0, 0)!;
        var fighters = Fighters();
        using var human = fighters.MinBy(fighter => fighter.Position.X)!.Texture.GetImage();
        using var cpu = fighters.MaxBy(fighter => fighter.Position.X)!.Texture.GetImage();
        if (!human.GetData().SequenceEqual(sprites.Rgba(idle, 1)))
            throw new InvalidDataException("P1 did not retain the input-selected palette.");
        var expected = sprites.Rgba(idle, 2);
        if (random)
        {
            var indices = idle.Indices.Span;
            Array.Clear(expected);
            for (int pixel = 0; pixel < indices.Length; pixel++)
            {
                if (indices[pixel] == 0) continue;
                int offset = 4 * pixel;
                (expected[offset], expected[offset + 1], expected[offset + 2], expected[offset + 3]) = (16, 222, 96, 255);
            }
        }
        if (!cpu.GetData().SequenceEqual(expected))
            throw new InvalidDataException($"P2 did not receive the {(random ? "ACT slot 3" : "first authored default slot 2")}.");
    }

    private Sprite2D[] Fighters() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Where(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null).ToArray();

    private bool Visible(string name) => FindChildren(name, "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private string? FocusText() => (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private async Task Enter(string text)
    {
        await FocusItem(text);
        await Press(Key.F);
    }

    private async Task FocusItem(string text)
    {
        // The next page owns focus before its fade has opened the input window.
        await WaitFor(() => FocusText() is not null && !FindChildren("TitleFade", "ColorRect", true, false)
            .OfType<ColorRect>().Any(fade => fade.IsVisibleInTree() && fade.MouseFilter == Control.MouseFilterEnum.Stop), text);
        for (int row = 0; row < 60 && FocusText() != text; row++) await Press(Key.Down);
        if (FocusText() != text) throw new InvalidOperationException($"Could not focus '{text}', got '{FocusText()}'.");
    }

    private async Task WaitFor(Func<bool> ready, string checkpoint)
    {
        for (int tick = 0; tick < 180 && !ready(); tick++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        if (!ready()) throw new InvalidOperationException($"Timed out at {checkpoint} with focus '{FocusText()}'.");
    }

    private async Task Press(Key key)
    {
        SendKey(key, true);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        SendKey(key, false);
        for (int tick = 0; tick < 3; tick++) await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }
}
