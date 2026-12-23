using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Godot;

/// <summary>Checks bitmap text and window clipping while operating the native desktop menu.</summary>
public partial class ScreenpackTextCheck : Node
{
    private readonly record struct Rgb(int R, int G, int B);

    private static readonly Rgb TitleClear = new(10, 20, 30);
    private static readonly Rgb TitleIdle = new(30, 210, 190);
    private static readonly Rgb TitleActive = new(210, 50, 90);
    private static readonly Rgb OptionClear = new(30, 20, 10);
    private static readonly Rgb OptionIdle = new(230, 140, 40);
    private static readonly Rgb OptionActive = new(155, 70, 230);
    private static readonly Rgb White = new(255, 255, 255);
    private static readonly Rgb Overlay = new(33, 55, 78);
    private static readonly Rgb FooterForeground = new(90, 130, 170);
    private const int TitleClipBottom = 120;

    private string content = "";
    private Dictionary<string, string[]> glyphs = new(StringComparer.Ordinal);

    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            content = args[1];
            if (args.Contains("--check-storyboard-video-eof"))
            {
                await CheckStoryboardVideoEof();
                GetTree().Quit();
                return;
            }
            if (args.Contains("--check-storyboard-sampling"))
            {
                await CheckStoryboardSampling();
                GetTree().Quit();
                return;
            }
            if (args.Contains("--check-truetype-advances"))
            {
                await DrawFrame();
                await DrawFrame();
                using var image = Capture("truetype");
                CheckTrueTypeAdvances(image);
                GetTree().Quit();
                return;
            }
            glyphs = JsonSerializer.Deserialize<Dictionary<string, string[]>>(
                File.ReadAllBytes(Path.Combine(content, "glyph-masks.json")))!;
            if (args.Contains("-ikemen-screenshot-check"))
            {
                await DrawFrame();
                await DrawFrame();
                await CheckDesktopScreenshots();
                GetTree().Quit();
                return;
            }
            if (args.Contains("-ikemen-air-fades"))
            {
                await CheckMenuAirFades();
                GetTree().Quit();
                return;
            }
            if (args.Contains("-ikemen-title-fade") || args.Contains("-ikemen-title-fade-skip"))
            {
                await DrawFrame();
                await CheckTitleFade(args.Contains("-ikemen-title-fade-skip"));
                GetTree().Quit();
                return;
            }
            await DrawFrame();
            await DrawFrame();
            if (args.Contains("-ikemen-option-fade"))
            {
                await CheckOptionFades();
                GetTree().Quit();
                return;
            }
            if (args.Contains("-ikemen-menu-box-check"))
            {
                await CheckMenuBoxes();
                GetTree().Quit();
                return;
            }
            if (args.Contains("-ikemen-info-box-check") || args.Contains("-ikemen-info-box-restart"))
            {
                await CheckInfoBox(args.Contains("-ikemen-info-box-restart"));
                GetTree().Quit();
                return;
            }

            // Font DEF height 6 gives a bitmap origin at baseline - 6 + 1.
            // The title's alignment 0 subtracts half the six-pixel advance.
            using (var initial = Capture("title"))
            {
                CheckGlyph(initial, "T", 33, 31, White, TitleClear, "centered heading");
                CheckGlyph(initial, "A", 80, 75, TitleActive, TitleClear, "initial title selection");
                CheckClear(initial, 89, 95, TitleClear, "spacer row");
                CheckGlyph(initial, "B", 98, 115, TitleIdle, TitleClear, "second title row clips its last scanline", TitleClipBottom);
                CheckClear(initial, 107, 135, TitleClear, "off-window row");
                CheckFooter(initial);
            }
            await Press(Key.Down);
            RequireCue(22050, "title movement");
            using (var skipped = Capture("skipped"))
            {
                CheckGlyph(skipped, "A", 80, 75, TitleIdle, TitleClear, "previous row returns to inactive tint");
                CheckGlyph(skipped, "B", 98, 115, TitleActive, TitleClear, "one input skips spacer", TitleClipBottom);
            }
            // A 20-pixel target times the theme's 0.25 factor moves the visible B
            // glyph five pixels on the initiating logic tick. At fixed 60 FPS the
            // next draw shows this first offset before the following logic tick.
            SendKey(Key.Down, true);
            await DrawFrame();
            using (var tweening = Capture("tweening"))
            {
                CheckGlyph(tweening, "B", 98, 110, TitleIdle, TitleClear, "first scroll tick is five pixels");
                CheckClear(tweening, 107, 130, TitleClear, "new cursor row is still below the window");
            }
            SendKey(Key.Down, false);
            // Eleven ticks including the initiating move reduce the remaining
            // distance below one pixel. Allow another draw to sample the settled view.
            for (int tick = 0; tick < 12; tick++)
                await DrawFrame();
            using (var scrolled = Capture("scrolled"))
            {
                CheckClear(scrolled, 80, 55, TitleClear, "first row clips above the window");
                CheckClear(scrolled, 89, 75, TitleClear, "scrolled spacer remains blank");
                CheckGlyph(scrolled, "B", 98, 95, TitleIdle, TitleClear, "scroll settles one full row higher");
                CheckGlyph(scrolled, "C", 107, 115, TitleActive, TitleClear, "third selection enters the window", TitleClipBottom);
                CheckClear(scrolled, 116, 135, TitleClear, "next row stays outside window");
            }
            await Press(Key.Up);
            await Press(Key.F);
            RequireCue(32000, "title per-item confirm");
            if (CueWasQueued(24000))
                throw new InvalidOperationException("The per-item confirm must replace the common confirm.");
            using (var options = Capture("options"))
            {
                CheckGlyph(options, "O", 35, 45, White, OptionClear, "options uses its own title origin");
                CheckGlyph(options, "E", 156, 85, OptionActive, OptionClear, "options uses separate style and baseline");
                CheckGlyph(options, "F", 161, 107, OptionIdle, OptionClear, "options uses separate spacing and inactive tint");
                CheckClear(options, 8, 234, OptionClear, "options has its own page without the title footer");
            }
            await Press(Key.Escape);
            RequireCue(44100, "options cancel");
            using (var restored = Capture("restored"))
            {
                CheckGlyph(restored, "B", 98, 95, TitleActive, TitleClear, "options return restores title focus and scroll");
                CheckGlyph(restored, "C", 107, 115, TitleIdle, TitleClear, "adjacent row restores inactive state", TitleClipBottom);
                CheckFooter(restored);
            }
            await Click(new Vector2(107, 117));
            using (var clicked = Capture("clicked"))
            {
                CheckGlyph(clicked, "E", 80, 75, TitleActive, TitleClear, "pointer opens the painted C submenu");
                CheckFooter(clicked);
            }

            await WaitForCuesToFinish();
            GD.Print("PASS rendered Screenpack bitmap glyphs, alignment, tint, spacer, clipping, scroll tween, page style, focus return, title footer layers and configured sound cues");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private static void CheckTrueTypeAdvances(Image image)
    {
        // The font authors integer advances of 12 and 14, an eight-pixel space, kerning and a VV ligature.
        // The fixed Go title draws each rune independently at a whole-pixel advance.
        Rect2I[] glyphs = [new(125, 32, 4, 12), new(139, 32, 8, 4), new(153, 32, 8, 4),
            new(173, 32, 4, 12), new(187, 32, 8, 4)];
        for (int y = 25; y < 52; y++)
        {
            for (int x = 60; x < 260; x++)
            {
                bool expected = glyphs.Any(bounds => bounds.HasPoint(new(x, y)));
                var value = image.GetPixel(x, y);
                bool actual = value.R8 >= 230 && value.G8 >= 230 && value.B8 >= 230;
                if (actual != expected)
                    throw new InvalidDataException($"TrueType glyph advance or baseline mismatch at {x},{y}.");
            }
        }
        GD.Print("PASS TrueType title uses unshaped rune advances, authored spaces, center alignment and the original baseline");
    }

    private async Task CheckMenuBoxes()
    {
        await Press(Key.Down);
        await Press(Key.F);
        RequireFocus("E", "settings opens on its first row");
        Rgb shade = new(15, 10, 5), highlight = new(66, 89, 93);
        using (var first = Capture("box-first"))
        {
            CheckPixel(first, 145, 100, OptionClear, "panel left edge");
            CheckPixel(first, 146, 100, shade, "panel starts at the authored left edge");
            CheckPixel(first, 194, 116, shade, "panel reaches the last visible row and includes the right edge");
            CheckPixel(first, 195, 116, OptionClear, "panel right edge");
            CheckPixel(first, 194, 117, OptionClear, "panel ends below the visible rows");
            CheckPixel(first, 146, 80, highlight, "first focus box starts above its baseline");
            CheckPixel(first, 156, 85, new(153, 126, 234), "focus box blends over the active glyph");
        }

        SendKey(Key.Down, true);
        await DrawFrame();
        using (var tween = Capture("box-tween"))
        {
            CheckPixel(tween, 150, 91, shade, "cursor uses the next row's horizontal spacing");
            CheckPixel(tween, 151, 90, shade, "first cursor tick leaves the top of the previous row");
            CheckPixel(tween, 151, 91, highlight, "first cursor tick advances exactly half the row spacing");
            CheckPixel(tween, 151, 105, highlight, "tween retains the inclusive box height");
            CheckPixel(tween, 151, 106, shade, "tween cursor lower edge");
        }
        SendKey(Key.Down, false);
        for (int tick = 0; tick < 6; tick++) await DrawFrame();
        using (var settled = Capture("box-settled"))
        {
            CheckPixel(settled, 151, 101, shade, "settled cursor row begins below the midpoint");
            CheckPixel(settled, 151, 102, highlight, "settled cursor reaches the next row");
        }

        SendKey(Key.Down, true);
        await DrawFrame();
        using (var wrapped = Capture("box-wrapped"))
        {
            CheckPixel(wrapped, 146, 80, highlight, "cursor snaps on wrap");
            CheckPixel(wrapped, 146, 102, shade, "wrapped cursor leaves the last row");
        }
        SendKey(Key.Down, false);
        await WaitForCuesToFinish();
        GD.Print("PASS authored menu box extent, alpha, draw order, cursor tween and wrap snapping");
    }

    private async Task CheckTitleFade(bool skip)
    {
        RequireFocus("A", "title starts on Arcade");
        if (skip)
        {
            await Press(Key.Escape);
            RequireFocus("A", "Escape skips fade-in without exiting");
            await Press(Key.F);
            Tap(Key.Space);
            await DrawFrame();
            await DrawFrame();
            RequireFocus("Robot Duelist", "Menu skips fade-out without discarding the queued Arcade");
            await Press(Key.Escape);
            Tap(Key.Space);
            RequireFocus("A", "Menu skips fade-in without moving to Exit");
            Tap(Key.F);
            Tap(Key.Escape);
            await DrawFrame();
            await DrawFrame();
            RequireFocus("Robot Duelist", "Escape skips fade-out without discarding the queued Arcade");
            GD.Print("PASS Escape and Menu skip both Title Info fades without replaying the skipped input");
            return;
        }

        ExpectOpacity(255, "fade-in first opaque draw");
        Tap(Key.Down);
        Tap(Key.F);
        RequireFocus("A", "directions and confirmations are gated during fade-in");
        await FadeSamples([255, 223, 191, 159, 127, 95, 63], new(70, 40, 10), "fade-in");
        RequireFocus("A", "ignored input does not queue a focus move");
        Tap(Key.F);
        await FadeSamples([0, 31, 63, 95, 127, 159, 191, 223], new(100, 160, 220), "fade-out");
        await DrawFrame();
        RequireFocus("Robot Duelist", "last outgoing title sample dispatches Arcade on the next iteration");
        Tap(Key.Escape);
        await DrawFrame();
        RequireFocus("A", "return from the roster restores the title focus");
        ExpectOpacity(255, "return from Arcade reinitializes the title fade");
        GD.Print("PASS Title Info configured fade draws, logical input gate, direct Arcade dispatch and return fade");

        async Task FadeSamples(int[] samples, Rgb tint, string context)
        {
            foreach (int alpha in samples)
            {
                await DrawFrame();
                ExpectOpacity(alpha, context);
                using var image = Capture(context + "-" + alpha);
                int Blend(int paint, int clear) => (paint * alpha + clear * (255 - alpha) + 127) / 255;
                Rgb Expected(Rgb under) => new(Blend(tint.R, under.R), Blend(tint.G, under.G), Blend(tint.B, under.B));
                CheckPixel(image, 4, 4, Expected(TitleClear), $"{context} background color at alpha {alpha}");
                CheckPixel(image, 158, 233, Expected(FooterForeground), $"{context} foreground color at alpha {alpha}");
            }
        }

        void ExpectOpacity(int expected, string context)
        {
            var cover = FindChildren("TitleFade", "ColorRect", true, false).OfType<ColorRect>()
                .FirstOrDefault(rect => rect.IsVisibleInTree());
            if (cover?.Color.A8 != expected)
                throw new InvalidOperationException($"{context}: expected opacity {expected}, got {cover?.Color.A8}");
        }

        static void Tap(Key key)
        {
            SendKey(key, true);
            SendKey(key, false);
        }
    }

    private async Task CheckMenuAirFades()
    {
        Rgb red = new(220, 18, 24), blue = new(25, 42, 215), green = new(14, 203, 37);
        await DrawFrame();
        using (var first = Capture("air-title-first"))
        {
            CheckPixel(first, 4, 4, red, "first AIR title fade sample", tolerance: 0);
            CheckPixel(first, 12, 4, TitleClear, "AIR fade uses its own localcoord without a color overlay", tolerance: 0);
        }
        Tap(Key.Down);
        Tap(Key.F);
        RequireFocus("A", "title blocks input while AIR is running");
        await CheckFrames("air-title-enter", [red, red, red, blue, blue, blue, blue, green], TitleClear, 12);
        await DrawFrame();
        await Press(Key.Down);
        RequireFocus("B", "title accepts input when the AIR fade finishes");

        Tap(Key.F);
        await CheckFrames("air-title-leave", [blue, blue, blue, blue, red, red, red], TitleClear, 24);
        await DrawFrame();
        RequireFocus("E", "AIR fade dispatches Options without drawing the outgoing held frame");
        Tap(Key.Down);
        RequireFocus("E", "an AIR fade with zero color time still gates Options input");
        using (var entered = Capture("air-options-first"))
            CheckPixel(entered, 4, 4, blue, "Options AIR starts on entry", tolerance: 0);
        await CheckFrames("air-option-enter", [blue, blue, blue, blue, red, red, red, red, green], OptionClear, 24);
        await DrawFrame();

        Tap(Key.Escape);
        Tap(Key.Down);
        RequireFocus("E", "Options stays open and consumes input during its AIR exit");
        await CheckFrames("air-option-leave", [red, red, red, red, blue, blue, blue], OptionClear, 24);
        await DrawFrame();
        RequireFocus("B", "the Options AIR exit restores the selected title row");
        Tap(Key.Escape);
        await DrawFrame();
        using (var skippedTitle = Capture("air-title-skipped"))
            CheckPixel(skippedTitle, 4, 4, TitleClear, "Escape skips the AIR title fade", tolerance: 0);

        Tap(Key.F);
        Tap(Key.Space);
        await DrawFrame();
        RequireFocus("E", "Menu skips outgoing AIR while preserving the queued Options action");
        Tap(Key.Escape);
        await DrawFrame();
        RequireFocus("E", "Escape skips incoming Options AIR without leaving");
        using (var skippedOptions = Capture("air-option-skipped"))
            CheckPixel(skippedOptions, 4, 4, OptionClear, "skip removes the AIR overlay", tolerance: 0);
        Tap(Key.Escape);
        Tap(Key.Escape);
        await DrawFrame();
        RequireFocus("B", "Escape skips outgoing Options AIR while preserving its return");
        GD.Print("PASS Title and Options AIR transitions match the original draw sequence and input gate");

        async Task CheckFrames(string prefix, Rgb[] expected, Rgb clear, int outside)
        {
            for (int index = 0; index < expected.Length; index++)
            {
                await DrawFrame();
                using var image = Capture($"{prefix}-{index}");
                CheckPixel(image, 4, 4, expected[index], $"{prefix} sample {index}", tolerance: 0);
                CheckPixel(image, outside, 4, clear, $"{prefix} leaves the rest of the screen unchanged", tolerance: 0);
            }
        }

        static void Tap(Key key)
        {
            SendKey(key, true);
            SendKey(key, false);
        }
    }

    private async Task CheckOptionFades()
    {
        await Press(Key.Down);
        RequireFocus("B", "title Options branch");
        Tap(Key.F);
        Tap(Key.Down);
        Tap(Key.Enter);
        RequireFocus("E", "normal input is ignored during Options fade-in");
        await CheckClearFrames("option-enter", [new(70, 40, 10), new(70, 40, 10), new(60, 35, 10), new(50, 30, 10)]);
        await DrawFrame();
        await DrawFrame();
        RequireFocus("E", "ignored input did not queue a later move");

        Tap(Key.Escape);
        RequireFocus("E", "Options remains open during its fade-out");
        await CheckClearFrames("option-leave", [OptionClear, new(50, 55, 59), new(70, 90, 110), new(90, 125, 160)]);
        await DrawFrame();
        RequireFocus("B", "Options fade-out returns to the selected title row");

        Tap(Key.F);
        Tap(Key.Escape);
        await DrawFrame();
        RequireFocus("E", "Escape skips Options fade-in without leaving");
        using (var skipped = Capture("option-skip-enter"))
            CheckPixel(skipped, 4, 4, OptionClear, "skip Options fade-in");
        Tap(Key.Escape);
        Tap(Key.Escape);
        await DrawFrame();
        RequireFocus("B", "Escape skips Options fade-out without exiting the game");
        GD.Print("PASS Options fade colors, input gating, Escape skips and title focus restoration");

        async Task CheckClearFrames(string prefix, Rgb[] expected)
        {
            for (int index = 0; index < expected.Length; index++)
            {
                await DrawFrame();
                using var image = Capture($"{prefix}-{index}");
                CheckPixel(image, 4, 4, expected[index], $"{prefix} sample {index}");
            }
        }

        static void Tap(Key key)
        {
            SendKey(key, true);
            SendKey(key, false);
        }
    }

    private async Task CheckInfoBox(bool restarted)
    {
        Rgb shaded = new(5, 10, 15);
        if (restarted)
        {
            RequireFocus("A", "second boot skips the first-run panel");
            await Press(Key.F2);
            CheckModal("restarted-help");
            await Press(Key.Escape);
            RequireFocus("A", "second-boot help returns focus");
            await WaitForCuesToFinish();
            GD.Print("PASS InfoBox first-run setting persists and localized help is still available");
            return;
        }

        CheckModal("first-run");
        string config = File.ReadAllText(Path.Combine(content, "save/config.ini"));
        if (!Regex.IsMatch(config, @"(?m)^FirstRun\s*=\s*0\s*$"))
            throw new InvalidOperationException("The title InfoBox did not persist FirstRun = 0.");
        SendKey(Key.F6, true);
        SendKey(Key.F6, false);
        await DrawFrame();
        CheckModal("released-before-logic-tick");
        await Press(Key.Down);
        RequireCue(24000, "InfoBox keyboard dismissal");
        RequireFocus("A", "closing the panel consumes the direction key");
        await Press(Key.F1);
        RequireFocus("A", "a localized key replaces F1");
        await Press(Key.F2);
        CheckModal("hotkey");
        await Press(Key.Escape);
        RequireCue(44100, "InfoBox cancel");
        RequireFocus("A", "cancel returns to the focused title item");

        await Press(Key.Down);
        await Press(Key.F);
        await Press(Key.F2);
        RequireFocus("E", "the separate Options loop does not open the title InfoBox");
        await Press(Key.Escape);
        await Press(Key.Down);
        await Press(Key.F);
        RequireFocus("E", "the Extras submenu opens from the title");
        await Press(Key.Down);
        RequireFocus("D", "the second submenu row has focus");
        await Press(Key.F2);
        CheckModal("submenu-help");
        await Press(Key.Up);
        RequireFocus("D", "closing submenu help consumes the direction and restores the same row");
        await Press(Key.Escape);
        RequireFocus("C", "the submenu remains open until separately dismissed");

        SendKey(Key.Space, true);
        for (int tick = 0; tick < 29; tick++) await DrawFrame();
        RequireFocus("D", "holding Menu initially focuses Exit");
        for (int tick = 29; tick < 33; tick++) await DrawFrame();
        CheckModal("held-menu");
        SendKey(Key.Space, false);
        await Press(Key.Escape);
        RequireFocus("D", "cancel restores the Exit focus after a long hold");

        await WaitForCuesToFinish();
        GD.Print("PASS first-run InfoBox, localized raw text, dismissal cues, remapped key, title submenu focus and Menu hold");

        void CheckModal(string name)
        {
            using var image = Capture(name);
            CheckGlyph(image, "T", 25, 119, White, shaded, "InfoBox title glyphs");
            CheckGlyph(image, "B", 25, 135, White, shaded, "localized raw body text");
            CheckGlyph(image, "C", 25, 147, White, shaded, "raw body preserves the blank line");
            CheckClear(image, 80, 75, shaded, "ordinary title text is hidden behind the InfoBox");
        }
    }

    private async Task CheckDesktopScreenshots()
    {
        var directory = Path.Combine(content, "screens", "inner");
        string Filename(int index) => Path.Combine(directory, $"Captured__Title_{index:000}.png");

        SendKey(Key.F12, true);
        await DrawFrame();
        using (var repeat = new InputEventKey { Keycode = Key.F12, Pressed = true, Echo = true })
        {
            Input.ParseInputEvent(repeat);
            Input.FlushBufferedEvents();
        }
        await DrawFrame();
        SendKey(Key.F12, false);
        if (File.Exists(Filename(2)) || File.ReadAllText(Filename(0)) != "existing screenshot")
            throw new InvalidOperationException("The shortcut handled a repeated press or replaced an existing screenshot.");
        using var title = Image.LoadFromFile(Filename(1));
        if (title.GetSize() != new Vector2I(320, 240))
            throw new InvalidOperationException("The shortcut did not capture the complete 320×240 client image.");
        CheckGlyph(title, "A", 80, 75, TitleActive, TitleClear, "screenshot at the initial focus");
        await Press(Key.Down);
        await Press(Key.F12);
        using var moved = Image.LoadFromFile(Filename(2));
        CheckGlyph(moved, "A", 80, 75, TitleIdle, TitleClear, "screenshot after title focus moves");
        GD.Print("PASS original F12 screenshot key, client pixels, title sanitization, index and repeat behavior");

        GetWindow().Size = new Vector2I(448, 240);
        await DrawFrame();
        await DrawFrame();
        await Press(Key.F12);
        using var wide = Image.LoadFromFile(Filename(3));
        if (wide.GetSize() != new Vector2I(448, 240))
            throw new InvalidOperationException($"The shortcut saved {wide.GetSize()} instead of the 448×240 client.");
        if (wide.GetPixel(10, 120) != Colors.Black || wide.GetPixel(437, 120) != Colors.Black)
            throw new InvalidOperationException("The screenshot did not include both black client bars.");
        using var fitted = wide.GetRegion(new Rect2I(64, 0, 320, 240));
        CheckGlyph(fitted, "A", 80, 75, TitleIdle, TitleClear, "screenshot centers the fitted title");
        GD.Print("PASS F12 saves the full client and centered letterbox bars");
    }

    private void RequireFocus(string text, string context)
    {
        if (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() is not Button button || button.Text != text || !button.IsVisibleInTree())
            throw new InvalidOperationException($"{context}: expected focus on {text}.");
    }

    private void CheckFooter(Image image)
    {
        CheckPixel(image, 7, 230, TitleClear, "footer overlay begins at its authored top edge");
        CheckPixel(image, 7, 231, Overlay, "footer overlay blends both independent alpha values");
        CheckGlyph(image, "A", 8, 234, new(190, 190, 190), Overlay, "left footer title uses its authored anchor");
        CheckPixel(image, 10, 234, new(190, 190, 190), "bitmap tint uses the original 1/256 multiplier", tolerance: 0);

        CheckPixel(image, 158, 235, FooterForeground, "footer info clips its left glyph pixels");
        CheckPixel(image, 159, 235, White, "center footer info uses the computed local midpoint and draws over layer 1");
        CheckPixel(image, 162, 235, White, "footer info includes the last visible glyph column");
        CheckPixel(image, 163, 235, FooterForeground, "footer info clips its right glyph pixels");

        CheckPixel(image, 305, 234, Overlay, "right footer version starts after its alignment offset");
        CheckPixel(image, 306, 234, new(94, 114, 134), "negative-layer version draws after the clear and before the overlay");
        CheckPixel(image, 310, 234, new(78, 80, 85), "BG0 draws over the end of the negative-layer version text");
    }

    private void RequireCue(int rate, string context)
    {
        if (!CueWasQueued(rate)) throw new InvalidOperationException($"No {rate} Hz Screenpack stream for {context}.");
    }

    private bool CueWasQueued(int rate) =>
        FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>()
            .Any(player => player.Stream is AudioStreamWav stream && stream.MixRate == rate && player.Playing);

    private async Task WaitForCuesToFinish()
    {
        var players = FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>().ToArray();
        ulong deadline = Time.GetTicksMsec() + 4000;
        while (players.Any(player => player.Playing))
        {
            if (Time.GetTicksMsec() >= deadline) throw new InvalidOperationException("The menu cues did not finish mixing.");
            await DrawFrame();
        }
    }

    private Image Capture(string name)
    {
        var image = GetViewport().GetTexture().GetImage();
        if (image.SavePng(Path.Combine(content, $"text-{name}.png")) != Error.Ok)
        {
            image.Dispose();
            throw new InvalidOperationException($"Unable to save bitmap-text evidence for {name}.");
        }
        return image;
    }

    private SignalAwaiter DrawFrame() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private async Task Press(Key key)
    {
        SendKey(key, true);
        await DrawFrame();
        SendKey(key, false);
        await DrawFrame();
        await DrawFrame();
    }

    private async Task CheckStoryboardVideoEof()
    {
        var viewport = GetNode<DesktopGame>("DesktopGame").GameViewport
            ?? throw new InvalidOperationException("The desktop viewport did not start.");
        var mode = viewport.GetChildren().OfType<DesktopStoryboardMode>().Single();
        mode.SetPhysicsProcess(false);
        int tick = 0;
        var clear = new Rgb(20, 40, 60);
        var loopClear = new Rgb(70, 90, 110);

        using (var final = await Read(239)) // The stock movie's last frame starts at 3.983 seconds.
            RequirePicture(final, clear, true);
        using (var end = await Read(240))
            RequirePicture(end, clear, false);
        using (var after = await Read(250))
            RequirePicture(after, clear, false);
        using var firstPass = await Read(270 + 24);
        using var secondPass = await Read(270 + 240 + 24);
        RequirePicture(firstPass, loopClear, true);
        RequirePicture(secondPass, loopClear, true);
        if (!firstPass.GetData().AsSpan().SequenceEqual(secondPass.GetData()))
            throw new InvalidOperationException("Looping WebM did not return to the same early frame.");
        GD.Print("PASS storyboard WebM last interval, EOF and looping");

        async Task<Image> Read(int target)
        {
            while (tick < target)
            {
                mode._PhysicsProcess(1d / 60);
                tick++;
            }
            await DrawFrame();
            return viewport.GetTexture().GetImage();
        }

        void RequirePicture(Image image, Rgb background, bool visible)
        {
            for (int y = 0; y < image.GetHeight(); y += 4)
            for (int x = 0; x < image.GetWidth(); x += 4)
            {
                var pixel = image.GetPixel(x, y);
                if (pixel.R8 == background.R && pixel.G8 == background.G && pixel.B8 == background.B) continue;
                if (visible) return;
                throw new InvalidOperationException($"A storyboard video pixel survived EOF at tick {tick}, ({x},{y}).");
            }
            if (visible) throw new InvalidOperationException($"Expected a storyboard video picture at tick {tick}.");
        }
    }

    private async Task CheckStoryboardSampling()
    {
        // The first scene's fade has finished and its first caption remains on screen through tick 199.
        for (int tick = 0; tick < 72; tick++) await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
        await DrawFrame();
        using var image = GetViewport().GetTexture().GetImage();
        if (image.GetSize() != new Vector2I(640, 360))
            throw new InvalidOperationException("The fractional storyboard sample requires a 640 by 360 client.");

        // These pixels are sampled from the frozen Go renderer with the original SFF at 1.5x.
        Require(154, 48, White);
        Require(160, 48, new(153, 206, 238));
        Require(169, 264, White);
        Require(184, 264, new(0, 0, 0));
        GD.Print("PASS fractional storyboard illustration and caption sample the original texels");

        void Require(int x, int y, Rgb expected)
        {
            var pixel = image.GetPixel(x, y);
            if (pixel.R8 != expected.R || pixel.G8 != expected.G || pixel.B8 != expected.B)
                throw new InvalidOperationException($"Storyboard pixel ({x},{y}): expected {expected}, " +
                    $"got ({pixel.R8},{pixel.G8},{pixel.B8}).");
        }
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private async Task Click(Vector2 position)
    {
        using (var hover = new InputEventMouseMotion { Position = position, GlobalPosition = position })
            Input.ParseInputEvent(hover);
        await DrawFrame();
        Send(true);
        await DrawFrame();
        Send(false);
        await DrawFrame();
        await DrawFrame();

        void Send(bool pressed)
        {
            using var input = new InputEventMouseButton
            {
                ButtonIndex = MouseButton.Left, Position = position, GlobalPosition = position, Pressed = pressed,
                ButtonMask = pressed ? MouseButtonMask.Left : 0,
            };
            Input.ParseInputEvent(input);
        }
    }

    private void CheckGlyph(Image image, string glyph, int left, int top, Rgb ink, Rgb clear, string context,
        int clipBottom = int.MaxValue)
    {
        var rows = glyphs[glyph];
        for (int y = 0; y < rows.Length; y++)
        for (int x = 0; x < rows[y].Length; x++)
            CheckPixel(image, left + x, top + y, rows[y][x] == '#' && top + y < clipBottom ? ink : clear, context);
    }

    private static void CheckClear(Image image, int left, int top, Rgb clear, string context)
    {
        for (int y = top; y < top + 6; y++)
        for (int x = left; x < left + 6; x++)
            CheckPixel(image, x, y, clear, context);
    }

    private static void CheckPixel(Image image, int x, int y, Rgb expected, string context, int tolerance = 1)
    {
        var actual = image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);
        if (Math.Abs(actual.R8 - expected.R) > tolerance || Math.Abs(actual.G8 - expected.G) > tolerance || Math.Abs(actual.B8 - expected.B) > tolerance)
            throw new InvalidOperationException($"{context} at {x},{y}: expected {expected}, got ({actual.R8},{actual.G8},{actual.B8}).");
    }
}
