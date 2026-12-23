using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core.Sprites;

/// <summary>Checks the authored selection pixels, then enters a real fight through the same controls.</summary>
public partial class ArcadeSelectionGraphicsCheck : Node
{
    private readonly record struct Rgb(int Red, int Green, int Blue);

    private static readonly Rgb Clear = new(9, 27, 45);
    private static readonly Rgb Cell = new(20, 80, 105);
    private static readonly Rgb Cursor = new(244, 209, 23);
    private static readonly Rgb RandomTile = new(230, 70, 90);
    private static readonly Rgb NameInk = new(230, 210, 165);
    private static readonly Rgb GrovePortrait = new(145, 20, 180);
    private static readonly Rgb GroveFace = new(96, 40, 246);
    private static readonly Rgb RiderPortrait = new(49, 205, 220);
    private static readonly Rgb RiderFaceFirst = new(182, 89, 43);
    private static readonly Rgb WardenFace = new(238, 180, 20);
    private static readonly Rgb KeeperFace = new(12, 165, 111);
    private static readonly Rgb RiderFaceSecond = new(48, 166, 203);
    private static readonly Rgb GroveRear = new(30, 121, 77);
    private static readonly Rgb GroveRearStripe = new(245, 159, 50);
    private static readonly Rgb RiderRear = new(66, 110, 220);
    private static readonly Rgb RiderRearStripe = new(248, 102, 172);
    private static readonly Rgb RandomRear = new(214, 80, 46);
    private const int GridX = 32, GridY = 70, ColumnStep = 29, RowStep = 27;
    private const int FaceX = 200, FaceY = 118;

    private bool headless;
    private bool projectedGrid;
    private string content = "";
    private Dictionary<string, string[]> glyphs = new(StringComparer.Ordinal);

    public override async void _Ready()
    {
        try
        {
            var arguments = OS.GetCmdlineUserArgs();
            content = arguments[1];
            projectedGrid = arguments.Contains("--project-grid-check");
            headless = DisplayServer.GetName() == "headless";
            if (!headless)
                glyphs = JsonSerializer.Deserialize<Dictionary<string, string[]>>(
                    File.ReadAllBytes(Path.Combine(content, "selection-glyphs.json")))!;
            if (arguments.Contains("--random-session-check"))
            {
                await CheckRandomSession(arguments.Contains("--random-session-music"),
                    arguments.Contains("--random-session-title-music"));
                GetTree().Quit();
                return;
            }
            bool restartSound = arguments.Contains("--random-cue-restart");
            if (restartSound || arguments.Contains("--random-cue-overlap"))
            {
                await CheckRandomCuePlayback(restartSound);
                GetTree().Quit();
                return;
            }
            await WaitFor(() => FocusText() == "Camp", "title");
            await Press(Key.F);
            CheckSelectionFocus("AB");
            if (!headless)
            {
                using var initial = Capture("initial");
                CheckCursor(initial, GridX, GridY, "initial cursor");
                CheckRect(initial, GridX + ColumnStep, GridY, 22, 18, Cell, "empty cell background");
                CheckRect(initial, GridX + 22, GridY, 7, 18, Clear, "column spacing");
                CheckRect(initial, GridX, GridY + 18, 22, 9, Clear, "row spacing");
                CheckRect(initial, GridX + 3, GridY + 4, 5, 7, GrovePortrait, "character thumbnail");
                if (projectedGrid)
                {
                    // Row one at (90,97) projects around (160,120). Its bottom edge runs from x=73.8 to 100.9 at y=110.9.
                    CheckPixel(initial, 84, 109, Cell, "projected cell covers the shifted corner");
                    CheckPixel(initial, 108, 109, Clear, "projected cell leaves space outside the trapezoid");
                    CheckPixel(initial, 93, 103, RandomTile, "random cell art follows the row projection and portrait offset");
                }
                else
                    CheckRect(initial, GridX + 2 * ColumnStep + 3, GridY + RowStep + 4, 7, 6,
                              RandomTile, "random icon uses the portrait offset");
                CheckFace(initial, GroveFace);
                CheckRear(initial, GroveRear, GroveRearStripe);
                CheckName(initial, "AB");
            }

            await Press(Key.D);
            CheckSelectionFocus("CD");
            if (!headless)
            {
                using var moved = Capture("rider");
                CheckPixel(moved, GridX, GridY, Cell, "previous cursor removed");
                CheckCursor(moved, GridX + 2 * ColumnStep, GridY, "cursor skips the empty middle cell");
                CheckRect(moved, GridX + 2 * ColumnStep + 3, GridY + 4, 5, 7, RiderPortrait, "next thumbnail");
                CheckFace(moved, RiderFaceFirst);
                CheckRear(moved, RiderRear, RiderRearStripe);
                CheckName(moved, "CD");

                await WaitFor(() =>
                {
                    using var frame = GetViewport().GetTexture().GetImage();
                    return HasColor(frame, FaceX, FaceY, RiderFaceSecond);
                }, "Rider AIR second frame");
                using (var secondFace = Capture("rider-second")) CheckFace(secondFace, RiderFaceSecond);
                await CheckFaceDuration(RiderFaceSecond, 11);
                await CheckFaceDuration(RiderFaceFirst, 9);
                using (var looped = Capture("rider-loop")) CheckFace(looped, RiderFaceSecond);
            }

            await Press(Key.S);
            CheckSelectionFocus("Random");
            if (!headless)
            {
                using var random = Capture("random");
                CheckPixel(random, GridX + 2 * ColumnStep, GridY, Cell, "cursor leaves the first row");
                if (projectedGrid)
                {
                    CheckPixel(random, 90, 110, Cursor, "cursor follows the projected bottom edge");
                    CheckPixel(random, 90, 114, Clear, "projected cursor does not retain its flat bottom edge");
                    CheckPixel(random, 93, 103, RandomTile, "projected cursor preserves the random tile interior");
                }
                else
                {
                    CheckCursor(random, GridX + 2 * ColumnStep, GridY + RowStep, "random cell is navigable");
                    CheckRect(random, GridX + 2 * ColumnStep + 3, GridY + RowStep + 4, 7, 6,
                              RandomTile, "cursor preserves the random tile interior");
                }
                CheckFace(random, GroveFace); // Seed 783 draws Grove first when the primary face has no random art.
                CheckRect(random, 182, 107, 11, 7, RandomRear, "rear random art uses its own theme offset from the primary face origin");
                CheckPixel(random, 200, 113, Clear, "random art replaces the previous fighter's rear portrait");
            }

            await Press(Key.W);
            CheckSelectionFocus("CD");
            if (!headless)
            {
                using var returned = Capture("rider-returned");
                CheckFace(returned, RiderFaceFirst);
                CheckCursor(returned, GridX + 2 * ColumnStep, GridY, "cursor returns to flat geometry");
            }
            await Press(Key.G); // The Rider definition overrides B to palette 1.
            await WaitFor(() => VisibleVersus(), "confirmed Arcade fighter pairing");
            SendKey(Key.G, true); // This fixture binds VS confirmation to B.
            try { await WaitFor(() => Fighters().Length == 2, "first fight presentation"); }
            finally { SendKey(Key.G, false); }
            VerifyPalette();
            if (headless)
                GD.Print("PASS headless authored Arcade selection focus AB, CD and Random, confirmed VS pairing and first fight palette");
            else
            {
                using var fight = Capture("fight");
                GD.Print("PASS rendered authored Arcade grid, spacing, cursor, foreground and projected rear portraits, AIR preview ticks, random tile, name and confirmed fight palette");
            }
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private async Task CheckRandomSession(bool music, bool titleMusic)
    {
        await OpenRandom();
        using (var first = Capture("random-session-first")) CheckFace(first, music ? KeeperFace : GroveFace);
        if (titleMusic)
        {
            // After Select's draw, seed 783 yields Keeper, Rider, Grove, Warden. Exhaust that bag before returning.
            foreach (var face in new[] { RiderFaceFirst, GroveFace, WardenFace })
                await WaitFor(() =>
                {
                    using var frame = GetViewport().GetTexture().GetImage();
                    return HasColor(frame, FaceX, FaceY, face);
                }, $"remaining first-visit portrait {face}");
        }
        await Press(Key.Escape);
        await OpenRandom();
        using (var next = Capture("random-session-next"))
            CheckFace(next, titleMusic ? KeeperFace : music ? RiderFaceFirst : WardenFace);
        GD.Print(titleMusic
            ? "PASS returning to Arcade draws title BGM exactly once before the second select BGM and next shuffle"
            : music
                ? "PASS one authored select BGM candidate advances the shuffle RNG before the first preview"
                : "PASS Arcade resets its cursor and retains the next random draw after cancelling and re-entering");

        async Task OpenRandom()
        {
            await WaitFor(() => FocusText() == "Camp", "Arcade menu");
            await Press(Key.F);
            CheckSelectionFocus("AB");
            await Press(Key.D);
            CheckSelectionFocus("CD");
            await Press(Key.S);
            CheckSelectionFocus("Random");
        }
    }

    private async Task CheckRandomCuePlayback(bool restart)
    {
        await WaitFor(() => FocusText() == "Camp", "Arcade menu");
        await Press(Key.F);
        CheckSelectionFocus("AB");
        await Press(Key.D);
        CheckSelectionFocus("CD");
        await Press(Key.S);
        CheckSelectionFocus("Random");

        var movement = Voices(12000).Select(player => player.GetInstanceId()).ToArray();
        if (movement.Length != 2) throw new InvalidOperationException("Both cursor movement cues must still be playing.");
        for (int tick = 0; tick < 16; tick++)
            await NextFrame();

        int random = Voices(16000).Length;
        if (restart ? random != 1 : random < 2)
            throw new InvalidOperationException($"Random cue restart={restart} has {random} playing voices.");
        if (!movement.All(Voices(12000).Select(player => player.GetInstanceId()).Contains))
            throw new InvalidOperationException("Restarting a random cue stopped an independent movement cue.");
        GD.Print($"PASS Arcade random cue restart={restart} keeps {random} random voices and both movement voices");

        AudioStreamPlayer[] Voices(int rate) => FindChildren("ScreenpackMenuSound*", "AudioStreamPlayer", true, false)
            .OfType<AudioStreamPlayer>().Where(player => player.Playing &&
                player.Stream is AudioStreamWav wav && wav.MixRate == rate).ToArray();
    }

    private Image Capture(string checkpoint)
    {
        var image = GetViewport().GetTexture().GetImage();
        if (image.SavePng(Path.Combine(content, $"selection-{checkpoint}.png")) != Error.Ok)
        {
            image.Dispose();
            throw new IOException($"Unable to save selection evidence at {checkpoint}.");
        }
        return image;
    }

    private void CheckCursor(Image image, int x, int y, string context)
    {
        CheckRect(image, x, y, 22, 1, Cursor, context);
        CheckRect(image, x, y + 17, 22, 1, Cursor, context);
        CheckRect(image, x, y + 1, 1, 16, Cursor, context);
        CheckRect(image, x + 21, y + 1, 1, 16, Cursor, context);
    }

    private void CheckFace(Image image, Rgb color)
    {
        CheckRect(image, FaceX, FaceY, 24, 20, color, "preview position and twice-size face scaling");
        CheckPixel(image, FaceX + 24, FaceY, Clear, "preview stops at the scaled width");
    }

    private static void CheckRear(Image image, Rgb baseColor, Rgb stripe)
    {
        // For yaw 50 and focal 180, source x=18 and x=36 project to x=189.3 and x=197.5.
        CheckPixel(image, 188, 114, baseColor, "rear portrait before its projected stripe");
        CheckPixel(image, 190, 114, stripe, "rear portrait UV is perspective-correct");
        CheckPixel(image, 198, 114, baseColor, "rear portrait after its projected stripe");
        CheckPixel(image, 182, 114, Clear, "rear portrait clips at the authored left boundary");
        CheckPixel(image, 190, 130, Clear, "rear portrait clips at the authored bottom boundary");
        CheckPixel(image, 211, 114, Clear, "rear portrait ends at the projected right edge");
    }

    private async Task CheckFaceDuration(Rgb color, int ticks)
    {
        for (int tick = 0; tick < ticks; tick++)
        {
            using var frame = GetViewport().GetTexture().GetImage();
            CheckPixel(frame, FaceX, FaceY, color, $"Rider AIR frame {tick + 1} of {ticks}");
            await NextFrame();
        }
    }

    private void CheckName(Image image, string name)
    {
        // Left-aligned baseline (208,163) minus the 6px font height plus one.
        for (int letter = 0; letter < name.Length; letter++)
        {
            var rows = glyphs[name[letter].ToString()];
            for (int y = 0; y < rows.Length; y++)
            for (int x = 0; x < rows[y].Length; x++)
                CheckPixel(image, 208 + 8 * letter + x, 158 + y, rows[y][x] == '#' ? NameInk : Clear,
                           $"selected names use authored bitmap glyphs ({name})");
        }
    }

    private void VerifyPalette()
    {
        string path = Path.Combine(content, "chars/hit-confirm/robot.sff");
        var sprites = IndexedSpriteArchive.Decode(File.ReadAllBytes(path), path);
        var idle = sprites.Find(0, 0) ?? throw new InvalidDataException("Missing authored idle sprite.");
        // The fixture spawns P1 on the left. The renderer may reorder the sprite nodes.
        using var actual = Fighters().MinBy(sprite => sprite.Position.X)!.Texture.GetImage();
        byte[] expected = sprites.Rgba(idle, 1);
        if (expected.SequenceEqual(sprites.Rgba(idle, 2)))
            throw new InvalidDataException("The authored idle sprite must distinguish the two palettes.");
        if (!actual.GetData().SequenceEqual(expected))
            throw new InvalidDataException("The custom B → palette 1 mapping did not reach the first fighter's sprite.");
    }

    private Sprite2D[] Fighters() => FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
        .Where(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null).ToArray();

    private string? FocusText() => (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text;

    private void CheckSelectionFocus(string expected)
    {
        if (GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() is not Button button || button.Text != expected || button.SelfModulate.A != 0)
            throw new InvalidOperationException($"Expected authored selection focus '{expected}', got '{FocusText()}'.");
    }

    private bool VisibleVersus() => FindChildren("ArcadeVersus", "Control", true, false).OfType<Control>()
        .Any(control => control.IsVisibleInTree());

    private SignalAwaiter NextFrame() => headless
        ? ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame)
        : ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private async Task WaitFor(Func<bool> ready, string step)
    {
        for (int tick = 0; tick < 120; tick++)
        {
            await NextFrame();
            if (ready()) return;
        }
        throw new InvalidOperationException($"Timed out at {step} with focus '{FocusText()}'.");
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

    private static void CheckRect(Image image, int left, int top, int width, int height, Rgb color, string context)
    {
        for (int y = top; y < top + height; y++)
        for (int x = left; x < left + width; x++)
            CheckPixel(image, x, y, color, context);
    }

    private static void CheckPixel(Image image, int x, int y, Rgb expected, string context)
    {
        var actual = Pixel(image, x, y);
        if (!HasColor(actual, expected))
            throw new InvalidOperationException($"{context} at {x},{y}: expected {expected}, got ({actual.R8},{actual.G8},{actual.B8}).");
    }

    private static Color Pixel(Image image, int x, int y) =>
        image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);

    private static bool HasColor(Image image, int x, int y, Rgb expected) => HasColor(Pixel(image, x, y), expected);

    private static bool HasColor(Color actual, Rgb expected) =>
        Math.Abs(actual.R8 - expected.Red) <= 1 && Math.Abs(actual.G8 - expected.Green) <= 1
        && Math.Abs(actual.B8 - expected.Blue) <= 1;
}
