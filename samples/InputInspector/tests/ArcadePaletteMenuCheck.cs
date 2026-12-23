using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core.Sprites;

/// <summary>Drives the authored palette menu, then checks the chosen ACT on the first fight sprite.</summary>
public partial class ArcadePaletteMenuCheck : Node
{
    private readonly record struct Rgb(int Red, int Green, int Blue);

    private static readonly Rgb Backdrop = new(9, 27, 45);
    private static readonly Rgb MenuBackground = new(45, 74, 112);
    private static readonly Rgb ActiveCursor = new(244, 209, 23);
    private static readonly Rgb PreviewCursor = new(241, 131, 79);
    private static readonly Rgb MenuNumber = new(246, 200, 87);
    private static readonly Rgb MenuCaption = new(116, 223, 192);
    private static readonly Rgb FirstPalette = new(219, 68, 102);
    private static readonly Rgb SecondPalette = new(62, 155, 209);
    private static readonly Rgb ActMark = new(183, 64, 171);
    private static readonly Rgb ActFill = new(39, 152, 113);
    private static readonly string[] One = ["..##..", ".###..", "...#..", "...#..", "...#..", ".####."];
    private static readonly string[] Two = [".####.", "#....#", "....#.", "..##..", ".#....", "######"];
    private static readonly string[] Three = ["#####.", ".....#", "..###.", ".....#", ".....#", "#####."];
    private static readonly string[] Caption = ["#####.", "#....#", "#....#", "#####.", "#.....", "#....."];

    private const int CursorX = 90, CursorY = 70, FaceX = 200, FaceY = 118;
    private bool headless;
    private string content = "";

    public override async void _Ready()
    {
        try
        {
            content = OS.GetCmdlineUserArgs()[1];
            headless = DisplayServer.GetName() == "headless";
            await WaitFor(() => FocusText() == "Camp", "title");
            await Press(Key.F);
            await WaitFor(() => FocusText() == "AB", "initial roster");
            await Press(Key.D);
            CheckRoster("Rider navigation");
            CheckClosedMenu("before");

            await Press(Key.G); // B maps to the external ACT slot 3 in Rider's DEF.
            CheckPaletteLock("palette opening");
            CheckOpenMenu("initial ACT preview", Three, ActMark);
            await Press(Key.A);
            CheckPaletteLock("previous palette");
            CheckOpenMenu("previous palette", Two, SecondPalette);
            await Press(Key.Space); // Menu command cancels only the palette selection.
            CheckRoster("palette cancellation");
            CheckClosedMenu("cancelled");

            await Press(Key.F); // Enter again with A's slot 1, independently of the cancelled slot 2.
            CheckPaletteLock("palette re-entry");
            CheckOpenMenu("palette re-entry", One, FirstPalette);
            await Press(Key.D);
            CheckPaletteLock("next palette");
            CheckOpenMenu("next palette", Two, SecondPalette);
            await Press(Key.D);
            CheckPaletteLock("ACT palette revisited");
            CheckOpenMenu("ACT palette revisited", Three, ActMark);
            await Press(Key.F);
            await WaitFor(() => VisibleVersus(), "confirmed Arcade pairing");

            SendKey(Key.G, true); // This fixture binds VS confirmation to B.
            try { await WaitFor(() => VisibleFighters().Length == 2, "first fight presentation"); }
            finally { SendKey(Key.G, false); }
            CheckFightPalette();
            if (!headless)
            {
                using var fight = Capture("fight");
                GD.Print("PASS rendered authored Arcade palette menu, directional ACT preview, cancellation, re-entry and ACT fight colors");
            }
            else
                GD.Print("PASS headless authored Arcade palette menu, cancellation, re-entry, VS pairing and ACT fight colors");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private void CheckRoster(string checkpoint)
    {
        if (FocusText() != "CD")
            throw new InvalidOperationException($"expected Rider roster after {checkpoint}, got '{FocusText()}'.");
    }

    private void CheckPaletteLock(string checkpoint)
    {
        var roster = FindChildren("*", "Button", true, false).OfType<Button>()
            .Any(button => button.IsVisibleInTree() && button.Text == "CD" && button.Disabled);
        if (!roster || FocusText() is not (null or "CD"))
            throw new InvalidOperationException($"expected Rider roster after {checkpoint}, got '{FocusText()}'.");
    }

    private void CheckClosedMenu(string checkpoint)
    {
        if (headless) return;
        using var image = Capture(checkpoint);
        Pixel(image, 143, 180, Backdrop, checkpoint);
        Pixel(image, CursorX, CursorY, ActiveCursor, checkpoint);
        // A normal portrait is wider than the authored palette preview.
        Pixel(image, FaceX + 16, FaceY + 2, FirstPalette, checkpoint);
    }

    private void CheckOpenMenu(string checkpoint, string[] number, Rgb preview)
    {
        if (headless) return;
        using var image = Capture(checkpoint);
        Pixel(image, 142, 180, Backdrop, checkpoint);
        Pixel(image, 143, 180, MenuBackground, checkpoint);
        Pixel(image, 218, 203, MenuBackground, checkpoint);
        Pixel(image, 219, 203, Backdrop, checkpoint);
        Pixel(image, CursorX, CursorY, PreviewCursor, checkpoint);
        Glyph(image, 152, 184, number, MenuNumber, checkpoint);
        Glyph(image, 166, 184, Caption, MenuCaption, checkpoint);
        Pixel(image, FaceX + 2, FaceY + 2, preview, checkpoint);
        Pixel(image, FaceX + 16, FaceY + 2, Backdrop, checkpoint);
    }

    private void CheckFightPalette()
    {
        string path = Path.Combine(content, "chars/hit-confirm/robot.sff");
        var archive = IndexedSpriteArchive.Decode(File.ReadAllBytes(path), path);
        var idle = archive.Find(0, 0) ?? throw new InvalidDataException("Missing authored idle sprite.");
        // The fixture spawns P1 on the left. The renderer may reorder the sprite nodes.
        using var image = VisibleFighters().MinBy(sprite => sprite.Position.X)!.Texture.GetImage();
        byte[] rgba = image.GetData();
        var indices = idle.Indices.Span;
        if (rgba.Length != indices.Length * 4 || indices.IndexOf((byte)1) < 0)
            throw new InvalidDataException("The first fighter must show the authored indexed idle frame.");
        for (int pixel = 0; pixel < indices.Length; pixel++)
        {
            int offset = pixel * 4;
            var expected = indices[pixel] switch { 0 => default, 1 => ActMark, _ => ActFill };
            int alpha = indices[pixel] == 0 ? 0 : 255;
            if (rgba[offset] != expected.Red || rgba[offset + 1] != expected.Green ||
                rgba[offset + 2] != expected.Blue || rgba[offset + 3] != alpha)
                throw new InvalidDataException($"ACT fight colors differ on P1 pixel {pixel}, index {indices[pixel]}: " +
                    $"expected {expected} alpha {alpha}, got ({rgba[offset]},{rgba[offset + 1]},{rgba[offset + 2]},{rgba[offset + 3]}).");
        }
    }

    private Image Capture(string checkpoint)
    {
        var image = GetViewport().GetTexture().GetImage();
        string file = $"palette-{checkpoint.Replace(' ', '-')}.png";
        if (image.SavePng(Path.Combine(content, file)) == Error.Ok) return image;
        image.Dispose();
        throw new IOException($"Unable to save evidence for {checkpoint}.");
    }

    private static void Glyph(Image image, int left, int top, string[] rows, Rgb ink, string checkpoint)
    {
        for (int y = 0; y < rows.Length; y++)
        for (int x = 0; x < rows[y].Length; x++)
            Pixel(image, left + x, top + y, rows[y][x] == '#' ? ink : MenuBackground, checkpoint);
    }

    private static void Pixel(Image image, int x, int y, Rgb expected, string checkpoint)
    {
        var actual = image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);
        if (Math.Abs(actual.R8 - expected.Red) > 1 || Math.Abs(actual.G8 - expected.Green) > 1 ||
            Math.Abs(actual.B8 - expected.Blue) > 1)
            throw new InvalidDataException($"{checkpoint} at {x},{y}: expected {expected}, got ({actual.R8},{actual.G8},{actual.B8}).");
    }

    private Sprite2D[] VisibleFighters() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Where(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null).ToArray();

    private string? FocusText() => (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private bool VisibleVersus() => FindChildren("ArcadeVersus", "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private SignalAwaiter NextFrame() => headless
        ? ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame)
        : ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private async Task WaitFor(Func<bool> ready, string checkpoint)
    {
        for (int tick = 0; tick < 120; tick++)
        {
            await NextFrame();
            if (ready()) return;
        }
        throw new InvalidOperationException($"Timed out at {checkpoint} with focus '{FocusText()}'.");
    }

    private async Task Press(Key key)
    {
        SendKey(key, true);
        await NextFrame();
        SendKey(key, false);
        await NextFrame();
        await NextFrame();
    }

    private static void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }
}
