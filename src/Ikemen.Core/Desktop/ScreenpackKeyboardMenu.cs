// Ikemen GO v1.0.0 external/script/options.lua f_keyCfg and src/motif.go overrideParams.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using Fields = Ikemen.Core.ScreenpackMenuStyle.Settings;

namespace Ikemen.Core;

/// <summary>Screenpack options for the two-pane keyboard or joystick editor.</summary>
public sealed class ScreenpackKeyboardMenu
{
    private const string Section = "Option Info";
    private const string Items = "keymenu.itemname.";
    private static readonly Lazy<DesktopConfiguration> DefaultFields = new(() =>
    {
        using var stream = typeof(ScreenpackKeyboardMenu).Assembly.GetManifestResourceStream("Ikemen.Core.DefaultKeyboardMenu.ini")
            ?? throw new InvalidOperationException("Missing built-in Keyboard menu.");
        using var reader = new StreamReader(stream);
        return DesktopConfiguration.Parse(reader.ReadToEnd(), firstWins: true);
    });
    private readonly Fields effective;
    private readonly Fields values;
    private readonly Fields files;
    public static IReadOnlyList<string> Actions { get; } = Array.AsReadOnly(new[]
        { "up", "down", "left", "right", "a", "b", "c", "x", "y", "z", "start", "d", "w", "menu" });

    public ScreenpackMenu Menu { get; }
    public ScreenpackMenuStyle Style { get; }
    public ScreenpackTextStyle ConflictValue { get; }
    public ScreenpackTextStyle Info { get; }
    public ScreenpackTextStyle ActiveInfo { get; }
    public string NextKeys => effective.Value("menu.next.key") ?? "D";
    public string PreviousKeys => effective.Value("menu.previous.key") ?? "U";
    public string DoneKeys => effective.Value("menu.done.key") ?? "a, b, c, x, y, z, s";
    public string UnbindKey => effective.Value("menu.unbind.keycode") ?? "SPACE";
    public string NotUsed => values.Value("menu.valuename.nokey") ?? "Not used";
    public string PressKey => values.Value("menu.valuename.presskey") ?? "Press a key";
    public string Back => values.Value(Items + "back") ?? "Back";
    public string Page => values.Value(Items + "page") ?? "Page";
    public string EscapeHint => values.Value("menu.valuename.esc") ?? "(Esc)";
    public string PageHint => values.Value("menu.valuename.page") ?? "(Tab)";
    public bool IsJoystick { get; }

    public ScreenpackKeyboardMenu(DesktopStartupPlan startup, string title) : this(startup, title, joystick: false) { }

    public ScreenpackKeyboardMenu(DesktopStartupPlan startup, string title, bool joystick)
    {
        IsJoystick = joystick;
        var user = new Fields(null, startup.Motif, Section, startup.Language);
        var defaults = new Fields(null, DefaultFields.Value, Section, startup.Language);
        values = new Fields(DefaultFields.Value, startup.Motif, Section, startup.Language);
        files = new Fields(null, startup.Motif, "Files", startup.Language);
        var info = new Fields(null, startup.Motif, "Info", startup.Language);

        // Explicit keymenu parameters override inherited menu parameters, then keymenu defaults.
        var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in defaults.Keys)
        {
            if (key.StartsWith("keymenu.", StringComparison.OrdinalIgnoreCase)) fields[key[3..]] = defaults.Value(key)!;
            else if (key.StartsWith("title.", StringComparison.OrdinalIgnoreCase)) fields[key] = defaults.Value(key)!;
        }
        var authored = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in user.Keys)
            if (key.StartsWith("title.", StringComparison.OrdinalIgnoreCase) || IsInheritedMenuField(key))
                authored[key] = user.Value(key)!;
        foreach (var key in user.Keys)
            if (key.StartsWith("keymenu.", StringComparison.OrdinalIgnoreCase)) authored[key[3..]] = user.Value(key)!;
        foreach (var (key, value) in authored) fields[key] = value;

        // A customized element uses the motif's coordinate system unless it supplies its own.
        foreach (var key in fields.Keys.Where(key => key.EndsWith(".localcoord", StringComparison.OrdinalIgnoreCase)).ToArray())
        {
            if (authored.TryGetValue(key, out var expression) && expression.Length > 0) continue;
            string prefix = key[..^"localcoord".Length];
            if (authored.Keys.Any(field => field.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                fields[key] = info.Value("localcoord") ?? "320,240";
        }

        effective = new(fields);
        Style = new(effective, info, files, "Keyboard Menu", titleMotif: null);
        ConflictValue = Text("menu.item.value.conflict");
        Info = Text("menu.item.info");
        ActiveInfo = Text("menu.item.info.active");

        var rows = new List<ScreenpackMenuItem> { Row("spacer", "-", spacer: true) };
        foreach (var (id, label) in ScreenpackMenus.KeyboardItems(startup, DefaultFields.Value, Section, Items))
        {
            if (id == "configall" || Actions.Contains(id))
                rows.Add(Row(id, label));
        }
        if (joystick && values.Value(Items + "rumble") is { Length: > 0 } rumble)
            rows.Add(Row("rumble", rumble));
        rows.Add(Row("page", Back));
        bool uppercase = !values.Contains("menu.title.uppercase") || values.Flag("menu.title.uppercase");
        Menu = new(uppercase ? title.ToUpperInvariant() : title, rows.AsReadOnly());
    }

    /// <summary>Original name and position for a pane, with the visible profile substituted.</summary>
    public ScreenpackFooterText PlayerHeading(int side, int player)
    {
        string prefix = $"menu.p{side}.playerno";
        var style = Text(prefix);
        return new(FormatPlayer(effective.Value(prefix + ".text") ?? "PLAYER %i", player),
            style with { Offset = style.Offset + Style.Position + PlayerOffset(side) });
    }

    public Vector2 PlayerOffset(int side) => effective.Vector($"menu.p{side}.menuoffset", Vector2.Zero);
    public string ConfigureHint(int player) => FormatPlayer(values.Value("menu.valuename.f") ?? "(F%i)", player);
    public string RumbleValue(bool enabled) => enabled
        ? values.Value("menu.valuename.yes") ?? "Yes" : values.Value("menu.valuename.no") ?? "No";

    private ScreenpackTextStyle Text(string name) => ScreenpackMenuStyle.ReadText(effective, files, name, Style.LocalSize);

    private static bool IsInheritedMenuField(string key) => key.StartsWith("menu.", StringComparison.OrdinalIgnoreCase)
        && !key.StartsWith("menu.itemname.", StringComparison.OrdinalIgnoreCase)
        && !key.StartsWith("menu.valuename.", StringComparison.OrdinalIgnoreCase);

    private static ScreenpackMenuItem Row(string id, string label, bool spacer = false) => new(id, id, label, null, spacer);

    private static string FormatPlayer(string template, int player) =>
        template.Replace("%i", player.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
            .Replace("%d", player.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
