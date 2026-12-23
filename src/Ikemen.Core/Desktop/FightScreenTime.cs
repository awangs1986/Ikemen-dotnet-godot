// Ikemen GO v1.0.0 fightscreen.go: readFightScreenTime and FightScreenTime.draw.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;
using Ikemen.Core.Sprites;
using Ikemen.Core.States;

namespace Ikemen.Core;

public sealed record FightScreenTimeCounter(int Threshold, ScreenpackTextStyle Text, PaletteEffectRgb Multiply,
    PaletteEffectRgb Sine, int Period)
{
    internal CharacterPalFxDefinition? Palette { get; init; }

    public ScreenpackTextStyle StyleAt(long tick) => new FightTextPalette(Multiply, Sine, Period).StyleAt(Text, tick);

    /// <summary>Samples this counter's TrueType palette while preserving the authored font paint.</summary>
    public (ScreenpackTextStyle Style, FighterPaletteEffect? Effect) TrueTypeStyleAt(long tick) => Palette is { } palette
        ? (Text, FightLifeBarArt.SamplePalette(palette, tick)) : (tick < 0 ? Text : StyleAt(tick), null);

    /// <summary>Samples this counter's bitmap glyph palette. Tick zero is its first step.</summary>
    public (ScreenpackTextStyle Style, FighterPaletteEffect? Effect) BitmapStyleAt(long tick)
    {
        if (Palette is not { } definition) return (tick < 0 ? Text : StyleAt(tick), null);
        if (definition.Time == 0) return (Text, null);
        var effect = FightLifeBarArt.SamplePalette(definition, tick);
        var font = Text.Font;
        if (font is { Red: 255, Green: 255, Blue: 255 }) return (Text, effect);

        // Bitmap font paint stacks into the integer PalFX multiplier. Once it expires,
        // colored fonts keep the last add, hue and inversion with a neutral saturation.
        var sample = effect switch
        {
            { } active => active with { Multiply = ApplyPaint(active.Multiply) },
            null when tick < 0 => default,
            _ => definition.Sample(definition.Time - 1) with
            {
                Color = 1,
                Multiply = ApplyPaint(new(256, 256, 256)),
            },
        };
        return (Text with { Font = font with { Red = 255, Green = 255, Blue = 255 } }, sample);

        PaletteEffectRgb ApplyPaint(PaletteEffectRgb multiplier) => new(
            (int)(multiplier.Red * (font.Red / 255f)),
            (int)(multiplier.Green * (font.Green / 255f)),
            (int)(multiplier.Blue * (font.Blue / 255f)));
    }
}

internal readonly record struct FightTextPalette(PaletteEffectRgb Multiply, PaletteEffectRgb Sine, int Period)
{
    internal static FightTextPalette Read(ScreenpackMenuStyle.Settings fields, string prefix)
    {
        string[] mul = fields.Parts(prefix + ".palfx.mul"), sin = fields.Parts(prefix + ".palfx.sinmul");
        return new(new(Value(mul, 0, 256), Value(mul, 1, 256), Value(mul, 2, 256)),
            new(Value(sin, 0, 0), Value(sin, 1, 0), Value(sin, 2, 0)), Value(sin, 3, 0));

        static int Value(string[] values, int index, int fallback) => index < values.Length
            && int.TryParse(values[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
    }

    internal ScreenpackTextStyle StyleAt(ScreenpackTextStyle text, long tick)
    {
        if (Multiply == new PaletteEffectRgb(256, 256, 256) && Period == 0) return text;
        double wave = CharacterPalFx.Wave(tick, Period);
        int Channel(int color, int multiplier, int amplitude) =>
            Math.Clamp((int)(color * (multiplier + (int)(wave * amplitude)) / 256f), 0, 255);
        var font = text.Font;
        return text with { Font = font with
        {
            Red = Channel(font.Red, Multiply.Red, Sine.Red),
            Green = Channel(font.Green, Multiply.Green, Sine.Green),
            Blue = Channel(font.Blue, Multiply.Blue, Sine.Blue)
        } };
    }
}

/// <summary>The artwork and time-dependent font layouts for [Time] in fight.def.</summary>
public sealed record FightScreenTime(Vector2 LocalSize, Vector2 Position, int FramesPerCount, bool LegacyTime,
    IReadOnlyList<FightScreenTimeCounter> Counters)
{
    public FightLifeBarArt? Background { get; init; }
    public FightLifeBarArt? Top { get; init; }
    public IndexedSpriteArchive? Sprites { get; init; }
    public AirActionTable? Actions { get; init; }
    public bool FilterTrueColor { get; init; }

    public int Remaining(int ticks) => ticks < 0 ? -1 : LegacyTime ? ticks / FramesPerCount
        : (int)(((long)ticks + FramesPerCount - 1) / FramesPerCount);

    public FightScreenTimeCounter Select(int remaining) =>
        Counters.First(counter => remaining < 0 || remaining >= counter.Threshold);

    public static FightScreenTime? Load(DesktopStartupPlan startup, MatchDefinition match) =>
        Load(new FightScreenContent(startup, match));

    public static FightScreenTime? Load(FightScreenContent content)
    {
        if (content.Section("time") is not { } section) return null;
        var time = FightScreenContent.Fields(section);
        var background = ReadArt("bg.");
        var top = ReadArt("top.");
        bool hasArtwork = background is not null || top is not null;
        if (!hasArtwork && !time.Contains("counter.font")) return null;
        var counters = new Dictionary<int, FightScreenTimeCounter> { [0] = ReadCounter(0, "counter") };
        foreach (string key in time.Keys)
        {
            const string prefix = "counter";
            if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
            int dot = key.IndexOf('.');
            if (dot <= prefix.Length || !int.TryParse(key.AsSpan(prefix.Length, dot - prefix.Length),
                NumberStyles.None, CultureInfo.InvariantCulture, out int threshold)) continue;
            string variant = prefix + threshold.ToString(CultureInfo.InvariantCulture);
            if (threshold == 0 || !counters.ContainsKey(threshold)) counters[threshold] = ReadCounter(threshold, variant);
        }
        return new(content.LocalSize, time.IntegerVector("pos", Vector2.Zero), content.Match.Timing.FramesPerCount,
            content.Startup.Configuration.GetFlag("Config", "LegacyTime"),
            Array.AsReadOnly(counters.Values.OrderByDescending(counter => counter.Threshold).ToArray()))
        {
            Background = background, Top = top,
            Sprites = hasArtwork ? content.Sprites : null,
            Actions = hasArtwork ? content.Actions : null,
            FilterTrueColor = content.Startup.Configuration.FilterTrueColorSprites,
        };

        FightLifeBarArt? ReadArt(string prefix)
        {
            if (!time.Contains(prefix + "spr") && !time.Contains(prefix + "anim")) return null;
            return FightScreenLifeBars.ReadArt(section, prefix, content.Actions) is { } art
                ? art with { Palette = FightScreenLifeBars.ReadPalette(section, prefix + "palfx.") }
                : null;
        }

        FightScreenTimeCounter ReadCounter(int threshold, string prefix)
        {
            var palette = FightScreenLifeBars.ReadPalette(section, prefix + ".palfx.");
            return new(threshold, content.ReadText(time, prefix), palette?.Multiply ?? new(256, 256, 256),
                palette?.SinMultiply.Amplitude ?? default, palette?.SinMultiply.Period ?? 0) { Palette = palette };
        }
    }
}
