// Ikemen GO v1.0.0 motif.go: DialogueInfoProperties, PlayerDialogueProperties and MotifDialogue.draw.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Linq;
using System.Numerics;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

public sealed record ScreenpackDialogueArt(ScreenpackSpriteStyle Sprite, Vector2 LocalSize, int Layer,
    ScreenpackMenuWindow? Window)
{
    public bool HasArt => Sprite.Animation >= 0 || (Sprite.Group >= 0 && Sprite.Number >= 0);
}

public sealed record ScreenpackDialogueSideStyle(ScreenpackTextStyle Name, ScreenpackTextStyle Text,
    ScreenpackDialogueArt Background, ScreenpackDialogueArt Active, ScreenpackDialogueArt Face,
    ScreenpackDialogueArt ActiveFace, Vector2 TextSpacing, string TextWrap);

/// <summary>The two drawing sides and their independently authored coordinates in a Screenpack dialogue.</summary>
public sealed record ScreenpackDialogueStyle(Vector2 LocalSize, ScreenpackDialogueSideStyle Player1,
    ScreenpackDialogueSideStyle Player2)
{
    private static readonly Vector2 DefaultSize = new(320, 240);
    private static readonly ScreenpackMenuFont DefaultFont = new(true, -1, "f-6x9.def", 0, 1, 255, 255, 255, 255, -1);

    public static ScreenpackDialogueStyle? Load(DesktopStartupPlan startup) => Load(startup.Motif, startup.Language);

    public static ScreenpackDialogueStyle? Load(DesktopConfiguration motif, string language = "en")
    {
        ArgumentNullException.ThrowIfNull(motif);
        var locale = language.Trim().ToLowerInvariant();
        if (locale.Length > 2) locale = locale[..2];
        var settings = new Fields(null, motif, "Dialogue Info", locale);
        if (!settings.Flag("enabled")) return null;

        var info = new Fields(null, motif, "Info", locale);
        var files = new Fields(null, motif, "Files", locale);
        var localSize = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", DefaultSize), DefaultSize);
        return new(localSize, Side("p1", face: 1, facing: 1), Side("p2", face: 0, facing: -1));

        ScreenpackDialogueSideStyle Side(string player, int face, int facing) => new(
            Text(player + ".name", Vector2.Zero), Text(player + ".text", new(20, 192)),
            Art(player + ".bg"), Art(player + ".active"), Art(player + ".face", 9000, face, facing),
            Art(player + ".face.active", 9000, 1), settings.Vector(player + ".text.textspacing", Vector2.Zero),
            settings.Value(player + ".text.textwrap") ?? "w");

        ScreenpackTextStyle Text(string prefix, Vector2 offset) => ScreenpackMenuStyle.ReadText(settings,
            files, prefix, CoordinateFallback(prefix), offset, DefaultFont, defaultLayer: 1);

        Vector2 CoordinateFallback(string prefix)
        {
            // Upstream fixLocalcoordOverrides applies the motif size to customized elements.
            var stem = prefix + ".";
            var coordinateKey = stem + "localcoord";
            bool authored = settings.Keys.Any(key => key.StartsWith(stem, StringComparison.OrdinalIgnoreCase)
                && !key.Equals(coordinateKey, StringComparison.OrdinalIgnoreCase)
                && !key.EndsWith(".key", StringComparison.OrdinalIgnoreCase)
                && !key.EndsWith(".snd", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(settings.Value(key)));
            return authored ? localSize : DefaultSize;
        }

        ScreenpackDialogueArt Art(string prefix, int group = -1, int number = 0, int facing = 1)
        {
            var sprite = settings.IntegerVector(prefix + ".spr", new(group, number));
            float Number(string suffix, float fallback = 0) => settings.Vector(prefix + suffix, new(fallback, 0)).X;
            var projection = settings.Value(prefix + ".projection")?.ToLowerInvariant() switch
            {
                "perspective" => ScreenpackProjection.Perspective,
                "perspective2" => ScreenpackProjection.Perspective2,
                _ => ScreenpackProjection.Orthographic,
            };
            var style = new ScreenpackSpriteStyle(settings.Integer(prefix + ".anim", -1), (int)sprite.X,
                (int)sprite.Y, settings.Vector(prefix + ".offset", Vector2.Zero),
                settings.Vector(prefix + ".scale", Vector2.One), settings.Integer(prefix + ".facing", facing))
            {
                Rotation = new(Number(".angle"), Number(".xangle"), Number(".yangle"), projection,
                    Number(".focallength", 2048))
            };
            var fallback = CoordinateFallback(prefix);
            var coordinates = ScreenpackMenuStyle.PositiveSize(settings.IntegerVector(prefix + ".localcoord", fallback), fallback);
            var window = settings.Window(prefix + ".window");
            if (window is { } bounds && (bounds.Right <= bounds.Left || bounds.Bottom <= bounds.Top)) window = null;
            return new(style, coordinates, settings.Integer(prefix + ".layerno", 1), window);
        }
    }
}
