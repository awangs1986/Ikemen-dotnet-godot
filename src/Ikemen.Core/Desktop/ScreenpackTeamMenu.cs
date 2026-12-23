// Ikemen GO v1.0.0 start.lua: f_selectScreen and f_teamMenu.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

public sealed record ScreenpackTeamMode(string Id, string Label, int Minimum, int Maximum);

/// <summary>Ordered team modes and the theme data used to present them in character selection.</summary>
public sealed record ScreenpackTeamMenu(IReadOnlyList<ScreenpackTeamMode> Modes, Vector2 LocalSize,
    Vector2 Position, Vector2 ItemSpacing, ScreenpackTextStyle Header, string HeaderText, ScreenpackTextStyle Item,
    ScreenpackTextStyle Active, ScreenpackTextStyle ActiveAlternate, ScreenpackSpriteStyle Cursor, ScreenpackSpriteStyle Filled,
    ScreenpackSpriteStyle Empty, Vector2 IconSpacing, bool Wrap)
{
    private const string ItemPrefix = "teammenu.itemname.";
    private static readonly string[] DefaultOrder = ["single", "simul", "turns"];

    public ScreenpackSpriteRotation HeaderRotation { get; init; }
    public int ActiveSwitchTime { get; init; } = 2;

    /// <summary>Style for a zero-based logical team-menu tick; redraws do not advance it.</summary>
    public ScreenpackTextStyle ActiveAt(long tick)
    {
        // f_teamMenu tests the counter and flips before selecting the first label, even at tick zero.
        // Reduce before adding one so the full signed int32 switchtime range fits on either half-cycle.
        long interval = Math.Max(0, ActiveSwitchTime) + 1L;
        long draw = tick % (2 * interval) + 1;
        return draw / interval == 1 ? ActiveAlternate : Active;
    }

    public static ScreenpackTeamMenu Load(DesktopStartupPlan startup, string mode, int side, bool enemy = false)
    {
        var fields = new Fields(null, startup.Motif, "Select Info", startup.Language);
        var files = new Fields(null, startup.Motif, "Files", startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);
        var size = ScreenpackMenuStyle.PositiveSize(info.IntegerVector("localcoord", new(320, 240)), new(320, 240));
        string prefix = $"p{side}.teammenu.";
        bool versusCoop = mode == "versuscoop";
        bool networkCoop = mode is "netplayteamcoop" or "netplaysurvivalcoop";
        bool cooperative = versusCoop || networkCoop || mode is "teamcoop" or "survivalcoop";
        bool humanCooperativeTeam = versusCoop || cooperative && side == 1;
        var specific = ReadItems(fields, mode);
        var general = ReadItems(fields, "default");
        string[] order = specific.Where(item => item.Value.Length > 0).Select(item => item.Key).ToArray();
        if (order.Length == 0) order = fields.Parts(ItemPrefix + "order." + mode);
        if (order.Length == 0) order = fields.Parts(ItemPrefix + "order");
        if (order.Length == 0)
            order = general.Where(item => item.Value.Length > 0).Select(item => item.Key)
                .Concat((cooperative ? ["single", "simul", "tag", "turns"] : DefaultOrder)
                    .Where(id => !general.ContainsKey(id))).ToArray();
        var modes = order.Select(id => id.ToLowerInvariant()).Where(IsTeamMode)
            .Where(id => !humanCooperativeTeam || id is "simul" or "tag").Select(CreateMode).ToArray();
        var item = Text("item");
        string titleKey = enemy ? "enemytitle" : "selftitle";
        return new(modes, size, fields.Vector(prefix + "pos", new(20, 30)),
            fields.Vector(prefix + "item.spacing", new(0, 15)), Text(titleKey),
            fields.Value(prefix + titleKey + ".text") ?? (enemy ? "" : "Team Mode"), item,
            Active("item.active"), Active("item.active2"), Sprite("item.cursor"), Sprite("value.icon"), Sprite("value.empty.icon"),
            fields.Vector(prefix + "value.spacing", new(6, 0)), fields.Flag("teammenu.move.wrapping"))
        {
            HeaderRotation = ScreenpackSelectLayout.ReadRotation(fields, field => prefix + titleKey + field),
            // iniutils.go parses a signed 64-bit integer before storing the Switchtime int32.
            ActiveSwitchTime = long.TryParse(fields.Value(prefix + "item.active.switchtime"),
                NumberStyles.Integer, CultureInfo.InvariantCulture, out long value) ? unchecked((int)value) : 2
        };

        ScreenpackTeamMode CreateMode(string id)
        {
            string key = char.ToUpperInvariant(id[0]) + id[1..];
            string label = specific.GetValueOrDefault(id) ?? general.GetValueOrDefault(id) ?? key;
            if (cooperative && id is "simul" or "tag")
            {
                if (networkCoop) return new(id, label, 2, 2);
                int players = startup.Configuration.GetInt("Config", "Players");
                int controllers = versusCoop ? (players + 1) / 2 : players;
                return new(id, label, 2, Math.Clamp(controllers, 2, 4));
            }
            int minimum = id == "single" ? 1 : Math.Max(1, startup.Configuration.GetInt("Options", key + ".Min"));
            int maximum = id == "single" ? 1 : Math.Max(minimum, startup.Configuration.GetInt("Options", key + ".Max"));
            return new(id, label, minimum, maximum);
        }

        ScreenpackTextStyle Text(string key) => ScreenpackMenuStyle.ReadText(fields, files, prefix + key, size);
        ScreenpackTextStyle Active(string key) =>
            ScreenpackMenuStyle.ReadText(fields, files, prefix + key, size, item.Offset, item.Font) with
            {
                Scale = fields.Vector(prefix + key + ".scale", item.Scale)
            };
        ScreenpackSpriteStyle Sprite(string key) => ScreenpackSelectLayout.ReadSprite(fields, prefix + key,
            new(-1, -1, 0, Vector2.Zero, Vector2.One));
    }

    private static Dictionary<string, string> ReadItems(Fields fields, string mode)
    {
        var items = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in fields.Keys)
        {
            if (!key.StartsWith(ItemPrefix, StringComparison.OrdinalIgnoreCase)) continue;
            string[] parts = key[ItemPrefix.Length..].Split('.');
            string group = parts.Length == 1 ? "default" : parts[0];
            string member = parts[^1].ToLowerInvariant();
            if (group.Equals(mode, StringComparison.OrdinalIgnoreCase) && IsTeamMode(member))
                items[member] = fields.Value(key) ?? "";
        }
        return items;
    }

    private static bool IsTeamMode(string id) => id is "single" or "simul" or "tag" or "turns";
}
