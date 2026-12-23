using System;
using System.IO;
using System.Threading.Tasks;
using Godot;

public partial class ArcadeGameSettingsCheck
{
    private static readonly Color MeterBackground = new(74 / 255f, 96 / 255f, 138 / 255f);
    private static readonly Color MeterFront = new(71 / 255f, 209 / 255f, 148 / 255f);
    private static readonly Color MeterLag = new(225 / 255f, 158 / 255f, 41 / 255f);

    private async Task CheckPointBars(string root, bool guard, bool stun)
    {
        await Enter("Options");
        await Enter("Game Settings");
        await SetPointOption("Dizzy", stun);
        await SetPointOption("Guard Break", guard);
        await Press(Key.Escape);
        await Enter("Return Without Saving");
        await FocusItem("Arcade");
        CheckSaved(root, "GuardBreak", expected: false);
        CheckSaved(root, "Dizzy", expected: false);
        await StartArcadeFight(team: false);

        using (var full = await CaptureBars(root, "opening"))
        {
            MeterPixel(full, 9, 110, guard, MeterFront, "full guard bar");
            MeterPixel(full, 40, 92, stun, MeterFront, "full stun bar");
            MeterPixel(full, 279, 92, stun, MeterBackground, "full points with inverted stun bar");
        }
        using (var partial = await CaptureBars(root, "damaged", Color.Color8(204, 35, 119)))
        {
            MeterPixel(partial, 9, 117, guard, MeterFront, "short vertical guard from its lower endpoint");
            MeterPixel(partial, 9, 111, guard, MeterLag, "lagging guard fill above the live fill");
            MeterPixel(partial, 33, 92, stun, MeterFront, "short horizontal stun from its left endpoint");
            MeterPixel(partial, 36, 92, stun, MeterBackground, "empty part of the stun bar");
            MeterPixel(partial, 288, 92, stun, MeterFront, "inverted stun from the right endpoint");
        }
        if (guard && stun)
        {
            using (var local = await CaptureBars(root, "fighter-assertion", Color.Color8(83, 219, 240)))
            {
                MeterPixel(local, 9, 117, false, MeterFront, "NoGuardBarDisplay hides P1 guard only");
                MeterPixel(local, 33, 92, true, MeterFront, "P1 stun survives the guard assertion");
                MeterPixel(local, 288, 92, false, MeterFront, "NoStunBarDisplay hides P2 stun");
            }
            using (var global = await CaptureBars(root, "all-bars-hidden", Color.Color8(222, 139, 63)))
            {
                MeterPixel(global, 9, 117, false, MeterFront, "NoBarDisplay hides guard");
                MeterPixel(global, 33, 92, false, MeterFront, "NoBarDisplay hides stun");
            }
            using var restored = await CaptureBars(root, "restored", Color.Color8(109, 231, 89));
            MeterPixel(restored, 9, 117, true, MeterFront, "guard returns after the global assertion");
            MeterPixel(restored, 33, 92, true, MeterFront, "stun returns after the global assertion");
        }
        GD.Print($"PASS in-session Dizzy={stun}, GuardBreak={guard} on the authored fight HUD");
    }

    private async Task SetPointOption(string name, bool active)
    {
        string off = name + "    No", on = name + "    Yes";
        await FocusItem(off);
        await Press(Key.A);
        await WaitFor(() => FocusText() == on, $"subtract toggles {name}");
        await Press(Key.D);
        await WaitFor(() => FocusText() == off, $"add toggles {name}");
        if (!active) return;
        await Press(Key.F);
        await WaitFor(() => FocusText() == on, $"confirm toggles {name}");
    }

    private async Task<Image> CaptureBars(string root, string label, Color? checkpoint = null)
    {
        var viewport = GetNode<DesktopGame>("DesktopGame").GameViewport!;
        for (int frame = 0; frame < 120; frame++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            var image = viewport.GetTexture().GetImage();
            if (checkpoint is { } marker && !SameColor(ScreenPixel(image, 9, 77), marker))
            {
                image.Dispose();
                continue;
            }
            if (image.SavePng(Path.Combine(root, label + ".png")) == Error.Ok) return image;
            image.Dispose();
            throw new InvalidOperationException($"Could not capture the fight HUD at {label}.");
        }
        throw new InvalidOperationException($"The fight did not render its {label} checkpoint.");
    }

    private static void MeterPixel(Image image, int x, int y, bool visible, Color expected, string message)
    {
        var color = ScreenPixel(image, x, y);
        bool Is(Color candidate) => SameColor(color, candidate);
        if (visible ? !Is(expected) : Is(MeterBackground) || Is(MeterFront) || Is(MeterLag))
            throw new InvalidDataException($"{message} at ({x}, {y}), expected {(visible ? expected : "hidden")}, got {color}.");
    }

    private static Color ScreenPixel(Image image, int x, int y) =>
        image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);

    private static bool SameColor(Color actual, Color expected) => Math.Abs(expected.R8 - actual.R8) <= 1
        && Math.Abs(expected.G8 - actual.G8) <= 1 && Math.Abs(expected.B8 - actual.B8) <= 1;
}
