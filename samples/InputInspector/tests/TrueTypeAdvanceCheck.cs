using System;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;
using Vector2N = System.Numerics.Vector2;

public partial class TrueTypeAdvanceCheck : Node
{
    public override void _Ready()
    {
        try
        {
            var root = OS.GetCmdlineUserArgs()[0];
            var startup = DesktopStartup.Load(root, ["-r", "data/ikemen1/system.def"], persist: false);
            var text = new GodotScreenpackText(startup);
            string[] lines = ["AVATAR", "ffi", "WW", "A A", "0;9", "éû", "ŒÉ", "中文", "🙂"];
            // Frozen from the pinned Go runtime with the stock Open Sans face.
            (int Height, int[] Widths)[] rows =
            [
                (-1, [99, 25, 50, 41, 37, 32, 40, 32, 16]),
                (13, [47, 11, 24, 19, 17, 15, 19, 16, 8]),
                (17, [63, 16, 32, 26, 25, 20, 25, 20, 10]),
                (29, [105, 27, 54, 44, 42, 34, 43, 34, 17]),
            ];
            foreach (var (height, widths) in rows)
            {
                var style = new ScreenpackTextStyle(new ScreenpackMenuFont(true, -1, "font/Open_Sans.def",
                    0, 1, 255, 255, 255, 255, height),
                    Vector2N.Zero, Vector2N.One, new(320, 240), 0, null);
                for (int i = 0; i < lines.Length; i++)
                {
                    var measured = text.Measure(style, lines[i], 1);
                    if (measured != widths[i])
                        throw new InvalidOperationException($"TrueType width {height} / {lines[i]}: expected {widths[i]}, got {measured}");
                }
            }
            GD.Print("PASS TrueType advance reproduces the pinned font, including missing runes at four sizes.");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }
}
