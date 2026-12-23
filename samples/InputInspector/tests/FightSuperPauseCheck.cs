using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Samples;

/// <summary>Checks SuperPause source contribution in the actual 2D match presenter.</summary>
public partial class FightSuperPauseCheck : Node
{
    public override async void _Ready()
    {
        var preparedFiles = new List<string>();
        try
        {
            string root = OS.GetCmdlineUserArgs()[0];
            var startup = DesktopStartup.Load(root, ["-config", "reference/config.ini"], persist: false);
            const string fighter = "chars/reference-walker/reference-walker.def";
            var match = MatchDefinition.Load(root, fighter, fighter, "stages/reference-flat.def",
                "reference/fight.def", startup.ConfigPath);
            using var view = new SpriteDuelPresentation(this, root, match, match.Start(783),
                firstPalette: 1, secondPalette: 1, stageStartup: startup);
            var firstBody = (Sprite2D)FindChild("Fighter1", recursive: true, owned: false);
            // The match has finished loading. Its first body and effect draws must use that content.
            foreach (string name in new[] { "walker.sff", "walker.air" })
            {
                string path = Path.Combine(root, "chars", "reference-walker", name);
                File.Move(path, path + ".loaded");
                preparedFiles.Add(path);
            }

            for (int tick = 0; tick <= 7; tick++)
            {
                var frame = view.Step(new(tick, InputBits.None, InputBits.None));
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                bool dimmed = tick is >= 3 and <= 6;
                if (frame.SuperPauseBrightness != (dimmed ? .5f : (float?)null))
                    throw new InvalidOperationException($"Frame {tick} published the wrong SuperPause brightness.");
                using var image = GetViewport().GetTexture().GetImage();

                const int maximum = 255;
                int draw = dimmed ? 127 : maximum;
                var background = Color.Color8(80, 120, 160);
                var body = Color.Color8(210, 130, 70);
                var effect = Color.Color8(60, 35, 20);
                var tintedBackground = Blend(background, draw);
                Check(image, 5, 115, Color.Color8(15, 27, 39), "unchanged clear color");
                Check(image, 25, 120, tintedBackground, "authored backdrop");
                Check(image, 37, 145, Blend(Color.Color8(90, 40, 110), dimmed ? 64 : 128,
                    tintedBackground, 127), "authored destination weight");
                Check(image, 105, 198, body, "owner sprite");
                Check(image, 215, 198, Blend(body, draw), "opponent sprite");
                Check(image, 105, 217, Blend(body, dimmed ? 64 : 128, tintedBackground, 127), "reflected owner sprite");
                Check(image, 128, 124, Blend(effect, maximum, tintedBackground, maximum), "owner additive effect");
                Check(image, 192, 124, Blend(effect, draw, tintedBackground, maximum), "opponent additive effect");
                Check(image, 140, 133, Blend(effect, maximum, tintedBackground, maximum), "owner additive projectile");
                Check(image, 180, 133, Blend(effect, draw, tintedBackground, maximum), "opponent additive projectile");
            }

            ulong standingTexture = firstBody.Texture.GetInstanceId();
            bool changed = false;
            for (int tick = 8; tick <= 30; tick++)
            {
                var frame = view.Step(new(tick, InputBits.None, InputBits.None));
                if (frame.Player1.Action != 901) continue;
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var image = GetViewport().GetTexture().GetImage();
                Check(image, 105, 198, Color.Color8(70, 180, 210), "new body animation from prepared files");

                view.Step(new(tick + 1, InputBits.None, InputBits.None));
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var reused = GetViewport().GetTexture().GetImage();
                Check(reused, 117, 198, Color.Color8(210, 130, 70), "shared sprite with a different AIR offset");
                if (firstBody.Texture.GetInstanceId() != standingTexture)
                    throw new InvalidOperationException("The second action uploaded the same SFF sprite again.");
                changed = true;
                break;
            }
            if (!changed) throw new InvalidOperationException("The fixture did not reach the second body action.");

            GD.Print("PASS SuperPause 2D stage, fighters, reflections, Explods and projectiles");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
        finally
        {
            foreach (string path in preparedFiles) File.Move(path + ".loaded", path);
        }
    }

    private static Color Blend(Color source, int add, Color target = default, int keep = 0) =>
        new((source.R * add + target.R * keep) / 255,
            (source.G * add + target.G * keep) / 255,
            (source.B * add + target.B * keep) / 255);

    private static void Check(Image image, int x, int y, Color expected, string label)
    {
        var actual = image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);
        if (Math.Abs(actual.R8 - expected.R8) > 2 || Math.Abs(actual.G8 - expected.G8) > 2 ||
            Math.Abs(actual.B8 - expected.B8) > 2)
            throw new InvalidOperationException($"{label} at {x},{y}: expected {expected}, got {actual}.");
    }
}
