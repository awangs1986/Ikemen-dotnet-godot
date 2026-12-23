// Ikemen GO v1.0.0 fightscreen.go: readPowerBar, resolvePBKey and PowerBar.draw.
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

public sealed record FightPowerText(ScreenpackTextStyle Style, string Format)
{
    internal CharacterPalFxDefinition? Palette { get; init; }
    public FighterPaletteEffect? PaletteAt(long tick) => FightLifeBarArt.SamplePalette(Palette, tick);
}

public sealed record FightPowerBarLayout(Vector2 Position, FightLifeBarRange Horizontal, FightLifeBarRange Vertical,
    bool LevelBars, bool ScaleFill, IReadOnlyDictionary<int, FightLifeBarArt?> Background,
    FightLifeBarArt? Background1, FightLifeBarArt? Background2, FightLifeBarArt? Mid, FightLifeBarArt? Top,
    IReadOnlyDictionary<int, FightLifeBarArt?> Front, IReadOnlyDictionary<int, FightPowerText> Counter,
    IReadOnlyDictionary<int, FightPowerText> Value, int CounterRounding, int ValueRounding)
{
    internal bool HasArt => Background.Values.Any(art => art is not null) || Front.Values.Any(art => art is not null)
        || Background1 is not null || Background2 is not null || Mid is not null || Top is not null;
    internal bool HasText => !Counter[0].Style.Font.IsDisabled || !Value[0].Style.Font.IsDisabled;

    public float Fill(int power, int maximum) => maximum <= 0 ? 0 : LevelBars
        ? power / 1000f - Math.Min(power / 1000, maximum / 1000f - 1)
        : power / (float)maximum;

    public static int Select<T>(IReadOnlyDictionary<int, T> variants, int power, int maximum)
    {
        if (power >= maximum && variants.ContainsKey(-1)) return -1;
        int choice = 0;
        foreach (int threshold in variants.Keys)
            if (threshold > choice && threshold <= power) choice = threshold;
        return choice;
    }
}

/// <summary>Authored energy bars from the selected fight screen.</summary>
public sealed record FightScreenPowerBars(Vector2 LocalSize, IndexedSpriteArchive? Sprites, AirActionTable Actions,
    FightPowerBarLayout Player1, FightPowerBarLayout Player2)
{
    public IReadOnlyList<(int Slot, FightPowerBarLayout Layout)> Players { get; init; } =
        Array.AsReadOnly(new[] { (1, Player1), (2, Player2) });

    public static FightScreenPowerBars? Load(DesktopStartupPlan startup, MatchDefinition match) =>
        Load(new FightScreenContent(startup, match));

    public static FightScreenPowerBars? Load(FightScreenContent content)
    {
        const string sectionName = "powerbar";
        var info = FightScreenContent.Fields(content.Section("info"));
        float fontScale = info.Flag("doubleres") ? .5f : 1f;
        var players = content.HudSlots(sectionName).Where(slot => slot <= 2 || !content.Match.TeamPowerShare)
            .Select(slot => (Slot: slot, Layout: ReadBar(slot))).ToArray();
        if (!players.Any(player => player.Layout.HasArt || player.Layout.HasText)) return null;
        var sprites = players.Any(player => player.Layout.HasArt) ? content.Sprites : null;
        return new(content.LocalSize, sprites, content.Actions,
            players.First(player => player.Slot == 1).Layout, players.First(player => player.Slot == 2).Layout)
        { Players = Array.AsReadOnly(players) };

        FightPowerBarLayout ReadBar(int slot)
        {
            string player = $"p{slot}.";
            var section = content.TeamPlayerSection(sectionName, slot);
            var fields = FightScreenContent.Fields(section);
            return new(fields.IntegerVector(player + "pos", Vector2.Zero),
                Range("range.x"), Range("range.y"), fields.Flag(player + "levelbars"), fields.Flag(player + "scalefill"),
                Variants("bg0", Art), Art(player + "bg1"), Art(player + "bg2"), Art(player + "mid"), Art(player + "top"),
                Variants("front", Art), Variants("counter", key => Text(key, "%i")),
                Variants("value", key => Text(key, "%d")), Rounding("counter.format.rounding", 1000),
                Rounding("value.format.power.rounding", 1));

            FightLifeBarRange Range(string name)
            {
                var pair = fields.IntegerVector(player + name, Vector2.Zero);
                return new((int)pair.X, (int)pair.Y);
            }

            // Definitions can declare zero and max variants in addition to the unnumbered base layout.
            Dictionary<int, T> Variants<T>(string name, Func<string, T> read)
            {
                string prefix = player + name;
                var variants = new Dictionary<int, string>();
                foreach (string key in fields.Keys)
                {
                    if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    var suffix = key.AsSpan(prefix.Length);
                    int dot = suffix.IndexOf('.');
                    if (dot < 1) continue;
                    var variant = suffix[..dot];
                    int threshold = variant.Equals("max", StringComparison.OrdinalIgnoreCase) ? -1
                        : int.TryParse(variant, NumberStyles.None, CultureInfo.InvariantCulture, out int parsed) ? parsed : -2;
                    if (threshold >= -1 && !variants.ContainsKey(threshold)) variants.Add(threshold, prefix + variant.ToString());
                }
                variants.TryAdd(0, prefix);
                return variants.ToDictionary(entry => entry.Key, entry => read(entry.Value));
            }

            int Rounding(string key, int defaultValue)
            {
                int value = fields.Integer(player + key, defaultValue);
                return value < 1 ? defaultValue : value;
            }

            FightLifeBarArt? Art(string key) => FightScreenLifeBars.ReadArt(section, key + ".", content.Actions) is { } art
                ? art with { Palette = FightScreenLifeBars.ReadPalette(section, key + ".palfx.") } : null;

            FightPowerText Text(string key, string defaultFormat)
            {
                var style = content.ReadText(fields, key);
                var facing = new Vector2(fields.Integer(key + ".facing", 1) < 0 ? -1 : 1,
                    fields.Integer(key + ".vfacing", 1) < 0 ? -1 : 1);
                var offset = style.Offset + new Vector2(facing.X < 0 ? fontScale : 0, facing.Y < 0 ? fontScale : 0);
                return new(style with { Offset = offset, Scale = style.Scale * facing * fontScale },
                    fields.Value(key + ".text") ?? defaultFormat)
                {
                    Palette = FightScreenLifeBars.ReadPalette(section, key + ".palfx.")
                };
            }
        }
    }
}
