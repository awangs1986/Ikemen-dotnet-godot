using System.Threading.Tasks;
using Godot;

public partial class FightHudCheck
{
    private async Task CheckTrueTypeCountdown(string content, bool subpixel)
    {
        var authored = new Rgb(16, 32, 48);
        var colored = new Rgb(28, 17, 40);
        for (int frame = 0; frame <= 4; frame++)
        {
            if (frame > 0) await DrawFrame();
            using var image = Capture(content, "countdown-truetype", frame);
            bool active = frame is > 0 and < 4;
            Pixel(image, 146, 65, active ? colored : authored, "TrueType countdown palette");
            if (subpixel)
            {
                var edge = active ? new Rgb(0, 0, 4) : new Rgb(8, 16, 24);
                Pixel(image, 144, 65, edge, "TrueType countdown leading half-coverage edge");
                Pixel(image, 152, 65, edge, "TrueType countdown trailing half-coverage edge");
            }
            Pixel(image, 154, 65, new(0, 0, 0), "TrueType gap preserves the backdrop");
        }
        GD.Print("PASS TrueType countdown applies authored PalFX for three steps and restores font paint");
    }
}
