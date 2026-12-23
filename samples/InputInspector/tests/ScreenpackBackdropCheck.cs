using System;
using System.IO;
using System.Linq;
using Godot;

/// <summary>Checks rendered backgrounds through the regular desktop entry.</summary>
public partial class ScreenpackBackdropCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            string root = args[1];
            int filterCapture = Array.IndexOf(args, "--capture-desktop-filter");
            if (filterCapture >= 0)
            {
                for (int frame = 0; frame < 5; frame++) await DrawFrame();
                using var image = GetViewport().GetTexture().GetImage();
                if (image.SavePng(args[filterCapture + 1]) != Error.Ok)
                    throw new InvalidOperationException("Could not save the desktop filter frame.");
                int checks = Array.IndexOf(args, "--check-desktop-filter");
                if (checks >= 0)
                {
                    var probes = args[checks + 1].Split(';');
                    RequireFilterPixels(image, probes);
                    var screenshots = Directory.EnumerateFiles(root, "*.png").ToHashSet();
                    await Press(Key.F12);
                    var saved = Directory.EnumerateFiles(root, "*.png").Except(screenshots).ToArray();
                    if (saved.Length != 1)
                        throw new InvalidOperationException("F12 did not reach the game through the post-processing viewports.");
                    using var screenshot = Image.LoadFromFile(saved[0]);
                    if (screenshot.GetSize() != image.GetSize())
                        throw new InvalidOperationException("F12 did not save the scaled client size.");
                    RequireFilterPixels(screenshot, probes);
                }
                GetTree().Quit();
                return;
            }
            if (args.Contains("--check-storyboard-geometry"))
            {
                await CheckStoryboardGeometry();
                GetTree().Quit();
                return;
            }
            if (args.Contains("--check-storyboard-clear"))
            {
                await CheckStoryboardClear();
                GetTree().Quit();
                return;
            }
            if (args.Contains("--check-storyboard-background"))
            {
                await CheckStoryboardBackground();
                GetTree().Quit();
                return;
            }
            await DrawFrame();
            await DrawFrame();
            using var title = GetViewport().GetTexture().GetImage();
            title.SavePng(Path.Combine(root, "title-check.png"));
            RequireColor(title, 4, 4, 24, 48, 96, "title clear");
            RequireColor(title, 22, 22, 22, 54, 128, "add1 destination and source passes inside window");
            RequireColor(title, 21, 22, 24, 48, 96, "add1 destination and source passes are clipped");
            RequireColor(title, 310, 22, 164, 30, 36, "front layer over back layer");
            RequireColor(title, 4, 82, 50, 100, 20, "unmasked premultiplied sprite");
            RequireColor(title, 314, 96, 18, 142, 50, "finite tile with zero combined spacing");
            RequireColor(title, 309, 121, 164, 30, 36, "reversed window top-left");
            RequireColor(title, 311, 124, 164, 30, 36, "inclusive window bottom-right");
            RequireColor(title, 308, 121, 24, 48, 96, "outside left window edge");
            RequireColor(title, 312, 124, 24, 48, 96, "outside right window edge");
            RequireColor(title, 311, 125, 24, 48, 96, "outside bottom window edge");
            RequireColor(title, 0, 105, 104, 142, 50, "mirrored sprite clipped to visible screen edge");
            RequireColor(title, 5, 111, 64, 142, 50, "mirrored sprite preserves texels through the inclusive edge");
            RequireColor(title, 6, 111, 24, 48, 96, "negative window rejects next column");
            int first = FindMarker(title);
            for (int i = 0; i < 5; i++) await DrawFrame();
            using var moved = GetViewport().GetTexture().GetImage();
            if (first < 0 || FindMarker(moved) <= first) throw new Exception("Moving title sprite did not advance.");
            await CheckAnimation();
            await CheckSinusoidalMotion();

            GetWindow().Size = new Vector2I(480, 360);
            await DrawFrame();
            await DrawFrame();
            using var resized = GetViewport().GetTexture().GetImage();
            if (resized.GetWidth() != 480 || resized.GetHeight() != 360)
                throw new Exception($"Unexpected resized frame {resized.GetSize()}.");
            var gameViewport = GetNode<DesktopGame>("DesktopGame").GameViewport!;
            using var logical = gameViewport.GetTexture().GetImage();
            if (logical.GetSize() != new Vector2I(320, 240))
                throw new Exception($"Window resize changed the game frame to {logical.GetSize()}.");
            RequireColor(logical, 309, 121, 164, 30, 36, "logical scissor stays at game resolution");
            RequireColor(logical, 308, 121, 24, 48, 96, "logical scissor still rejects its left neighbor");
            RequireBilinearSample(logical, resized, 463, 181);
            RequireBilinearSample(logical, resized, 467, 186);
            RequireBilinearSample(logical, resized, 462, 181);
            RequireBilinearSample(logical, resized, 468, 186);
            RequireBilinearSample(logical, resized, 467, 187);
            GetWindow().Size = new Vector2I(320, 240);
            await DrawFrame();
            await DrawFrame();

            await Press(Key.Down);
            await Press(Key.F);
            using var options = GetViewport().GetTexture().GetImage();
            options.SavePng(Path.Combine(root, "options-check.png"));
            RequireColor(options, 4, 4, 40, 32, 72, "options clear");
            RequireColor(options, 310, 22, 18, 178, 180, "page-specific sprite archive");
            RequireColor(options, 309, 95, 29, 105, 126, "held AIR alpha with page-specific sprite archive");
            RequireColor(options, 308, 95, 40, 32, 72, "animated foreground uses the ordinary clip");
            await Press(Key.Down);
            await Press(Key.Enter);
            RequireFocus(gameViewport, "Window Scale Mode    Smooth");
            await Press(Key.Right);
            RequireFocus(gameViewport, "Window Scale Mode    Sharp");
            await Press(Key.Escape);
            await Press(Key.Escape);
            using var returned = GetViewport().GetTexture().GetImage();
            RequireColor(returned, 310, 22, 164, 30, 36, "back to title");

            GetWindow().Size = new Vector2I(480, 360);
            await DrawFrame();
            await DrawFrame();
            using var nearestLogical = gameViewport.GetTexture().GetImage();
            using var nearestWindow = GetViewport().GetTexture().GetImage();
            RequireNearestSample(nearestLogical, nearestWindow, 467, 186);
            RequireNearestSample(nearestLogical, nearestWindow, 468, 186);
            GD.Print("PASS rendered Screenpack backgrounds, logical scissor and live bilinear and nearest window sampling");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private static void RequireFilterPixels(Image image, string[] probes)
    {
        foreach (string point in probes)
        {
            int[] values = point.Split(',').Select(int.Parse).ToArray();
            var actual = image.GetPixel(values[0], values[1]);
            if ((actual.R8, actual.G8, actual.B8) != (values[2], values[3], values[4]))
                throw new InvalidOperationException($"Desktop filter pixel ({values[0]},{values[1]}): " +
                    $"expected ({values[2]},{values[3]},{values[4]}), got ({actual.R8},{actual.G8},{actual.B8}).");
        }
    }

    private async System.Threading.Tasks.Task CheckStoryboardClear()
    {
        // Captured at these coordinates from Ikemen GO v1.0.0 with the same DEF and SFF.
        Vector2I[] points = [new(4, 4), new(42, 35), new(66, 35), new(90, 35)];
        (int Red, int Green, int Blue)[][] expected =
        [
            [(90, 20, 30), (95, 60, 50), (42, 83, 127), (90, 20, 30)],
            [(100, 10, 20), (105, 50, 40), (100, 10, 20), (100, 10, 20)],
            [(0, 0, 0), (20, 160, 80), (0, 0, 0), (0, 0, 0)],
            [(0, 0, 0), (20, 160, 80), (0, 0, 0), (0, 0, 0)],
            [(90, 20, 30), (95, 60, 50), (90, 20, 30), (90, 20, 30)],
        ];
        await DrawFrame();
        await DrawFrame();
        for (int scene = 0; scene < expected.Length; scene++)
        {
            if (scene > 0) await Press(Key.Enter);
            using var frame = GetViewport().GetTexture().GetImage();
            for (int i = 0; i < points.Length; i++)
            {
                var point = points[i];
                var color = Pixel(frame, point.X, point.Y);
                var observed = (color.R8, color.G8, color.B8);
                if (observed != expected[scene][i])
                    throw new Exception($"Scene {scene} at {point}: expected {expected[scene][i]}, got {observed}.");
            }
        }
        GD.Print("PASS storyboard clear layering, blend and carry-over");
    }

    private async System.Threading.Tasks.Task CheckStoryboardGeometry()
    {
        await DrawFrame();
        await DrawFrame();
        using (var frame = GetViewport().GetTexture().GetImage())
        {
            // Pixel rectangles are from the fixed Go renderer at 320 x 240.
            Inside(frame, 59, 76, "HV phantom pixel and scaled SFF axis");
            Inside(frame, 90, 91, "HV phantom pixel and scaled SFF axis");
            Outside(frame, 58, 76, "Left edge of flipped sprite");
            Outside(frame, 91, 91, "Right edge of flipped sprite");
            Inside(frame, 147, 75, "Authored angle and facing-relative AIR angle cancel");
            Inside(frame, 162, 90, "Authored angle and facing-relative AIR angle cancel");
            Outside(frame, 163, 90, "Right edge of sprite when angles cancel");
            Inside(frame, 233, 71, "Authored angle and facing-relative AIR angle add");
            Inside(frame, 248, 102, "Authored angle and facing-relative AIR angle add");
            Outside(frame, 249, 102, "Right edge of combined rotation");
            Inside(frame, 154, 155, "AIR scale and X-axis rotation");
            Inside(frame, 185, 170, "AIR scale and X-axis rotation");
            Outside(frame, 154, 154, "Top edge of X-axis rotation");
            Inside(frame, 237, 150, "AIR scale and Y-axis rotation");
            Inside(frame, 252, 181, "AIR scale and Y-axis rotation");
            Outside(frame, 236, 150, "Left edge of Y-axis rotation");
        }

        for (int tick = 0; tick < 12; tick++)
        {
            await DrawFrame();
            using var frame = GetViewport().GetTexture().GetImage();
            if (Pixel(frame, 79, 134).R8 != 230 || Pixel(frame, 94, 165).R8 != 230) continue;
            Outside(frame, 78, 150, "Left edge of interpolated rotation");
            Outside(frame, 95, 150, "Right edge of interpolated rotation");
            Outside(frame, 85, 166, "Bottom edge of interpolated rotation");
            GD.Print("PASS storyboard AIR geometry");
            return;
        }
        throw new InvalidOperationException("AIR offset, scale and angle interpolation never presented the Go midpoint.");

        static void Inside(Image frame, int x, int y, string context) => RequireColor(frame, x, y, 230, 70, 95, context);
        static void Outside(Image frame, int x, int y, string context) => RequireColor(frame, x, y, 20, 40, 60, context);
    }

    private async System.Threading.Tasks.Task CheckStoryboardBackground()
    {
        await DrawFrame();
        using (var initial = GetViewport().GetTexture().GetImage())
        {
            int firstPosition = FindStoryboardMarker(initial);
            if (firstPosition != 121)
                throw new Exception($"Expected the first background sample at x=121, got x={firstPosition}.");
        }
        await DrawFrame();
        using (var frame = GetViewport().GetTexture().GetImage())
        {
            RequireColor(frame, 4, 4, 20, 40, 60, "scene clear takes precedence over background definition clear");
            RequireColor(frame, 42, 35, 164, 30, 36, "normal storyboard background");
            RequireColor(frame, 51, 35, 40, 90, 180, "scene illustration over its same-plane background");
        }

        int[] cycle = [18, 18, 18, 230, 230, 230];
        var observed = new int[cycle.Length * 2];
        for (int tick = 0; tick < observed.Length; tick++)
        {
            await DrawFrame();
            using var frame = GetViewport().GetTexture().GetImage();
            observed[tick] = Pixel(frame, 54, 35).R8;
        }
        if (!Enumerable.Range(0, cycle.Length).Any(phase =>
                observed.Select((color, tick) => color == cycle[(phase + tick) % cycle.Length]).All(matches => matches)))
            throw new Exception($"Storyboard foreground AIR steps over the illustration: [{string.Join(',', observed)}].");

        using var beforeSkip = GetViewport().GetTexture().GetImage();
        int dockPosition = FindStoryboardMarker(beforeSkip);
        await Press(Key.Enter);
        using var changed = GetViewport().GetTexture().GetImage();
        RequireColor(changed, 42, 35, 70, 90, 110, "previous storyboard background leaves on scene change");
        RequireColor(changed, 72, 35, 40, 90, 180, "next scene resolves its own named sprite background");

        await Press(Key.Enter);
        using var broken = GetViewport().GetTexture().GetImage();
        RequireColor(broken, 42, 35, 62, 81, 99, "invalid AIR action discards its entire background");
        RequireColor(broken, 74, 35, 40, 90, 180, "invalid background leaves scene artwork intact");

        await Press(Key.Enter);
        using var sameName = GetViewport().GetTexture().GetImage();
        RequireColor(sameName, 4, 4, 35, 50, 75, "next scene using the Dock definition");
        int freshPosition = FindStoryboardMarker(sameName);
        if (freshPosition is < 121 or > 123)
            throw new Exception($"A new scene using Dock should start its own clock, got x={freshPosition}.");

        await Press(Key.Enter);
        using var returned = GetViewport().GetTexture().GetImage();
        RequireColor(returned, 4, 4, 20, 40, 60, "jump back to the first scene");
        int resumedPosition = FindStoryboardMarker(returned);
        if (resumedPosition <= dockPosition || resumedPosition > dockPosition + 4)
            throw new Exception($"Dock should resume from x={dockPosition} after the jump, got x={resumedPosition}.");
        GD.Print("PASS storyboard background layers and scene clocks");
    }

    private static int FindStoryboardMarker(Image frame)
    {
        for (int x = 100; x < 320; x++)
        {
            var pixel = Pixel(frame, x, 64);
            if (pixel.R8 == 230 && pixel.G8 == 140 && pixel.B8 == 40) return x;
        }
        throw new Exception("Moving storyboard background marker was not drawn.");
    }

    private async System.Threading.Tasks.Task CheckAnimation()
    {
        int[] cycle = [1, 1, 1, 2, 2, 0];
        int[] actual = new int[cycle.Length * 3];
        for (int tick = 0; tick < actual.Length; tick++)
        {
            await DrawFrame();
            using var pixels = GetViewport().GetTexture().GetImage();
            var center = Pixel(pixels, 310, 151);
            actual[tick] = center.R8 switch
            {
                18 => 1,
                164 => 2,
                24 => 0,
                _ => throw new Exception($"Unexpected AIR frame color {center} at sample {tick}."),
            };
            if (actual[tick] == 2) RequireColor(pixels, 315, 151, 164, 30, 36, "AIR-scaled red sprite extends beyond first frame");
            else RequireColor(pixels, 315, 151, 24, 48, 96, "the scaled AIR sprite is the only frame covering this pixel");
        }
        for (int start = 0; start < cycle.Length; start++)
        {
            bool matches = true;
            for (int tick = 0; tick < actual.Length; tick++) matches &= cycle[(start + tick) % cycle.Length] == actual[tick];
            if (matches) return;
        }
        throw new Exception($"AIR frame durations or blank tick differed: {string.Join(',', actual)}.");
    }

    private SignalAwaiter DrawFrame() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private async System.Threading.Tasks.Task CheckSinusoidalMotion()
    {
        Vector2I[] cycle = [new(244, 70), new(250, 65), new(256, 60), new(250, 65)];
        var actual = new Vector2I[cycle.Length * 2];
        for (int tick = 0; tick < actual.Length; tick++)
        {
            await DrawFrame();
            using var image = GetViewport().GetTexture().GetImage();
            actual[tick] = FindSineMarker(image);
        }
        for (int phase = 0; phase < cycle.Length; phase++)
        {
            bool matches = true;
            for (int tick = 0; tick < actual.Length; tick++) matches &= cycle[(tick + phase) % cycle.Length] == actual[tick];
            if (matches) return;
        }
        throw new Exception($"Sinusoidal title position differed: {string.Join(',', actual)}.");
    }

    private static Vector2I FindSineMarker(Image image)
    {
        for (int y = 58; y <= 72; y++)
        for (int x = 242; x <= 258; x++)
        {
            var pixel = Pixel(image, x, y);
            if (pixel.R8 == 211 && pixel.G8 == 77 && pixel.B8 == 194) return new(x, y);
        }
        throw new Exception("Sinusoidal title marker was not drawn.");
    }

    private async System.Threading.Tasks.Task Press(Key key)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true };
        Input.ParseInputEvent(input);
        await DrawFrame();
        input.Pressed = false;
        Input.ParseInputEvent(input);
        await DrawFrame();
    }

    private static Color Pixel(Image image, int x, int y) => image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);

    private static int FindMarker(Image image)
    {
        for (int x = 0; x < 320; x++)
        {
            var pixel = Pixel(image, x, 48);
            if (pixel.R8 == 249 && pixel.G8 == 240 && pixel.B8 == 22) return x;
        }
        return -1;
    }

    private static void RequireColor(Image image, int x, int y, int r, int g, int b, string context)
        => RequirePixel(Pixel(image, x, y), r, g, b, $"{context} at {x},{y}");

    private static void RequireFocus(Viewport viewport, string expected)
    {
        var actual = (viewport.GuiGetFocusOwner() as Button)?.Text;
        if (actual != expected)
            throw new Exception($"Window Scale Mode expected '{expected}', got '{actual}'.");
    }

    private static void RequireNearestSample(Image logical, Image window, int x, int y)
    {
        int sourceX = (int)((x + 0.5f) * logical.GetWidth() / window.GetWidth());
        int sourceY = (int)((y + 0.5f) * logical.GetHeight() / window.GetHeight());
        var expected = logical.GetPixel(sourceX, sourceY);
        RequirePixel(window.GetPixel(x, y), expected.R8, expected.G8, expected.B8, $"nearest window sample at {x},{y}");
    }

    private static void RequireBilinearSample(Image logical, Image window, int x, int y)
    {
        float sourceX = (x + 0.5f) * logical.GetWidth() / window.GetWidth() - 0.5f;
        float sourceY = (y + 0.5f) * logical.GetHeight() / window.GetHeight() - 0.5f;
        int left = Mathf.FloorToInt(sourceX), top = Mathf.FloorToInt(sourceY);
        float xWeight = sourceX - left, yWeight = sourceY - top;
        var upper = logical.GetPixel(left, top).Lerp(logical.GetPixel(left + 1, top), xWeight);
        var lower = logical.GetPixel(left, top + 1).Lerp(logical.GetPixel(left + 1, top + 1), xWeight);
        var expected = upper.Lerp(lower, yWeight);
        RequirePixel(window.GetPixel(x, y), expected.R8, expected.G8, expected.B8, $"window filter near scissor at {x},{y}");
    }

    private static void RequirePixel(Color actual, int r, int g, int b, string context)
    {
        if (Math.Abs(actual.R8 - r) > 1 || Math.Abs(actual.G8 - g) > 1 || Math.Abs(actual.B8 - b) > 1)
            throw new Exception($"{context}: expected {r},{g},{b}, got {actual.R8},{actual.G8},{actual.B8}.");
    }
}
