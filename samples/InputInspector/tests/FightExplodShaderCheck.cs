using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

public partial class FightExplodShaderCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            string[] arguments = OS.GetCmdlineUserArgs();
            string fixture = arguments[0], output = arguments[1];
            Directory.CreateDirectory(output);
            const string fighter = "chars/reference-walker/reference-walker.def";
            var definition = MatchDefinition.Load(fixture, fighter, fighter, "stages/reference-flat.def",
                "reference/fight.def", "reference/config.ini");
            var match = definition.Start(783);
            var window = GetWindow();
            window.ContentScaleSize = new(320, 240);
            window.Size = new(320, 240);
            var backdrop = new Sprite2D { Texture = Stripes(), Centered = false, ZIndex = -100 };
            AddChild(backdrop);
            var layer = new Node2D();
            AddChild(layer);
            var effects = new GodotExplodPresentation(layer, definition, 1, 1, new());
            var trace = Enumerable.Range(0, 8).Select(frame => match.Step(new(frame, InputBits.None, InputBits.None))).ToArray();
            int[][] activeShaders = [[], [80], [80, 81], [80, 81], [80], [], [], []];
            foreach (var frame in trace)
            {
                var active = frame.Explods.Where(effect => effect.Shader.HasValue).Select(effect => effect.Id);
                if (!active.SequenceEqual(activeShaders[(int)frame.Frame]))
                    throw new InvalidDataException($"Unexpected shader lifetime at frame {frame.Frame}.");
                effects.Present(frame, new(320, 240));
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage();
                if (image.GetWidth() != 320 || image.GetHeight() != 240)
                    throw new InvalidDataException($"Shader probe expected a 320×240 target but received {image.GetSize()}.");
                AssertPixel(frame.Frame, image);
                var save = image.SavePng(Path.Combine(output, $"frame-{frame.Frame}.png"));
                if (save != Error.Ok) throw new IOException($"Image write failed with {save}.");
            }
            File.WriteAllText(Path.Combine(output, "frames.json"),
                JsonSerializer.Serialize(trace.Select(frame => new
                {
                    frame.Frame,
                    Explods = frame.Explods.Select(effect => new { effect.Id, effect.Shader })
                }), new JsonSerializerOptions { WriteIndented = true }));
            GD.Print("PASS single and stacked Explod shader pixels and expiry");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private static void AssertPixel(long frame, Image image)
    {
        // Pixels sampled independently from the fixed Go renderer at the same fight ticks.
        (int X, int Y, int R, int G, int B) sample = frame switch
        {
            0 => (19, 40, 247, 204, 57),
            1 => (19, 40, 122, 113, 97),
            2 => (21, 21, 210, 177, 69),
            3 => (21, 21, 247, 204, 57),
            5 => (14, 40, 52, 184, 209),
            7 => (19, 40, 247, 204, 57),
            _ => default,
        };
        if (sample == default) return;
        var color = image.GetPixel(sample.X, sample.Y);
        if (Math.Abs(color.R8 - sample.R) > 1 || Math.Abs(color.G8 - sample.G) > 1 ||
            Math.Abs(color.B8 - sample.B) > 1)
            throw new InvalidDataException($"Unexpected shader output at frame {frame}, pixel {sample.X},{sample.Y}: {color}.");
    }

    private static ImageTexture Stripes()
    {
        byte[][] colors = [[33, 47, 125, 255], [247, 204, 57, 255], [73, 202, 156, 255]];
        var pixels = new byte[320 * 240 * 4];
        for (int y = 0; y < 240; y++)
            for (int x = 0; x < 320; x++)
                colors[x / 18 % colors.Length].CopyTo(pixels, (y * 320 + x) * 4);
        using var image = Image.CreateFromData(320, 240, false, Image.Format.Rgba8, pixels);
        return ImageTexture.CreateFromImage(image);
    }
}
