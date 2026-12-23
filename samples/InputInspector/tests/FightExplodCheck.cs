using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;

/// <summary>Checks the published Explod frames and the sprite drawn in the actual desktop match.</summary>
public partial class FightExplodCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            string game = args[1];
            bool shadows = args.Contains("--shadow-check");
            bool ownPalette = args.Contains("--own-palette-check");
            VerifyEffects(game, shadows);
            for (int wait = 0; wait < 120; wait++)
            {
                await DrawFrame();
                if (FindChildren("*", "Sprite2D", true, false).OfType<Sprite2D>()
                        .Count(sprite => sprite.IsVisibleInTree() && sprite.Texture is not null) < 2) continue;
                var first = Color8(196, 70, 211);
                var second = Color8(57, 198, 177);
                using var firstImage = GetViewport().GetTexture().GetImage();
                if (!SameColor(firstImage.GetPixel(35 * firstImage.GetWidth() / 320,
                    133 * firstImage.GetHeight() / 240), first)) continue;
                AssertPixel(game, 0, first);
                AssertRotatedSprite(rotated: false);
                AssertInterpolatedSprite(0);
                if (shadows) AssertShadowPixels();
                if (ownPalette) AssertPalettePixels(0);
                await DrawFrame();
                AssertPixel(game, 1, second);
                AssertRotatedSprite(rotated: true);
                AssertInterpolatedSprite(1);
                if (ownPalette) AssertPalettePixels(1);
                await DrawFrame();
                var expired = CapturePixel(game, 2);
                if (SameColor(expired, first) || SameColor(expired, second))
                    throw new InvalidDataException("The expired FightFX sprite is still on screen.");
                AssertInterpolatedSprite(2);
                if (ownPalette) AssertPalettePixels(2);
                if (ownPalette) GD.Print("PASS shared Explod updates its remap and one-frame PalFX, ownpal keeps its initial colors");
                GD.Print("PASS Explod ownership, timing, removal and rendered FightFX");
                GetTree().Quit();
                return;
            }
            throw new InvalidDataException("Expected two visible fighters.");
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }
    }

    private static void VerifyEffects(string game, bool shadows)
    {
        const string fighter = "chars/hit-confirm/robot.def";
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").Start(783);
        var observed = new List<object>();
        for (int tick = 0; tick < 6; tick++)
        {
            var frame = match.Step(new(tick, InputBits.None, InputBits.None));
            var characters = frame.Explods.Where(effect => effect.Id == 72).OrderBy(effect => effect.OwnerSlot).ToArray();
            Equal(tick < 4 ? 2 : 0, characters.Length, $"frame {tick}: expected {(tick < 4 ? 2 : 0)} character effects");
            if (tick < 4)
            {
                int x = -34 + 2 * tick;
                int[] y = [-22, -23, -23, -22];
                for (int slot = 1; slot <= 2; slot++)
                {
                    var effect = characters[slot - 1];
                    int facing = slot == 1 ? 1 : -1;
                    Equal((slot, tick, facing, tick / 2, new CombatVector(x * facing, y[tick], 0)),
                        (effect.OwnerSlot, effect.Age, effect.Facing, effect.Presented.ElementIndex, effect.Position),
                        $"frame {tick}, slot {slot}: incorrect character Explod sample");
                }
            }

            var shared = frame.Explods.SingleOrDefault(effect => effect.Id == 73);
            Equal(tick < 2, shared is not null, $"frame {tick}: FightFX visibility");
            if (shared is not null)
                Equal((true, true, 1, 901, tick, new CombatVector(32, 130, 0)),
                    (shared.FightEffects, shared.InScreenSpace, shared.OwnerSlot, shared.Action,
                        shared.Presented.ElementIndex, shared.Position), $"frame {tick}: incorrect FightFX sample");
            var rotating = frame.Explods.SingleOrDefault(effect => effect.Id == 74);
            Equal(tick < 2, rotating is not null, $"frame {tick}: named FightFX visibility");
            if (rotating is not null)
                Equal(("go", tick == 0 ? 1.5f : 3f, 1.5f), (rotating.EffectLibrary, rotating.Scale.X, rotating.Scale.Y),
                    $"frame {tick}: named FightFX scale and source");

            var persistentOwners = frame.Explods.Where(effect => effect.Id == 77)
                .Select(effect => effect.OwnerSlot).ToArray();
            int[] expectedOwners = tick < 2 ? [1, 2] : tick == 2 ? [2] : [];
            if (!persistentOwners.SequenceEqual(expectedOwners))
                throw new InvalidDataException($"frame {tick}: RemoveExplod changed another owner's effects.");
            if (shadows)
            {
                var casts = frame.Explods.Where(effect => effect.Id is >= 80 and <= 82).OrderBy(effect => effect.Id).ToArray();
                Equal(tick < 4 ? 3 : 0, casts.Length, "authored shadow lifetime");
                if (tick < 4)
                {
                    Equal((unchecked((int)0xffff0000), 1), (casts[0].ShadowColor, casts[0].Priority), "stage-colored shadow");
                    Equal(0x201008, casts[1].ShadowColor, "explicit shadow color");
                    Equal(0, casts[2].ShadowColor, "disabled shadow");
                    Equal((0, 63), match.Stage.Shadow.Paint(casts[0].ShadowColor, 255, -60), "height-faded default paint");
                    Equal((0x0f0703, 128), match.Stage.Shadow.Paint(casts[1].ShadowColor, 255, -60), "height-faded RGB channels");
                }
            }

            observed.Add(new
            {
                frame = tick, tick = frame.Tick,
                explods = frame.Explods.Select(effect => new
                {
                    slot = effect.OwnerSlot, id = effect.Id, anim = effect.Action, spark = effect.FightEffects ? "f" : "",
                    age = effect.Age, draw_element = effect.Presented.ElementIndex, facing = effect.Facing,
                    position = new[]
                    {
                        // The upstream observer records screen-space X from the centered sprite-list origin.
                        effect.Position.X - (effect.InScreenSpace ? effect.ScreenWidth / 2 : 0),
                        effect.Position.Y, effect.Position.Z
                    }
                })
            });
        }
        File.WriteAllText(Path.Combine(game, "explod-trace.json"), JsonSerializer.Serialize(observed));

        static void Equal<T>(T expected, T got, string diagnostic) where T : notnull
        {
            if (!expected.Equals(got)) throw new InvalidDataException($"{diagnostic}, got {got} (expected {expected}).");
        }
    }

    private SignalAwaiter DrawFrame() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private void AssertRotatedSprite(bool rotated)
    {
        using var image = GetViewport().GetTexture().GetImage();
        var paint = Color8(147, 235, 92);
        bool original = SameColor(Read(61, 137), paint);
        bool updated = SameColor(Read(56, 112), paint);
        if (original == rotated || updated != rotated)
            throw new InvalidDataException($"ModifyExplod rotation/scale at rotated={rotated}: initial pixel {Read(61, 137)}, new pixel {Read(56, 112)}.");

        Color Read(int x, int y) => image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);
    }

    private void AssertShadowPixels()
    {
        using var image = GetViewport().GetTexture().GetImage();
        // The fixture projects y=-60 to y=240 at the stage's y=210 origin.
        // Its twelve-pixel mask extends six pixels back from that point.
        const int shadowRow = 238;
        Expect(135, shadowRow, Color8(26, 38, 42), "default faded shadow");
        Expect(143, shadowRow, Color8(35, 51, 56), "transparent mask");
        Expect(179, shadowRow, Color8(10, 22, 26), "explicit color subtraction");
        Expect(200, shadowRow, Color8(35, 51, 56), "disabled shadow");
        GD.Print("PASS rendered default and explicit Explod shadow masks");

        void Expect(int x, int y, Color expected, string label)
        {
            var actual = image.GetPixel(x * image.GetWidth() / 320, y * image.GetHeight() / 240);
            if (!SameColor(actual, expected))
                throw new InvalidDataException($"{label} at {x},{y}: expected {expected}, got {actual}.");
        }
    }

    private void AssertInterpolatedSprite(int tick)
    {
        (int x, Color expected) = tick switch
        {
            0 => (98, Color8(208, 160, 100)),
            1 => (110, Color8(156, 120, 75)),
            _ => (130, Color8(104, 80, 50)),
        };
        using var image = GetViewport().GetTexture().GetImage();
        var actual = image.GetPixel(x * image.GetWidth() / 320, 108 * image.GetHeight() / 240);
        if (!SameColor(actual, expected))
            throw new InvalidDataException($"AIR effect frame {tick} at {x},108: expected {expected}, got {actual}.");
    }

    private void AssertPixel(string game, int tick, Color expected)
    {
        var actual = CapturePixel(game, tick);
        if (!SameColor(actual, expected))
            throw new InvalidDataException($"FightFX frame {tick} at 35,133: expected {expected}, got {actual}.");
    }

    private void AssertPalettePixels(int frame)
    {
        using var image = GetViewport().GetTexture().GetImage();
        var original = Color8(180, 70, 110);
        var shared = frame switch { 1 => Color8(64, 126, 200), 2 => Color8(24, 126, 200), _ => original };
        Expect(223, shared);
        Expect(251, original);

        void Expect(int x, Color expected)
        {
            var actual = image.GetPixel(x * image.GetWidth() / 320, 98 * image.GetHeight() / 240);
            if (!SameColor(actual, expected))
                throw new InvalidDataException($"Explod palette at frame {frame}, x={x}: expected {expected}, got {actual}.");
        }
    }

    private Color CapturePixel(string game, int tick)
    {
        using var image = GetViewport().GetTexture().GetImage();
        var error = image.SavePng(Path.Combine(game, $"explod-{tick}.png"));
        if (error != Error.Ok) throw new IOException($"Unable to save Explod frame {tick}: {error}.");
        return image.GetPixel(35 * image.GetWidth() / 320, 133 * image.GetHeight() / 240);
    }

    private static Color Color8(int r, int g, int b) => new(r / 255f, g / 255f, b / 255f);

    private static bool SameColor(Color a, Color b) =>
        Math.Abs(a.R8 - b.R8) <= 1 && Math.Abs(a.G8 - b.G8) <= 1 && Math.Abs(a.B8 - b.B8) <= 1;
}
