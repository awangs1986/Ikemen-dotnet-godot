// Ikemen GO v1.0.0 fightscreen.go: FightScreenScore, FightScreenMatch, FightScreenAiLevel, FightScreenTimer, FightScreenWinCount and FightScreenMode.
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

public sealed record FightScreenReadout(Vector2 Position, ScreenpackTextStyle Style, FightLifeBarArt? Background,
    FightLifeBarArt? Top, Func<CombatFrame, string?> TextAt)
{
    public bool UseFightTextLayout { get; init; }
    public bool ShowWhenBarsHidden { get; init; }
}

/// <summary>The readout layouts enabled for the current fight mode.</summary>
public sealed record FightScreenReadouts(Vector2 LocalSize, IReadOnlyList<FightScreenReadout> Items,
    IndexedSpriteArchive? Sprites, AirActionTable Actions)
{
    public bool FilterTrueColor { get; init; }

    public static FightScreenReadouts? Load(FightScreenContent content)
    {
        var match = content.Match.Setup.ModeContext ?? MatchModeContext.Standalone;
        string mode = match.Name ?? "";
        var items = new List<FightScreenReadout>();
        AddSide("score", 1);
        AddSide("score", 2);
        if (content.Section("match") is { } authored)
        {
            var fields = FightScreenContent.Fields(authored);
            if (fields.Flag("enabled." + mode))
            {
                string template = ReadTemplate(fields, "");
                string value = ReplaceFirst(template, "%s", match.MatchNumber.ToString(CultureInfo.InvariantCulture));
                items.Add(Read(content, authored, fields, "", _ => value));
            }
        }
        if (content.Section("timer") is { } timer)
        {
            var fields = FightScreenContent.Fields(timer);
            if (fields.Flag("enabled." + mode))
            {
                string template = ReadTemplate(fields, "");
                items.Add(Read(content, timer, fields, "", frame => ScreenpackMatchResults.FormatTime(template, frame.TotalFightTimeTicks / 60d)));
            }
        }
        AddSide("ailevel", 1);
        AddSide("ailevel", 2);
        AddSide("wincount", 1);
        AddSide("wincount", 2);
        if (items.Count == 0) return null;
        return Create(content, items.AsReadOnly());

        void AddSide(string sectionName, int side)
        {
            string player = side == 1 ? "p1" : "p2", prefix = player + ".";
            if (content.PlayerSection(sectionName, player) is not { } section) return;
            var fields = FightScreenContent.Fields(section);
            if (!fields.Flag(prefix + "enabled." + mode)) return;
            string template = ReadTemplate(fields, prefix);
            if (sectionName == "wincount")
            {
                items.Add(Read(content, section, fields, prefix, frame =>
                    ReplaceFirst(template, "%s", frame.WinCounts.ForSide(side).ToString(CultureInfo.InvariantCulture)))
                    with { UseFightTextLayout = true });
                return;
            }
            var format = new NumberFormat(fields);
            if (sectionName == "score")
            {
                float minimum = fields.Vector("score.min", Vector2.Zero).X;
                float maximum = fields.Vector("score.max", Vector2.Zero).X;
                items.Add(Read(content, section, fields, prefix, frame =>
                {
                    float value = (side == 1 ? frame.Player1 : frame.Player2).ScoreTotal;
                    if (!float.IsFinite(value) || value == 0 && format.Pad == 0) return null;
                    value = value > maximum ? maximum : value < minimum ? minimum : value;
                    return ReplaceFirst(template, "%s", format.Display(value));
                }));
                return;
            }
            items.Add(Read(content, section, fields, prefix, frame =>
            {
                float level = (side == 1 ? frame.Player1 : frame.Player2).AiLevel;
                if (level <= 0) return null;
                string value = ReplaceFirst(template, "%s", format.Display(level, groupInteger: false));
                return ReplaceFirst(value, "%p", (level / 8 * 100).ToString("F0", CultureInfo.InvariantCulture));
            }));
        }
    }

    /// <summary>Loads the active mode's caption and art, which share the fight screen's visibility.</summary>
    public static FightScreenReadouts? LoadMode(FightScreenContent content)
    {
        if (content.Match.Setup.ModeContext?.Name is not { Length: > 0 } mode ||
            content.Section("mode") is not { } section) return null;
        string prefix = mode.ToLowerInvariant() + ".";
        if (!section.Values.Keys.Any(key => key.StartsWith(prefix, StringComparison.Ordinal))) return null;

        var fields = FightScreenContent.Fields(section);
        string text = ReadTemplate(fields, prefix);
        var item = Read(content, section, fields, prefix, _ => text) with
        {
            UseFightTextLayout = true,
            ShowWhenBarsHidden = true,
        };
        return Create(content, Array.AsReadOnly(new[] { item }));
    }

    private static FightScreenReadouts Create(FightScreenContent content, IReadOnlyList<FightScreenReadout> items)
    {
        var sprites = items.Any(item => item.Background is not null || item.Top is not null) ? content.Sprites : null;
        return new(content.LocalSize, items, sprites, content.Actions)
        {
            FilterTrueColor = content.Startup.Configuration.FilterTrueColorSprites,
        };
    }

    private static FightScreenReadout Read(FightScreenContent content, CharacterSection section,
        ScreenpackMenuStyle.Settings fields, string prefix, Func<CombatFrame, string?> text) =>
        new(fields.IntegerVector(prefix + "pos", Vector2.Zero), content.ReadText(fields, prefix + "text"),
            FightScreenLifeBars.ReadArt(section, prefix + "bg.", content.Actions),
            FightScreenLifeBars.ReadArt(section, prefix + "top.", content.Actions), text);

    private static string ReadTemplate(ScreenpackMenuStyle.Settings fields, string prefix) =>
        CharacterIni.Unquote(fields.Value(prefix + "text.text") ?? "", files: false);

    private static string ReplaceFirst(string text, string token, string value)
    {
        int index = text.IndexOf(token, StringComparison.Ordinal);
        return index < 0 ? text : text[..index] + value + text[(index + token.Length)..];
    }

    private sealed class NumberFormat(ScreenpackMenuStyle.Settings fields)
    {
        private readonly int places = Math.Clamp(fields.Integer("format.decimal.places", 0), 0, 6);
        private readonly string thousands = CharacterIni.Unquote(fields.Value("format.integer.separator") ?? "", files: false);
        private readonly string decimalSeparator = CharacterIni.Unquote(fields.Value("format.decimal.separator") ?? ".", files: false);
        public int Pad { get; } = Math.Max(0, fields.Integer("format.integer.pad", 0));

        public string Display(float value, bool groupInteger = true)
        {
            string[] parts = value.ToString("F6", CultureInfo.InvariantCulture).Split('.', 2);
            string integer = parts[0];
            if (groupInteger)
            {
                integer = integer.PadLeft(Pad, '0');
                if (thousands.Length > 0)
                    for (int index = integer.Length - 3; index > 0; index -= 3)
                        integer = integer.Insert(index, thousands);
            }
            return places > 0 ? integer + decimalSeparator + parts[1][..places] : integer;
        }
    }
}
