// Ikemen GO v1.0.0 fightscreen.go: readFightScreenCombo and FightScreenCombo.draw.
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

namespace Ikemen.Core;

public sealed record FightComboText(int Threshold, ScreenpackTextStyle Style, string Template)
{
    internal FightTextPalette Palette { get; init; } = new(new(256, 256, 256), default, 0);
    public ScreenpackTextStyle StyleAt(int age) => Palette.StyleAt(Style, age);

    public string Format(FightComboFrame frame, int places, string separator)
    {
        var invariant = CultureInfo.InvariantCulture;
        string text = ReplaceFirst(Template, "%i", frame.Hits.ToString(invariant));
        text = ReplaceFirst(text, "%d", frame.Damage.ToString(invariant));
        if (!text.Contains("%p", StringComparison.Ordinal)) return text;
        double scale = Math.Pow(10, places);
        double truncated = Math.Floor(frame.Percentage * scale) / scale;
        string percent = truncated.ToString($"F{places}", invariant).Replace(".", separator, StringComparison.Ordinal);
        return ReplaceFirst(text, "%p", percent);
    }

    private static string ReplaceFirst(string text, string token, string value)
    {
        int index = text.IndexOf(token, StringComparison.Ordinal);
        return index < 0 ? text : string.Concat(text.AsSpan(0, index), value, text.AsSpan(index + token.Length));
    }
}

public sealed record FightComboLayout(Vector2 Position, bool Slides, bool AutoAlign, int DecimalPlaces, string Separator,
    IReadOnlyList<FightComboText> Counters, IReadOnlyList<FightComboText> Captions,
    FightLifeBarArt? Background, FightLifeBarArt? Top);

/// <summary>Authored counter, caption and art for the attacking sides of the fight screen.</summary>
public sealed record FightScreenCombos(Vector2 LocalSize, FightComboLayout First, FightComboLayout Second,
    IndexedSpriteArchive? Sprites, AirActionTable Actions, bool FilterTrueColor)
{
    public static FightScreenCombos? Load(FightScreenContent content)
    {
        var section = content.Section("combo");
        var info = content.Section("info");
        if (section is null) return null;
        var first = ReadLayout(1);
        var second = ReadLayout(2);
        var sprites = first.Background is not null || first.Top is not null ||
            second.Background is not null || second.Top is not null ? content.Sprites : null;
        return new(content.LocalSize, first, second, sprites, content.Actions,
            content.Startup.Configuration.FilterTrueColorSprites);

        FightComboLayout ReadLayout(int side)
        {
            var fields = ForSide(section, info, side);
            int defaultAlignment = fields.Prefix.Length == 0 ? side == 1 ? 1 : -1 : 0;
            return new(fields.Position(content.LocalSize.X), fields.Start(content.LocalSize.X) <= 0,
                !fields.Values.Contains(fields.Prefix + "autoalign") || fields.Values.Flag(fields.Prefix + "autoalign"),
                Math.Clamp(fields.Values.Integer("format.decimal.places", 0), 0, 15),
                CharacterIni.Unquote(fields.Values.Value("format.decimal.separator") ?? "", false),
                ReadTexts("counter", "%i"), ReadTexts("text", ""),
                FightScreenLifeBars.ReadArt(fields.Section, fields.Prefix + "bg0.", content.Actions, 2),
                FightScreenLifeBars.ReadArt(fields.Section, fields.Prefix + "top.", content.Actions, 2));

            IReadOnlyList<FightComboText> ReadTexts(string name, string fallback)
            {
                string start = fields.Prefix + name;
                var thresholds = new HashSet<int> { 0 };
                foreach (string key in fields.Values.Keys)
                {
                    if (!key.StartsWith(start, StringComparison.Ordinal)) continue;
                    int dot = key.IndexOf('.', fields.Prefix.Length);
                    if (dot > start.Length && int.TryParse(key.AsSpan(start.Length, dot - start.Length),
                        NumberStyles.None, CultureInfo.InvariantCulture, out int threshold))
                        thresholds.Add(threshold);
                }
                return Array.AsReadOnly(thresholds.OrderByDescending(value => value).Select(threshold =>
                {
                    string prefix = threshold == 0 ? start : start + threshold.ToString(CultureInfo.InvariantCulture);
                    var style = content.ReadText(fields.Values, prefix, 2);
                    if (fields.Values.Parts(prefix + ".font").Length < 3)
                        style = style with { Font = style.Font with { Alignment = defaultAlignment } };
                    string template = CharacterIni.Unquote(fields.Values.Value(prefix + ".text") ?? fallback, false);
                    return new FightComboText(threshold, style, template) { Palette = FightTextPalette.Read(fields.Values, prefix) };
                }).ToArray());
            }
        }
    }

    internal static FightComboMotion ReadMotion(CharacterSection section, CharacterSection? info, Vector2 local, int side)
    {
        var fields = ForSide(section, info, side);
        var values = fields.Values;
        string prefix = fields.Prefix;
        float fontScale = FightScreenContent.Fields(info).Flag("doubleres") ? .5f : 1;
        return new(fields.Start(local.X), Math.Max(1, ReadFloat("showspeed", 8)),
            fontScale * ReadFloat("hidespeed", 4) * local.X / 320, values.Integer(prefix + "displaytime", 90),
            ReadShake("counter", legacy: true), ReadShake("text", legacy: false));

        ComboShake ReadShake(string name, bool legacy)
        {
            string key = name + ".shake";
            bool old = legacy && values.Flag(prefix + key);
            int time = legacy ? values.Integer(prefix + name + ".time", old ? 8 : 0) : 0;
            float scale = legacy && values.Contains(prefix + name + ".mult")
                ? 1 + time * ReadFloat(name + ".mult", 0) : old ? 1.35f : 1;
            float frequency = ReadFloat(key + ".freq", 60);
            float phase = values.Contains(prefix + key + ".freq") ? frequency >= 90 ? 90 : 0 : old ? 90 : 0;
            return new(values.Integer(prefix + key + ".time", time), frequency, ReadFloat(key + ".phase", phase),
                ReadFloat(key + ".ampl", 0), Math.Max(float.Epsilon, ReadFloat(key + ".scale", scale)),
                ReadFloat(key + ".dir", 0), ReadFloat(key + ".diradd", 0), ReadFloat(key + ".decay", 1));
        }

        float ReadFloat(string key, float fallback) => values.Vector(prefix + key, new(fallback, 0)).X;
    }

    private static SideFields ForSide(CharacterSection section, CharacterSection? info, int side)
    {
        string team = $"team{side}";
        // loadFightScreen's Combo syntax only switches on the major/minor pair;
        // a patch-only value still uses the legacy per-side position test.
        var (major, minor, _) = CharacterIni.ReadIkemenVersion(info?.Get("ikemenversion")?.Text);
        bool versioned = major != 0 || minor != 0;
        string prefix = versioned || section.Get(team + ".pos") is not null ? team + "." : "";
        var resolved = versioned ? FightScreenContent.ResolvePrefixedSection(section, team, "team*")! : section;
        return new(resolved, FightScreenContent.Fields(resolved), prefix, side);
    }

    private readonly record struct SideFields(CharacterSection Section, ScreenpackMenuStyle.Settings Values, string Prefix, int Side)
    {
        internal Vector2 Position(float localWidth)
        {
            var position = Values.IntegerVector(Prefix + "pos", Vector2.Zero);
            return Side == 2 && Prefix.Length == 0 ? position with { X = localWidth - position.X } : position;
        }

        internal float Start(float localWidth)
        {
            float start = Values.Vector(Prefix + "start.x", Vector2.Zero).X;
            if (Side != 2 || Prefix.Length == 0) return start;
            return localWidth < start ? localWidth - start : Math.Min(Position(localWidth).X - start, 0);
        }
    }
}
