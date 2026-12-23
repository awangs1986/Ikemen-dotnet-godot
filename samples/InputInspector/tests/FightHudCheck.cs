using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Checks authored life-bar artwork against the same frames as the existing quick-match tape.</summary>
public partial class FightHudCheck : Node
{
    private readonly record struct Rgb(int Red, int Green, int Blue);

    private static readonly Rgb Background = new(73, 92, 129);
    private static readonly Rgb Trail = new(153, 78, 119);
    private static readonly Rgb OriginalHigh = new(70, 203, 157);
    private static readonly Rgb AlternateHigh = new(219, 106, 173);
    private static readonly Rgb Low = new(228, 117, 67);
    private static readonly Rgb Cap = new(201, 221, 243);
    private static readonly Rgb IntroCap = new(140, 170, 193);
    private static readonly Rgb ActionFront = new(122, 109, 248);
    private static readonly Rgb ActionOpening = new(228, 173, 91);
    private static readonly Rgb ActionHolding = new(109, 70, 180);
    private static readonly Rgb EmptyWin = new(48, 104, 91), NormalWin = new(233, 181, 72), OpeningWin = new(132, 92, 206);
    private static readonly Rgb WinTop = new(218, 228, 245), ClutchWin = new(253, 181, 50), PerfectWin = new(210, 238, 123);
    private static readonly Rgb WinCount = new(149, 225, 81);

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            bool alternate = args.Contains("--alternate-hud-check");
            Rgb high = alternate ? AlternateHigh : OriginalHigh;
            string content = args[1];
            if (args.Contains("--demo-hud-check"))
            {
                await CheckDemoHud(content, args.Contains("--alternate-hud-check"));
                return;
            }
            for (int wait = 0; wait < 120; wait++)
            {
                await DrawFrame();
                if (!FightersVisible()) continue;
                if (args.Contains("--countdown-truetype-check"))
                {
                    await CheckTrueTypeCountdown(content, args.Contains("--countdown-truetype-subpixel-check"));
                    return;
                }
                if (args.Contains("--wobble-hud-check"))
                {
                    await CheckWobbleHudLayers(content);
                    return;
                }
                if (args.Contains("--countdown-indexed-soft-blend-check"))
                {
                    await CheckCountdownIndexedSoftBlend(content);
                    return;
                }
                if (args.Contains("--countdown-indexed-blend-check"))
                {
                    await CheckCountdownIndexedBlend(content);
                    return;
                }
                if (args.Contains("--countdown-partial-blend-check"))
                {
                    await CheckCountdownPartialBlend(content, args);
                    return;
                }
                if (args.Contains("--countdown-blend-check"))
                {
                    await CheckCountdownBlend(content, args);
                    return;
                }
                if (args.Contains("--hidden-countdown-check"))
                {
                    await CheckHiddenCountdown(content, args.Contains("--countdown-only"), args.Contains("--countdown-art-check"));
                    return;
                }
                if (args.Contains("--debug-shortcuts-check"))
                {
                    await CheckDebugShortcuts(content, args.Contains("--debug-keys-enabled"));
                    return;
                }
                if (args.Contains("--readout-hud-check"))
                {
                    await CheckReadouts(content);
                    return;
                }
                if (args.Contains("--check-power-bars"))
                {
                    await CheckPowerBars(content);
                    return;
                }
                if (args.Contains("--check-life-shear"))
                {
                    using var sheared = Capture(content, "shear", 0);
                    CheckShear(sheared, args.Contains("--large-life-layout"));
                    return;
                }
                using (var first = Capture(content, "full", 0))
                {
                    Pixel(first, 45, 23, high, "full life high threshold");
                    Pixel(first, 114, 23, high, "left front before its top layer");
                    Pixel(first, 115, 23, Cap, "left top over the front");
                    Pixel(first, 115, 24, high, "transparent static top reveals the front sprite");
                    Pixel(first, 205, 23, IntroCap, "right top starts its AIR action");
                    Pixel(first, 284, 23, high, "right full bar includes its far endpoint");
                    Pixel(first, 141, 62, new(70, 210, 130), "99-count timer uses its alternate font layout");
                }
                int firstActionFrame = -1;
                for (int frame = 1; frame <= 94; frame++)
                {
                    await DrawFrame();
                    if (frame == 7)
                    {
                        using var cap = Capture(content, "animated-cap", frame);
                        Pixel(cap, 205, 23, Cap, "right top advances its authored AIR action");
                    }
                    if (frame <= 40)
                    {
                        using var image = GetViewport().GetTexture().GetImage();
                        if (firstActionFrame < 0 && IsPixel(image, 121, 45, ActionFront))
                        {
                            firstActionFrame = frame;
                            Pixel(image, 120, 44, ActionOpening, "first action frame shows its first AIR background");
                        }
                        else if (firstActionFrame >= 0 && frame == firstActionFrame + 1)
                        {
                            Pixel(image, 120, 44, ActionHolding, "action background advances while its front remains visible");
                            Pixel(image, 121, 45, ActionFront, "script-selected sprite draws over its background");
                        }
                        else if (firstActionFrame >= 0 && frame == firstActionFrame + 8 &&
                            IsPixel(image, 121, 45, ActionFront))
                            throw new InvalidDataException("The expired action sprite is still visible.");
                    }
                    if (frame == 64)
                    {
                        using var before = Capture(content, "before-contact", frame);
                        Pixel(before, 50, 23, high, "left bar is full before contact");
                    }
                    if (frame == 65)
                    {
                        using var after = Capture(content, "first-contact", frame);
                        Pixel(after, 50, 23, alternate ? Trail : Background, "descending range exposes the authored damage trail on contact");
                        Pixel(after, 51, 23, Low, "left smoothing moves the clipped edge to x=51");
                        Pixel(after, 114, 23, Low, "left switches threshold on contact");
                        Pixel(after, 284, 23, high, "right life is still full");
                        Pixel(after, 140, 57, new(235, 101, 89), "98-count timer uses the base font layout");
                    }
                    if (frame == 94)
                    {
                        using var after = Capture(content, "right-hit", frame);
                        Pixel(after, 264, 23, Low, "right horizontal scale retains its left anchor");
                        Pixel(after, 265, 23, alternate ? Trail : Background, "scaled damage trail starts where the right foreground ends");
                    }
                }
                if (firstActionFrame < 0 || firstActionFrame > 32)
                    throw new InvalidDataException("The scripted lifebar action did not finish during its test window.");
                await CheckWinIcons(content, args.Contains("--alternate-hud-check"));
                GD.Print("PASS authored lifebar actions display and retire using their Fight DEF/SFF artwork");
                GD.Print("PASS authored fight life bars, AIR, directional fill and hit-frame updates");
                GD.Print("PASS authored countdown font and remaining-time layout change");
                return; // The normal quick-match host writes the full battle trace and exits.
            }
            throw new InvalidOperationException("The quick match did not show two fighters.");
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task CheckWobbleHudLayers(string content)
    {
        (int X, int Y, Rgb Tint)[] marks =
            [(162, 93, new(244, 57, 80)), (162, 113, new(66, 238, 127)), (202, 113, new(242, 183, 57))];
        using (var baseline = Capture(content, "hud-before-wobble", 0))
            foreach (var (x, y, tint) in marks)
                Pixel(baseline, x, y, tint, "authored marker before wobble");

        bool moved = false;
        for (int frame = 1; frame < 45; frame++)
        {
            await DrawFrame();
            using var image = GetViewport().GetTexture().GetImage();
            Pixel(image, marks[2].X, marks[2].Y, marks[2].Tint, "layer 2 remains anchored over wobble");
            bool lowerLayersMoved = marks.Take(2).All(mark => !IsPixel(image, mark.X, mark.Y, mark.Tint)
                && Enumerable.Range(mark.X - 37, 33).Any(x => IsPixel(image, x, mark.Y, mark.Tint)));
            if (!moved && lowerLayersMoved)
            {
                using var active = Capture(content, "hud-during-wobble", frame);
                moved = true;
            }
            else if (moved && marks.Take(2).All(mark => IsPixel(image, mark.X, mark.Y, mark.Tint)))
            {
                using var expired = Capture(content, "hud-after-wobble", frame);
                GD.Print("PASS layer 0 and layer 1 wobble together while layer 2 remains anchored");
                GetTree().Quit();
                return;
            }
        }
        throw new InvalidDataException("Authored HUD layers 0 and 1 never moved together and returned when wobble expired.");
    }

    private async Task CheckCountdownBlend(string content, string[] args)
    {
        var regularAdd = new Rgb(254, 246, 240);
        var regularSubtract = new Rgb(2, 6, 8);
        var source = new Rgb(126, 120, 116);
        var coloredOpaque = new Rgb(145, 155, 163);
        var (add, subtract, opaque, heldAdd) = args switch
        {
            _ when args.Contains("--countdown-blend-mode-three") => (new Rgb(18, 26, 32), new Rgb(238, 226, 216), coloredOpaque, regularAdd),
            _ when args.Contains("--countdown-blend-zero-time") => (regularAdd, regularSubtract, source, regularAdd),
            _ when args.Contains("--countdown-blend-only") => (regularSubtract, regularAdd, source, regularSubtract),
            _ => (new Rgb(15, 11, 9), new Rgb(241, 241, 239), coloredOpaque, regularAdd),
        };
        var samples = new (int Frame, string Name, Rgb Color)[]
        {
            (4, "add", add),
            (12, "sub", subtract),
            (22, "opaque", opaque),
            (32, args.Contains("--countdown-blend-only") ? "held-add" : "expired-add", heldAdd),
        };
        await CheckCountdownBlendPixels(content, samples);
        GD.Print("PASS countdown AIR full blend follows active invertblend and expiry");
    }

    private async Task CheckCountdownPartialBlend(string content, string[] args)
    {
        // Reference colors were sampled from the fixed Go renderer at the authored texels.
        (Rgb[] Color, Rgb[] HalfCoverage) samples = args switch
        {
            _ when args.Contains("--countdown-blend-mode-three") => (
                [new(73, 76, 78), new(209, 218, 225), new(119, 113, 108), new(113, 115, 115), new(137, 141, 144)],
                [new(100, 101, 101), new(169, 172, 175), new(124, 119, 116), new(127, 126, 124), new(133, 133, 134)]),
            _ when args.Contains("--countdown-blend-zero-time") => (
                [new(191, 186, 182), new(190, 183, 178), new(1, 3, 4), new(133, 125, 119), new(127, 123, 120)],
                [new(160, 156, 153), new(159, 154, 151), new(64, 64, 64), new(131, 126, 122), new(128, 124, 122)]),
            _ when args.Contains("--countdown-blend-only") => (
                [new(65, 66, 66), new(190, 183, 178), new(127, 123, 120), new(133, 125, 119), new(127, 123, 120)],
                [new(96, 96, 95), new(159, 154, 151), new(128, 124, 122), new(131, 126, 122), new(128, 124, 122)]),
            _ => (
                [new(55, 48, 42), new(209, 218, 225), new(121, 121, 120), new(113, 115, 115), new(137, 141, 144)],
                [new(91, 87, 83), new(169, 172, 175), new(125, 123, 122), new(127, 126, 124), new(133, 133, 134)]),
        };
        await CheckCountdownBlendPixels(content,
            [(4, "half-source", samples.Color[0]), (12, "half-destination", samples.Color[1]),
             (22, "partial-sub", samples.Color[2]), (32, "subadd", samples.Color[3]), (42, "half-opaque", samples.Color[4])],
            samples.HalfCoverage, tolerance: 0);
        GD.Print("PASS countdown AIR weighted blends follow the authored pass order");
    }

    private async Task CheckCountdownIndexedBlend(string content)
    {
        await CheckCountdownBlendPixels(content,
            [(4, "tiny-source", new(9, 8, 8)), (12, "alpha-only-dest", new(64, 63, 62)),
             (22, "alpha-transparent", new(128, 126, 124))]);
        GD.Print("PASS countdown AIR indexed blend scales source color and alpha separately");
    }

    private async Task CheckCountdownIndexedSoftBlend(string content)
    {
        // The active factor saturates both the opaque and the half-covered palette entries.
        // After expiry, ordinary subtraction must use each entry's unscaled coverage again.
        await CheckCountdownBlendPixels(content,
            [(4, "indexed-clamped-alpha", new(71, 68, 66)), (12, "indexed-expired-alpha", new(65, 66, 66))],
            [new(71, 68, 66), new(96, 96, 95)]);
        GD.Print("PASS countdown AIR clamps indexed opacity after palette coverage");
    }

    private async Task CheckCountdownBlendPixels(string content, (int Frame, string Name, Rgb Color)[] samples,
        Rgb[]? halfCoverage = null, int tolerance = 1)
    {
        int frame = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            var sample = samples[i];
            while (frame < sample.Frame)
            {
                await DrawFrame();
                frame++;
            }
            using var image = Capture(content, $"countdown-blend-{sample.Name}", frame);
            Pixel(image, 160, 77, sample.Color, sample.Name, tolerance);
            Pixel(image, 162, 77, new(128, 126, 124), "mask preserves the destination", tolerance);
            if (halfCoverage is not null)
                Pixel(image, 163, 77, halfCoverage[i], $"{sample.Name} at half coverage", tolerance);
        }
    }

    private async Task CheckHiddenCountdown(string content, bool countdownOnly, bool checkArt)
    {
        Rgb highCount = new(70, 210, 130), newCount = new(255, 255, 255);
        Rgb firstTint = checkArt ? new(64, 64, 96) : new(255, 128, 128);
        Rgb secondTint = checkArt ? new(64, 96, 144) : new(255, 191, 191);
        using var shown = Capture(content, "countdown-before-hide-bars", 0);
        Pixel(shown, 284, 23, OriginalHigh, "initial life bar");
        Pixel(shown, 141, 62, highCount, "initial countdown");
        if (checkArt)
        {
            Pixel(shown, 138, 63, new(164, 164, 164), "authored PalFX desaturates the opening countdown background");
            Pixel(shown, 143, 62, new(20, 7, 146), "authored top applies hue then inversion over the countdown glyph");
            Pixel(shown, 147, 63, new(0, 0, 0), "authored top is clipped at its window");
        }

        bool hidden = false;
        for (int frame = 1; frame < 90; frame++)
        {
            await DrawFrame();
            using var image = GetViewport().GetTexture().GetImage();
            bool barsVisible = IsPixel(image, 284, 23, OriginalHigh);
            bool countdownVisible = CountdownVisible(image);
            if (countdownOnly && !barsVisible)
                throw new InvalidDataException("NoTimeDisplay hid the life bar along with the countdown.");
            if (countdownOnly ? !countdownVisible : !barsVisible)
            {
                if (countdownVisible)
                    throw new InvalidDataException("The countdown remains visible while AssertSpecial hides the fight bars.");
                if (checkArt)
                {
                    Pixel(image, 139, 63, new(0, 0, 0), "NoTimeDisplay hides the countdown background");
                    Pixel(image, 143, 62, new(0, 0, 0), "NoTimeDisplay hides the countdown top");
                }
                if (!hidden)
                {
                    using var screenshot = Capture(content, "countdown-hidden", frame);
                    hidden = true;
                }
            }
            else if (hidden)
            {
                using var restored = Capture(content, "countdown-restored", frame);
                Pixel(restored, 140, 57, newCount, "the newly shown threshold has not applied its palette effect yet");
                if (checkArt)
                {
                    Pixel(restored, 139, 63, ActionHolding, "the background animation has advanced while hidden");
                    Pixel(restored, 138, 63, new(0, 0, 0), "the restored AIR element applies its offset");
                    Pixel(restored, 143, 62, ActionFront, "the top returns in its original colors after PalFX expires while hidden");
                }
                await DrawFrame();
                using var firstStep = Capture(content, "countdown-first-palette-step", frame + 1);
                Pixel(firstStep, 140, 57, firstTint, "the first glyph palette step");
                await DrawFrame();
                using var secondStep = Capture(content, "countdown-second-palette-step", frame + 2);
                Pixel(secondStep, 140, 57, secondTint, "the second glyph palette step samples the next sine phase");

                await DrawFrame();
                if (checkArt)
                {
                    using var finalStep = GetViewport().GetTexture().GetImage();
                    Pixel(finalStep, 140, 57, firstTint, "the final active glyph palette step is visible");
                }
                for (int hiddenFrame = 0; hiddenFrame < 3; hiddenFrame++)
                {
                    await DrawFrame();
                    using var hiddenImage = GetViewport().GetTexture().GetImage();
                    if (CountdownVisible(hiddenImage) || IsPixel(hiddenImage, 284, 23, OriginalHigh) != countdownOnly)
                        throw new InvalidDataException("The second hidden interval did not preserve the expected countdown and bar visibility.");
                }
                await DrawFrame();
                using var restoredAgain = Capture(content, "countdown-restored-after-palette-steps", frame + 7);
                Pixel(restoredAgain, 284, 23, OriginalHigh, "life bar after the second hidden interval");
                Pixel(restoredAgain, 140, 57, checkArt ? newCount : firstTint,
                    "the previously selected glyph palette continues stepping while hidden");
                if (checkArt)
                {
                    await CheckCountdownArtReset(content);
                    GD.Print("PASS countdown background and top follow their authored order and visibility");
                    GD.Print("PASS countdown artwork PalFX expires while hidden and stays expired in the next round");
                    GD.Print("PASS countdown bitmap glyph PalFX expires while hidden");
                }
                if (countdownOnly)
                    GD.Print("PASS NoTimeDisplay hides only the countdown and preserves its palette phase");
                else
                {
                    GD.Print("PASS countdown palette resumes after a hidden threshold change");
                    await CheckFrozenCountdown(content);
                    GetTree().Quit();
                }
                return;
            }
        }
        throw new InvalidDataException("The countdown did not complete the hide/restore sequence.");

        bool CountdownVisible(Image image)
        {
            int red = ColorAt(image, 140, 57).R8;
            return IsPixel(image, 141, 62, highCount) || Math.Abs(red - newCount.Red) <= 1
                || checkArt && Math.Abs(red - firstTint.Red) <= 1;
        }
    }

    private async Task CheckCountdownArtReset(string content)
    {
        for (int waited = 1; waited <= 360; waited++)
        {
            await DrawFrame();
            using var image = GetViewport().GetTexture().GetImage();
            if (!IsPixel(image, 138, 63, ActionOpening)) continue;
            using var reset = Capture(content, "countdown-art-next-round", waited);
            Pixel(reset, 143, 62, ActionFront, "starting another round does not restart the expired top PalFX");
            return;
        }
        throw new InvalidDataException("The countdown background never returned to its first AIR element in the next round.");
    }

    private async Task CheckFrozenCountdown(string content)
    {
        var startup = GetNode<DesktopGame>("DesktopGame").GameViewport!.GetChildren().OfType<VersusMode>().Single().Startup;
        var definition = QuickVersusMatch.Load(startup).Definition;
        var time = FightScreenTime.Load(startup, definition)! with { Position = new(80, 180) };
        var match = definition.Start(783);
        var opening = match.IntroPending ? match.StepIntro() : match.Step(new(0, InputBits.None, InputBits.None));
        var first = opening with { Tick = 0, Time = 98 * time.FramesPerCount };
        var frozen = first with { Tick = 1 };
        var layer = new CanvasLayer { Layer = 10 };
        var hud = new Control();
        AddChild(layer);
        layer.AddChild(hud);
        var countdown = new GodotFightTime(hud, startup, time);
        countdown.Present(first, new(320, 240));
        countdown.Present(frozen, new(320, 240));
        await DrawFrame();
        Rgb phase = new(255, 128, 128);
        using (var shown = Capture(content, "frozen-countdown-visible", 0))
            Pixel(shown, 80, 175, phase, "frozen countdown before the HUD is hidden");

        hud.Hide();
        countdown.Present(frozen, new(340, 240));
        await DrawFrame();
        using (var hidden = Capture(content, "frozen-countdown-hidden", 1))
            if (IsPixel(hidden, 80, 175, phase) || IsPixel(hidden, 90, 175, phase))
                throw new InvalidDataException("The frozen countdown remains visible under its hidden HUD.");

        hud.Show();
        await DrawFrame();
        using (var restored = Capture(content, "frozen-countdown-restored", 2))
            Pixel(restored, 90, 175, phase, "the resumed HUD shows the frozen countdown at its new layout");
        layer.QueueFree();
        GD.Print("PASS showing a resized HUD restores its frozen countdown and palette");
    }

    private async Task CheckDebugShortcuts(string content, bool enabled)
    {
        var host = GetNode<DesktopGame>("DesktopGame").GameViewport!.GetChildren().OfType<VersusMode>().Single();
        var options = new DesktopGameplayOptions(host.Startup);
        int vsync = options.Get(DesktopGameplayOption.VSync);
        using (var start = Capture(content, "debug-start", 0))
            Pixel(start, 45, 23, OriginalHigh, "HUD before its debug shortcut");
        await Press(Key.L, shift: true);
        using (var shifted = Capture(content, "debug-shifted", 1))
            Pixel(shifted, 45, 23, OriginalHigh, "Ctrl+Shift+L must not match Ctrl+L");

        await Press(Key.L);
        using (var toggled = Capture(content, "debug-toggled", 2))
            if (IsPixel(toggled, 45, 23, OriginalHigh) == enabled || !FightersVisible())
                throw new InvalidDataException("Ctrl+L did not respect Debug Keys or hid the fighters with the HUD.");
        await Press(Key.L);
        using (var restored = Capture(content, "debug-restored", 3))
            Pixel(restored, 45, 23, OriginalHigh, "Ctrl+L restores the HUD");
        await Press(Key.V);
        if (options.Get(DesktopGameplayOption.VSync) != (enabled ? vsync == 0 ? 1 : 0 : vsync))
            throw new InvalidDataException("Ctrl+V did not respect Debug Keys.");
        GD.Print("PASS Debug Keys gates Ctrl+L and Ctrl+V and matches the original modifier combinations");
        GetTree().Quit();

        async Task Press(Key key, bool shift = false)
        {
            using var input = new InputEventKey
            {
                Keycode = key, PhysicalKeycode = key, CtrlPressed = true, ShiftPressed = shift, Pressed = true
            };
            Input.ParseInputEvent(input);
            await DrawFrame();
            input.Pressed = false;
            Input.ParseInputEvent(input);
            await DrawFrame();
        }
    }

    private async Task CheckDemoHud(string content, bool showBars)
    {
        for (int wait = 0; wait < 120; wait++)
        {
            await DrawFrame();
            if (!FightersVisible()) continue;

            using var demo = Capture(content, "demo-mode", wait);
            Pixel(demo, 261, 45, new(235, 101, 89), "Fight DEF demo text");
            Pixel(demo, 267, 50, ActionOpening, "Fight DEF demo background");
            Pixel(demo, 264, 45, ActionFront, "Fight DEF demo top layer over the text");
            if (IsPixel(demo, 45, 23, showBars ? AlternateHigh : OriginalHigh) != showBars)
                throw new InvalidDataException("Demo life bar visibility did not follow fight.bars.display.");

            for (int elapsed = 1; elapsed <= 70; elapsed++)
            {
                await DrawFrame();
                if (FightersVisible()) continue;
                // MotifDemo initializes on the first tick and checks counter 40 before the exit draw.
                if (elapsed != 41)
                    throw new InvalidOperationException($"The demo returned after {elapsed} rendered frames, expected 41.");
                if (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() is not Button { Text: "VS Mode" })
                    throw new InvalidOperationException("The expired demo did not restore the title menu.");
                using var title = Capture(content, "after-demo", wait + elapsed);
                if (IsPixel(title, 261, 45, new(235, 101, 89)))
                    throw new InvalidDataException("The demo text survived the return to the title.");
                GD.Print("PASS authored demo mode text and artwork with the configured bars and title return");
                GetTree().Quit();
                return;
            }
            throw new InvalidOperationException("The demo did not expire.");
        }
        throw new InvalidOperationException("The idle demo did not show two fighters.");
    }

    private async Task CheckReadouts(string content)
    {
        Rgb score = new(210, 125, 92), number = new(143, 202, 190);
        using (var first = Capture(content, "readouts-opening", 0))
        {
            Pixel(first, 247, 48, number, "match number 1 on entry");
            Pixel(first, 35, 60, score, "zero score on entry");
            if (IsPixel(first, 245, 60, score))
                throw new InvalidDataException("A score appeared in a mode where the theme disables it.");
        }
        bool scored = false;
        for (int frame = 1; frame < 260; frame++)
        {
            await DrawFrame();
            using var image = GetViewport().GetTexture().GetImage();
            if (!scored && IsPixel(image, 77, 60, score))
            {
                Pixel(image, 37, 60, score, "score uses the first digit of 1,234.50");
                Pixel(image, 44, 63, score, "score displays the thousands separator before 234");
                using var updated = Capture(content, "readouts-updated", frame);
                scored = true;
            }
            if (scored && frame == 259)
                Pixel(image, 37, 60, score, "cumulative score persists past the first round");
        }
        if (!scored) throw new InvalidDataException("The score never changed from its opening value.");
        GD.Print("PASS Fight DEF match number and cumulative score");
    }

    private async Task CheckWinIcons(string content, bool overflow)
    {
        using (var slots = Capture(content, "win-slots", 94))
        {
            Pixel(slots, 50, 100, EmptyWin, "P1 first empty win slot");
            Pixel(slots, 250, 100, EmptyWin, "P2 first empty win slot");
            Pixel(slots, 52, 100, WinTop, "top appears before the first win");
            if (!overflow)
            {
                Pixel(slots, 65, 100, EmptyWin, "P1 second empty win slot");
                Pixel(slots, 235, 100, EmptyWin, "P2 second empty win slot uses its own spacing");
            }
        }
        // The preserved reference tape enters victory poses at frames 160 and 314, then restarts at frame 189.
        for (int frame = 95; frame <= 314; frame++)
        {
            await DrawFrame();
            switch (frame)
            {
                case 144:
                case 159:
                    using (var wait = Capture(content, "waiting-for-win-pose", frame))
                        Pixel(wait, 50, 100, EmptyWin, "KO and awarded win count still leave the first slot empty");
                    break;
                case 160:
                    using (var win = Capture(content, "clutch-win", frame))
                    {
                        Pixel(win, 50, 100, NormalWin, "victory pose shows the second AIR element of the new normal win");
                        Pixel(win, 51, 100, ClutchWin, "clutch overlay covers its normal win icon");
                        Pixel(win, 52, 100, WinTop, "top draws over the filled icon");
                        Pixel(win, 250, 100, EmptyWin, "the losing side still has its empty slot");
                    }
                    break;
                case 189:
                    using (var next = Capture(content, "next-round-win", frame))
                    {
                        Pixel(next, 50, 100, OpeningWin, "the first win keeps its slot and restarts its AIR at the next round");
                        Pixel(next, 51, 100, ClutchWin, "the first win retains its quality across rounds");
                    }
                    break;
                case 313:
                    using (var wait = Capture(content, "second-win-pending", frame))
                        Pixel(wait, 50, 100, NormalWin, "the first icon survives while the second win pose is pending");
                    break;
                case 314:
                    using (var end = Capture(content, "second-win", frame))
                    {
                        Pixel(end, 52, 100, WinTop, "top remains after the second win");
                        if (overflow)
                        {
                            Pixel(end, 50, 93, WinCount, "overflow draws the authored two-win glyph");
                            Pixel(end, 50, 100, EmptyWin, "overflow leaves the background and replaces the filled icon");
                        }
                        else
                        {
                            Pixel(end, 65, 100, NormalWin, "second normal win fills the second slot");
                            Pixel(end, 66, 100, PerfectWin, "perfect overlay covers the second win icon");
                        }
                    }
                    break;
            }
        }
        GD.Print("PASS Fight DEF empty win slots, victory-pose timing, AIR reset, win quality overlays and icon limit");
    }

    private static void CheckShear(Image image, bool large)
    {
        Rgb left = new(73, 213, 112), right = new(88, 130, 236);
        Pixel(image, 90, 49, left, "P1 upper edge reaches the authored clip window");
        Pixel(image, large ? 73 : 70, 55, left, "P1 lower edge follows positive DEF shear");
        Pixel(image, 199, 48, right, "P2 flipped AIR sprite uses its corrected axis");
        Pixel(image, large ? 203 : 208, 52, right, "P2 lower edge follows negative DEF shear");
        Outside(92, 49, left, "P1 fill clip");
        Outside(196, 52, right, "P2 fill clip");
        Outside(80, 55, left, "P1 slanted edge", expectedOutside: !large);
        Outside(208, 52, right, "P2 slanted edge at half layout scale", expectedOutside: large);
        GD.Print("PASS mirrored authored life-bar shear, SFF axes and the fill clip");

        void Outside(int x, int y, Rgb color, string label, bool expectedOutside = true)
        {
            if (!expectedOutside) return;
            var value = image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);
            if (value.R8 == color.Red && value.G8 == color.Green && value.B8 == color.Blue)
                throw new InvalidDataException($"{label} at {x},{y}: the sheared sprite crossed its expected edge.");
        }
    }

    private bool FightersVisible() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Count(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null) == 2;

    private SignalAwaiter DrawFrame() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private Image Capture(string content, string name, int frame)
    {
        var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(Path.Combine(content, $"{frame:D3}-{name}.png"));
        if (error == Error.Ok) return image;
        image.Dispose();
        throw new IOException($"Unable to save the HUD checkpoint '{name}': {error}.");
    }

    private static Color ColorAt(Image image, int x, int y) =>
        image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);

    private static bool Matches(Color value, Rgb expected, int tolerance = 1) =>
        Math.Abs(value.R8 - expected.Red) <= tolerance && Math.Abs(value.G8 - expected.Green) <= tolerance &&
        Math.Abs(value.B8 - expected.Blue) <= tolerance;

    private static bool IsPixel(Image image, int x, int y, Rgb expected) => Matches(ColorAt(image, x, y), expected);

    private static void Pixel(Image image, int x, int y, Rgb expected, string checkpoint, int tolerance = 1)
    {
        var value = ColorAt(image, x, y);
        if (!Matches(value, expected, tolerance))
            throw new InvalidDataException($"{checkpoint} at {x},{y}: expected {expected}, got ({value.R8},{value.G8},{value.B8}).");
    }
}
