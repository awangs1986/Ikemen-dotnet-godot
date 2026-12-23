using System;
using System.IO;
using System.Linq;
using Godot;

public partial class FightStageCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            int check = Array.IndexOf(args, "--background-palette-check");
            if (check >= 0)
            {
                await CheckBackgroundPalette(args[check + 1]);
                return;
            }
            check = Array.IndexOf(args, "--background-mutation-check");
            if (check >= 0)
            {
                await CheckBackgroundMutation(args[check + 1], useController: false);
                return;
            }
            check = Array.IndexOf(args, "--background-control-check");
            if (check >= 0)
            {
                await CheckBackgroundMutation(args[check + 1], useController: true);
                return;
            }
            check = Array.IndexOf(args, "--scripted-offset-check");
            if (check >= 0)
            {
                await CheckScriptedOffset(args[check + 1]);
                return;
            }
            check = Array.IndexOf(args, "--vertical-camera-check");
            if (check >= 0)
            {
                await CheckVerticalCamera(args[check + 1]);
                return;
            }
            check = Array.IndexOf(args, "--zoom-world-check");
            if (check >= 0)
            {
                await CaptureZoomWorld(args[check + 1]);
                return;
            }
            for (int frame = 0; frame < 4; frame++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            CheckPixel(image, 12, 120, Color.Color8(51, 107, 163), "stage background");
            CheckPixel(image, 159, 144, Color.Color8(211, 91, 33), "top of parallax floor");
            CheckPixel(image, 181, 165, Color.Color8(211, 91, 33), "widened bottom of parallax floor");
            CheckPixel(image, 181, 144, Color.Color8(51, 107, 163), "outside the top of the parallax floor");
            CheckPixel(image, 163, 150, Color.Color8(39, 213, 93), "authored foreground");
            CheckPixel(image, 258, 106, Color.Color8(165, 53, 117), "raster scale preserves the top edge");
            CheckPixel(image, 303, 123, Color.Color8(165, 53, 117), "raster scale shears the bottom edge");
            CheckPixel(image, 258, 123, Color.Color8(51, 107, 163), "outside the sheared bottom edge");
            CheckReflection(image, !OS.GetCmdlineUserArgs().Contains("--without-reflections"));
            GD.Print("PASS authored fight stage background, parallax geometry, foreground and reflection");
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async System.Threading.Tasks.Task CheckBackgroundPalette(string output)
    {
        Color[] normal = [Color.Color8(40, 80, 120), Color.Color8(80, 120, 160), Color.Color8(120, 160, 200)];
        Color[] mixed = [Color.Color8(50, 50, 150), Color.Color8(90, 70, 190), Color.Color8(65, 100, 230)];
        Color[] indexed = [mixed[0], Color.Color8(110, 70, 190), mixed[2]];
        Color[][] expected =
        [
            mixed, mixed, mixed, indexed, [normal[0], Color.Color8(100, 120, 160), Color.Color8(60, 180, 200)],
            [Color.Color8(215, 175, 135), normal[1], Color.Color8(135, 95, 55)], normal
        ];
        for (int wait = 0; wait < 180; wait++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            if (!SameColor(Sample(image, 20, 75), mixed[0])) continue;
            VerifyFrame(image, 0);
            for (int tick = 1; tick < expected.Length; tick++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var drawn = GetViewport().GetTexture().GetImage();
                VerifyFrame(drawn, tick);
            }
            GD.Print("PASS background palette clocks, authored layer indices, stacking and clear color");
            GetTree().Quit();
            return;
        }
        throw new InvalidOperationException("Expected the first active background palette frame.");

        void VerifyFrame(Image image, int tick)
        {
            int[] columns = [20, 105, 200];
            for (int i = 0; i < columns.Length; i++)
                CheckPixel(image, columns[i], 75, expected[tick][i], $"palette tick {tick} stage layer {i}");
            CheckPixel(image, 2, 220, Color.Color8(12, 22, 32), $"palette tick {tick} stage clear");
            if (image.SavePng(Path.Combine(output, $"stage-palette-{tick:D2}.png")) != Error.Ok)
                throw new IOException($"Unable to save stage palette frame {tick}.");
        }
    }

    private async System.Threading.Tasks.Task CheckBackgroundMutation(string output, bool useController)
    {
        var floor = Color.Color8(51, 107, 163);
        var before = Color.Color8(53, 172, 211);
        var banner = Color.Color8(39, 213, 93);
        var first = Color.Color8(211, 91, 33);
        var second = Color.Color8(165, 53, 117);
        bool sawInitial = false;
        for (int wait = 0; wait < 180; wait++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            if (SameColor(Sample(image, 54, 75), before))
            {
                CheckPixel(image, 94, 75, banner, "banner before mutation");
                if (!sawInitial && image.SavePng(Path.Combine(output, "stage-before.png")) != Error.Ok)
                    throw new IOException("Unable to save the stage before mutation.");
                sawInitial = true;
            }
            if (!sawInitial || !SameColor(Sample(image, 54, 75), first)) continue;
            CheckPixel(image, 94, 75, useController ? banner : floor,
                useController ? "controller write leaves the current frame enabled" : "banner transparency on the mutation tick");
            if (image.SavePng(Path.Combine(output, "stage-mutation.png")) != Error.Ok)
                throw new IOException("Unable to save the stage mutation tick.");
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var next = GetViewport().GetTexture().GetImage();
            CheckPixel(next, 54, 75, second, "next frame of the changed action");
            CheckPixel(next, 94, 75, floor, "transparency persists on the next tick");
            if (next.SavePng(Path.Combine(output, "stage-next.png")) != Error.Ok)
                throw new IOException("Unable to save the next stage tick.");
            if (useController)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var resumed = GetViewport().GetTexture().GetImage();
                CheckPixel(resumed, 94, 75, banner, "banner after the controller re-enables it");
                if (resumed.SavePng(Path.Combine(output, "stage-resumed.png")) != Error.Ok)
                    throw new IOException("Unable to save the re-enabled stage layer.");
                GD.Print("PASS stage pixels through a scheduled Enable controller change");
            }
            else GD.Print("PASS gold stage pixels through scripted action and transparency changes");
            GetTree().Quit();
            return;
        }
        throw new InvalidOperationException("The before/after background animation did not appear.");
    }

    private async System.Threading.Tasks.Task CaptureZoomWorld(string output)
    {
        var screenEffect = Color.Color8(253, 148, 33);
        for (int wait = 0; wait < 160; wait++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            if (!SameColor(Sample(image, 32, 134), screenEffect)) continue;
            if (image.SavePng(output) != Error.Ok)
                throw new IOException("Unable to save the zoomed world image.");
            // Measured from the fixed Go renderer at 320x240 with CameraZoom .75.
            CheckBounds(image, Color.Color8(39, 213, 93), new(59, 105, 12, 9), "fixed-position stage layer");
            CheckBounds(image, Color.Color8(211, 91, 63), new(89, 116, 12, 9), "full-delta background");
            CheckBounds(image, Color.Color8(61, 169, 239), new(196, 109, 12, 12), "half-delta foreground");
            CheckBounds(image, Color.Color8(200, 133, 43), new(269, 124, 16, 12), "explicit zoom delta");
            CheckBounds(image, Color.Color8(229, 86, 177), new(103, 203, 12, 9), "first fighter", lastColumn: 160);
            CheckBounds(image, Color.Color8(229, 86, 177), new(169, 203, 12, 9), "second fighter", firstColumn: 160);
            CheckBounds(image, Color.Color8(174, 242, 143), new(95, 173, 12, 9), "stage Explod");
            CheckBounds(image, screenEffect, new(29, 132, 16, 12), "screen Explod", tolerance: 0);
            CheckBounds(image, Color.Color8(141, 103, 240), new(35, 20, 16, 12), "lifebar", tolerance: 0);
            GD.Print("PASS non-unit zoom matches Go world geometry while screen Explod and HUD retain their bounds");
            GetTree().Quit();
            return;
        }
        throw new InvalidOperationException("The zoomed fight did not render the authored screen effect.");
    }

    private static void CheckBounds(Image image, Color color, Rect2I expected, string label,
        int firstColumn = 0, int lastColumn = 320, int tolerance = 1)
    {
        var first = new Vector2I(320, 240);
        var last = new Vector2I(-1, -1);
        for (int y = 0; y < 240; y++)
            for (int x = firstColumn; x < lastColumn; x++)
            {
                if (!SameColor(Sample(image, x, y), color)) continue;
                first = new(Math.Min(first.X, x), Math.Min(first.Y, y));
                last = new(Math.Max(last.X, x), Math.Max(last.Y, y));
            }
        var actual = new Rect2I(first, last + Vector2I.One - first);
        if (Math.Abs(actual.Position.X - expected.Position.X) > tolerance ||
            Math.Abs(actual.Position.Y - expected.Position.Y) > tolerance ||
            Math.Abs(actual.End.X - expected.End.X) > tolerance ||
            Math.Abs(actual.End.Y - expected.End.Y) > tolerance)
            throw new InvalidOperationException($"{label}: Go renderer {expected}; Godot {actual}.");
    }

    private async System.Threading.Tasks.Task CheckVerticalCamera(string output)
    {
        var backdrop = Color.Color8(17, 31, 49);
        var fixedLayer = Color.Color8(39, 213, 93);
        var movingLayer = Color.Color8(211, 91, 33);
        var scriptedLayer = Color.Color8(61, 169, 239);
        var fighter = Color.Color8(229, 86, 177);
        int groundFrame = -1;
        for (int wait = 0; wait < 160; wait++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            if (groundFrame < 0)
            {
                if (!SameColor(Sample(image, 201, 191), fighter)) continue;
                CheckPixel(image, 24, 70, fixedLayer, "fixed layer at rest");
                CheckPixel(image, 54, 70, movingLayer, "moving layer at rest");
                CheckPixel(image, 84, 70, scriptedLayer, "scripted layer at rest");
                Save(image, "vertical-rest.png");
                groundFrame = wait;
                continue;
            }
            if (wait > groundFrame + 26) break;
            if (!SameColor(Sample(image, 54, 76), movingLayer) ||
                !SameColor(Sample(image, 54, 75), backdrop)) continue;
            // A camera bound of -12 moves the fighter by 12 and the 0.5-delta stage layer by 6.
            CheckPixel(image, 24, 70, fixedLayer, "fixed layer during the jump");
            CheckPixel(image, 54, 75, backdrop, "top edge of the moving layer during the jump");
            CheckPixel(image, 84, 75, backdrop, "top edge of the scripted layer during the jump");
            CheckPixel(image, 84, 76, scriptedLayer, "runtime delta.y moves the scripted layer by 6 pixels");
            CheckPixel(image, 201, 201, backdrop, "top edge of the grounded fighter after scroll");
            CheckPixel(image, 201, 202, fighter, "grounded fighter follows the camera");
            Save(image, "vertical-scrolled.png");
            GD.Print("PASS vertical camera moves fighters and authored background layers by their own scales");
            GetTree().Quit();
            return;
        }
        throw new InvalidOperationException("The authored stage and grounded fighter did not scroll vertically.");

        void Save(Image image, string name)
        {
            if (image.SavePng(Path.Combine(output, name)) != Error.Ok)
                throw new IOException($"Unable to save rendered camera frame {name}.");
        }
    }

    private async System.Threading.Tasks.Task CheckScriptedOffset(string output)
    {
        Vector2I[] left = [new(109, 185), new(108, 190), new(107, 190), new(108, 190), new(109, 190), new(108, 190)];
        Vector2I[] right = [new(199, 190), new(199, 190), new(205, 190), new(199, 190), new(199, 190), new(199, 190)];
        for (int wait = 0; wait < 180; wait++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = GetViewport().GetTexture().GetImage();
            if (Marker(image, 80, 160).X == 160) continue;
            VerifyFrame(image, 0);
            for (int tick = 1; tick < left.Length; tick++)
            {
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var drawn = GetViewport().GetTexture().GetImage();
                VerifyFrame(drawn, tick);
            }
            GD.Print("PASS scripted Offset pixels, world-axis application and tick reset");
            GetTree().Quit();
            return;
        }
        throw new InvalidOperationException("The Offset marker was not drawn.");

        void VerifyFrame(Image image, int frame)
        {
            var actualLeft = Marker(image, 80, 160);
            var actualRight = Marker(image, 160, 260);
            if (left[frame] != actualLeft || right[frame] != actualRight)
                throw new InvalidOperationException($"Offset frame {frame}: expected {left[frame]} and {right[frame]}, got {actualLeft} and {actualRight}.");
            if (image.SavePng(Path.Combine(output, $"scripted-offset-{frame:D2}.png")) != Error.Ok)
                throw new IOException($"Unable to save Offset frame {frame}.");
        }

        static Vector2I Marker(Image image, int first, int last)
        {
            var paint = Color.Color8(229, 86, 177);
            int x = last, y = 220;
            for (int row = 180; row < 220; row++)
            for (int column = first; column < last; column++)
            {
                if (!SameColor(Sample(image, column, row), paint)) continue;
                x = Math.Min(x, column);
                y = Math.Min(y, row);
            }
            return new(x, y);
        }
    }

    private static void CheckReflection(Image image, bool enabled)
    {
        var floor = Color.Color8(51, 107, 163);
        int painted = 0;
        // The original uses source 128 and destination 127 for an opaque AIR frame.
        int amount = enabled ? 128 : 0, keep = 255 - amount;
        // Player 1 starts at (108, 210). Match a patch below the ground line to the mirrored sprite above it.
        for (int y = 181; y < 191; y++)
        for (int x = 96; x < 119; x++)
        {
            var sprite = Sample(image, x, y);
            if (sprite == floor) continue;
            int reflectedY = 419 - y;
            var reflected = Sample(image, x, reflectedY);
            if (Math.Abs(reflected.R8 - (sprite.R8 * amount + floor.R8 * keep) / 255f) < 2 &&
                Math.Abs(reflected.G8 - (sprite.G8 * amount + floor.G8 * keep) / 255f) < 2 &&
                Math.Abs(reflected.B8 - (sprite.B8 * amount + floor.B8 * keep) / 255f) < 2)
                painted++;
        }
        if (painted < 80)
            throw new InvalidOperationException($"The authored reflection state matched only {painted} fighter pixels.");
    }

    private static Color Sample(Image image, int x, int y) =>
        image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);

    private static bool SameColor(Color first, Color second) =>
        Math.Abs(first.R8 - second.R8) <= 1 && Math.Abs(first.G8 - second.G8) <= 1 &&
        Math.Abs(first.B8 - second.B8) <= 1;

    private static void CheckPixel(Image image, int x, int y, Color expected, string description)
    {
        var actual = Sample(image, x, y);
        if (!SameColor(actual, expected))
            throw new InvalidOperationException($"{description} at {x},{y}: expected {expected}, got {actual}.");
    }
}
