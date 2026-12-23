using System;
using System.IO;
using System.Threading.Tasks;
using Godot;

public partial class FightHudCheck
{
    private async Task CheckPowerBars(string content)
    {
        Rgb background = new(30, 50, 70), baseFill = new(220, 30, 80);
        Rgb nextLevel = new(45, 145, 230), maxFill = new(245, 220, 80), maxText = new(60, 230, 120);
        using (var empty = Capture(content, "power-empty", 0))
        {
            Pixel(empty, 50, 68, background, "zero P1 power exposes its background");
            Pixel(empty, 270, 68, background, "zero P2 power exposes its background");
        }

        int elapsed = 0;
        int partialAt = await Find("power-partial", frame => IsPixel(frame, 55, 68, baseFill), frame =>
        {
            Pixel(frame, 44, 68, background, "left half-filled bar clips before its leading edge");
            Pixel(frame, 45, 68, baseFill, "left half-filled bar includes the first clipped pixel");
            Pixel(frame, 263, 68, baseFill, "750 of P2's 3500 points draws nine pixels");
            Pixel(frame, 264, 68, background, "right fill clips at its authored extent");
        });
        int thresholdAt = await Find("power-threshold", frame => IsPixel(frame, 270, 68, nextLevel), frame =>
        {
            Pixel(frame, 55, 68, background, "P1 level bar resets its fill exactly at 1000");
            Pixel(frame, 274, 68, nextLevel, "a whole-range P2 bar at 1750 of 3500 reaches its halfway edge");
            Pixel(frame, 275, 68, background, "half of the right bar leaves its outer half empty");
        });
        int rightMaxAt = await Find("power-right-max", frame => IsPixel(frame, 294, 68, maxFill), frame =>
        {
            Pixel(frame, 35, 68, nextLevel, "1750 advances the new left level to three quarters");
            Pixel(frame, 34, 68, background, "the left level's clipped end stays inclusive");
            Pixel(frame, 255, 68, maxFill, "the right maximum fills the entire bar");
            Pixel(frame, 251, 81, maxText, "the right maximum counter uses the authored M glyph and tint");
        });
        int leftMaxAt = await Find("power-left-max", frame => IsPixel(frame, 25, 68, maxFill), frame =>
        {
            Pixel(frame, 64, 68, maxFill, "the left maximum fills through its reversed endpoint");
            Pixel(frame, 56, 81, maxText, "the left maximum counter uses the authored M glyph and tint");
            if (IsPixel(frame, 270, 68, background) || IsPixel(frame, 270, 68, maxFill))
                throw new InvalidDataException("NoPowerbarDisplay did not hide the right side's background and fill.");
        });
        if (thresholdAt - partialAt != 14 || rightMaxAt - thresholdAt != 16 || leftMaxAt - rightMaxAt != 16)
            throw new InvalidDataException("Power bar art did not follow the authored power changes on their logic frames.");
        GD.Print("PASS both authored Powerbars render exact fill edges, thresholds, counters, visibility and tick timing");

        async Task<int> Find(string name, Func<Image, bool> started, Action<Image> check)
        {
            for (int frame = 0; frame < 90; frame++)
            {
                await DrawFrame();
                elapsed++;
                using var image = GetViewport().GetTexture().GetImage();
                if (!started(image)) continue;
                check(image);
                using var captured = Capture(content, name, elapsed);
                return elapsed;
            }
            throw new InvalidDataException($"Never drew '{name}' through the desktop fight.");
        }
    }
}
