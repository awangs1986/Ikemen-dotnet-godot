// Ikemen GO v1.0.0 fightscreen.go: loadFightScreen, readLifeBar, readGuardBar and readStunBar.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;

namespace Ikemen.Core;

/// <summary>An authored horizontal or vertical life-bar range with inclusive endpoints.</summary>
public readonly record struct FightLifeBarRange(int Start, int End)
{
    public bool IsActive => Start != 0 || End != 0;
}

public sealed record FightLifeBarArt(ScreenpackSpriteStyle Sprite, int Layer, ScreenpackMenuWindow? Window)
{
    public float XShear { get; init; }
    public float ShearAxisScale { get; init; } = 1;
    internal CharacterPalFxDefinition? Palette { get; init; }

    /// <summary>The blend inversion mode used while the layout's palette effect is active.</summary>
    public int PaletteBlendInversion => Palette is { Invert: true, InvertBlend: <= -2 } ? 3 : Palette?.InvertBlend ?? 0;

    /// <summary>Samples this layout's palette effect, with tick zero at its first step.</summary>
    public FighterPaletteEffect? PaletteAt(long tick) => SamplePalette(Palette, tick);

    internal static FighterPaletteEffect? SamplePalette(CharacterPalFxDefinition? palette, long tick) =>
        palette is { } effect && tick >= 0 && (effect.Time < 0 || tick < effect.Time) ? effect.Sample(tick) : null;
}
public sealed record FightLifeBarFront(int Threshold, FightLifeBarArt? Art);

/// <summary>Fight DEF timing for the life bar's mid layer after damage.</summary>
public sealed record FightLifeBarTrail(bool FreezeDuringHit = true, int Delay = 30, float Multiplier = 1, float Steps = 8);

public sealed record FightLifeBarLayout(Vector2 Position, FightLifeBarRange Horizontal, FightLifeBarRange Vertical,
    bool ScaleFill, IReadOnlyList<FightLifeBarArt> Background, IReadOnlyList<FightLifeBarFront> Front,
    FightLifeBarArt? Top)
{
    public bool InvertFill { get; init; }
    public FightLifeBarArt? Mid { get; init; }
    public FightLifeBarTrail Trail { get; init; } = new();
    public FightLifeBarArt? Warning { get; init; }
    public FightLifeBarRange WarningRange { get; init; }

    public bool HasArt => Background.Count > 0 || Front.Any(front => front.Art is not null)
        || Top is not null || Mid is not null || Warning is not null;

    public FightLifeBarFront SelectFront(float fraction) => Front.First(front => fraction >= front.Threshold / 100f);
}

public sealed record FightPointBars(FightLifeBarLayout Player1, FightLifeBarLayout Player2)
{
    public IReadOnlyList<(int Slot, FightLifeBarLayout Layout)> Players { get; init; } =
        Array.AsReadOnly(new[] { (1, Player1), (2, Player2) });
}

/// <summary>Life, guard and stun bars from the selected fight screen.</summary>
public sealed record FightScreenLifeBars(Vector2 LocalSize, IndexedSpriteArchive Sprites, AirActionTable Actions,
    FightLifeBarLayout Player1, FightLifeBarLayout Player2)
{
    public FightPointBars? Guard { get; init; }
    public FightPointBars? Stun { get; init; }
    public IReadOnlyList<(int Slot, FightLifeBarLayout Layout)> Players { get; init; } =
        Array.AsReadOnly(new[] { (1, Player1), (2, Player2) });
    public bool HasLifeBarArtwork => Players.Any(player => player.Layout.HasArt);

    public static FightScreenLifeBars? Load(DesktopStartupPlan startup, MatchDefinition match) =>
        Load(new FightScreenContent(startup, match));

    public static FightScreenLifeBars? Load(FightScreenContent content)
    {
        if (!content.HasSpriteReference) return null;
        var actions = content.Actions;
        var life = Layouts("lifebar", points: false);
        var guard = PointBars("guardbar");
        var stun = PointBars("stunbar");
        if (!life.Any(player => player.Layout.HasArt) && guard is null && stun is null) return null;
        if (content.Sprites is not { } sprites) return null;
        return new(content.LocalSize, sprites, actions, Find(life, 1), Find(life, 2))
        {
            Guard = guard, Stun = stun, Players = Array.AsReadOnly(life),
        };

        (int Slot, FightLifeBarLayout Layout)[] Layouts(string name, bool points) =>
            content.HudSlots(name).Select(slot => (slot,
                ReadBar(content.TeamPlayerSection(name, slot), $"p{slot}.", actions, points))).ToArray();

        FightPointBars? PointBars(string name)
        {
            var points = Layouts(name, points: true);
            return points.Any(player => player.Layout.HasArt)
                ? new(Find(points, 1), Find(points, 2)) { Players = Array.AsReadOnly(points) } : null;
        }

        static FightLifeBarLayout Find((int Slot, FightLifeBarLayout Layout)[] layouts, int slot) =>
            layouts.First(player => player.Slot == slot).Layout;
    }

    private static FightLifeBarLayout ReadBar(CharacterSection? section, string player, AirActionTable actions, bool points)
    {
        var background = new[] { Art("bg0"), Art("bg1"), Art("bg2") }.OfType<FightLifeBarArt>().ToArray();
        string frontPrefix = player + "front";
        var numbered = ((IEnumerable<string>?)section?.Values.Keys ?? []).Where(key => key.StartsWith(frontPrefix, StringComparison.Ordinal))
            .Select(key => key[frontPrefix.Length..].Split('.', 2)[0])
            .Select(suffix => int.TryParse(suffix, NumberStyles.None, CultureInfo.InvariantCulture, out int threshold)
                ? threshold : -1)
            .Where(threshold => threshold >= 0).Distinct().OrderDescending().ToArray();
        var front = numbered.Select(threshold => new FightLifeBarFront(threshold,
            Art("front" + threshold.ToString(CultureInfo.InvariantCulture)))).ToList();
        if (numbered.Length == 0 || numbered[^1] != 0) front.Add(new(0, Art("front")));
        return new(IntegerVector(section?.Get(player + "pos"), Vector2.Zero), Range("range.x"), Range("range.y"),
            Flag("scalefill"), background, front.AsReadOnly(), Art("top"))
        {
            InvertFill = points && Flag("invertfill"),
            Mid = Art("mid"),
            Trail = new(Integer(Parts(section?.Get("mid.freeze")), 0, 1) != 0,
                Integer(Parts(section?.Get("mid.delay")), 0, 30),
                Number(Parts(section?.Get("mid.mult")), 0, 1),
                Math.Max(1, Number(Parts(section?.Get("mid.steps")), 0, 8))),
            Warning = points ? Art("warn") : null,
            WarningRange = Range("warn.range")
        };

        bool Flag(string key) => section?.Get(player + key)?.Text.ToLowerInvariant() is "1" or "t" or "true";

        FightLifeBarRange Range(string key)
        {
            var values = Parts(section?.Get(player + key));
            return new(Integer(values, 0, 0), Integer(values, 1, 0));
        }

        FightLifeBarArt? Art(string key)
        {
            string prefix = player + key + ".";
            var art = ReadArt(section, prefix, actions);
            if (art is null || !points && key != "mid") return art;
            return art with { XShear = points ? 0 : art.XShear, Palette = ReadPalette(section, prefix + "palfx.") };
        }
    }

    internal static CharacterPalFxDefinition? ReadPalette(CharacterSection? section, string prefix)
    {
        if (section is null || !section.Values.Keys.Any(key => key.StartsWith(prefix, StringComparison.Ordinal) &&
            key.AsSpan(prefix.Length) is "time" or "color" or "hue" or "add" or "mul" or "sinadd" or "sinmul" or
                "sincolor" or "sinhue" or "invertall" or "invertblend")) return null;
        return new(Integer(Read("time"), 0, -1), Number(Read("color"), 0, 256) / 256, Number(Read("hue"), 0, 0) / 512,
            Rgb(Read("add"), 0), Rgb(Read("mul"), 256), RgbWave(Read("sinadd")), RgbWave(Read("sinmul")),
            ScalarWave(Read("sincolor")), ScalarWave(Read("sinhue")), Integer(Read("invertall"), 0, 0) != 0)
        {
            InvertBlend = Integer(Read("invertblend"), 0, 0),
        };

        string[] Read(string key) => Parts(section.Get(prefix + key));
        static PaletteEffectRgb Rgb(string[] fields, int fallback) =>
            new(Integer(fields, 0, fallback), Integer(fields, 1, fallback), Integer(fields, 2, fallback));
        static PaletteEffectRgbWave RgbWave(string[] fields) => new(Rgb(fields, 0), Integer(fields, 3, 0));
        static PaletteEffectScalarWave ScalarWave(string[] fields) => new(Integer(fields, 0, 0), Integer(fields, 1, 0));
    }

    internal static FightLifeBarArt? ReadArt(CharacterSection? section, string prefix, AirActionTable actions,
        int defaultLayer = 0, (int Group, int Number)? spriteOverride = null)
    {
        string[] sprite = Parts(section?.Get(prefix + "spr"));
        var (group, number) = spriteOverride ?? (Integer(sprite, 0, -1), Integer(sprite, 1, 0));
        int animation = spriteOverride.HasValue ? -1 : Integer(Parts(section?.Get(prefix + "anim")), 0, -1);
        bool animated = animation >= 0 && actions.Find(animation) is not null;
        if (!animated && (group < 0 || number < 0)) return null;

        int facing = Integer(Parts(section?.Get(prefix + "facing")), 0, 1) < 0 ? -1 : 1;
        int verticalFacing = Integer(Parts(section?.Get(prefix + "vfacing")), 0, 1) < 0 ? -1 : 1;
        var offset = Vector(section?.Get(prefix + "offset"), Vector2.Zero);
        // Layout.DrawAnim applies the original flip alignment before the sprite axis.
        offset += new Vector2(facing < 0 ? 1 : 0, verticalFacing < 0 ? 1 : 0);
        var authoredScale = Vector(section?.Get(prefix + "scale"), Vector2.One);
        var scale = authoredScale * new Vector2(1, verticalFacing);
        string[] window = Parts(section?.Get(prefix + "window"));
        ScreenpackMenuWindow? clip = null;
        if (window.Length == 4)
        {
            int x1 = Integer(window, 0, 0), y1 = Integer(window, 1, 0);
            int x2 = Integer(window, 2, 0), y2 = Integer(window, 3, 0);
            clip = new(Math.Min(x1, x2), Math.Min(y1, y2), Math.Max(x1, x2), Math.Max(y1, y2));
        }
        int layer = Math.Clamp(Integer(Parts(section?.Get(prefix + "layerno")), 0, defaultLayer), -4095, 2);
        return new(new(animated ? animation : -1, group, number, offset, scale, facing, Mask: true), layer, clip)
        {
            XShear = Number(Parts(section?.Get(prefix + "xshear")), 0, 0),
            ShearAxisScale = authoredScale.Y
        };
    }

    private static string[] Parts(IniValue? field) => field?.Text.Split(',', StringSplitOptions.TrimEntries) ?? [];

    private static int Integer(string[] fields, int index, int fallback) =>
        index < fields.Length && fields[index].Length != 0 ? CharacterIni.ReadInteger(fields[index]) : fallback;

    internal static Vector2 IntegerVector(IniValue? field, Vector2 fallback)
    {
        var values = Parts(field);
        return new(Integer(values, 0, (int)fallback.X), Integer(values, 1, (int)fallback.Y));
    }

    private static Vector2 Vector(IniValue? field, Vector2 fallback)
    {
        string[] fields = Parts(field);
        return new(Number(fields, 0, fallback.X), Number(fields, 1, fallback.Y));
    }

    private static float Number(string[] fields, int index, float fallback) =>
        index < fields.Length && float.TryParse(fields[index], NumberStyles.Float, CultureInfo.InvariantCulture,
            out float result) && float.IsFinite(result) ? result : fallback;
}
