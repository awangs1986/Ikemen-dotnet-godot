// Menu declarations follow Ikemen GO v1.0.0 src/script.go and external/script/{main,options}.lua.
// See THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ikemen.Core;

public sealed record ScreenpackMenu(string Title, IReadOnlyList<ScreenpackMenuItem> Items)
{
    /// <summary>Whether the page was defined, including pages whose entries were all hidden.</summary>
    public bool IsDeclared { get; init; }
}

public sealed record ScreenpackMenuItem(string Id, string Key, string Label, ScreenpackMenu? Submenu, bool IsSpacer)
{
    public SelectRosterCharacter? BonusOpponent { get; init; }
}

/// <summary>The ordered title and options menus declared by a desktop screenpack.</summary>
public sealed record ScreenpackMenus(ScreenpackMenu Title, ScreenpackMenu Options)
{
    private static readonly Lazy<DesktopConfiguration> DefaultOptions = new(() =>
    {
        using var stream = typeof(ScreenpackMenus).Assembly.GetManifestResourceStream("Ikemen.Core.DefaultOptionsMenu.ini")
            ?? throw new InvalidOperationException("Missing built-in Options menu.");
        using var reader = new StreamReader(stream);
        return DesktopConfiguration.Parse(reader.ReadToEnd(), firstWins: true);
    });

    public static ScreenpackMenus Load(DesktopStartupPlan startup) =>
        Load(startup.Motif, startup.Language, DefaultOptions.Value, null, new TitleContent(startup));

    /// <summary>The authored server submenu opened after a network or replay synchronization.</summary>
    public static ScreenpackMenu LoadSyncedServer(DesktopStartupPlan startup) =>
        Build("Title Info", startup.Language, startup.Motif, null, null, detachedGroup: "server");

    public static ScreenpackMenus Parse(string motifDefinition, string language, string? defaultDefinition = null,
        IReadOnlySet<string>? unavailableTitleItems = null) =>
        Load(DesktopConfiguration.Parse(motifDefinition, firstWins: true), language,
            defaultDefinition is null ? null : DesktopConfiguration.Parse(defaultDefinition, firstWins: true),
            unavailableTitleItems);

    public static ScreenpackMenus Load(DesktopConfiguration motif, string language, DesktopConfiguration? defaults = null,
        IReadOnlySet<string>? unavailableTitleItems = null) =>
        Load(motif, language, defaults, unavailableTitleItems, null);

    private static ScreenpackMenus Load(DesktopConfiguration motif, string language, DesktopConfiguration? defaults,
        IReadOnlySet<string>? unavailableTitleItems, TitleContent? titleContent)
    {
        ArgumentNullException.ThrowIfNull(motif);
        language = language.Trim().ToLowerInvariant();
        language = language.Length == 0 ? "en" : language[..Math.Min(language.Length, 2)];
        return new ScreenpackMenus(
            Build("Title Info", language, motif, defaults, unavailableTitleItems, titleContent),
            Build("Option Info", language, motif, defaults, DesktopUnavailableOptions));
    }

    internal static ScreenpackMenu BuildPause(string section, string language, DesktopConfiguration motif,
        DesktopConfiguration defaults) => Build(section, language, motif, defaults, null);

    private const string Prefix = "menu.itemname.";
    private static readonly HashSet<string> DesktopUnavailableOptions = new(StringComparer.Ordinal) { "gles32" };

    private static ScreenpackMenu Build(string section, string language, DesktopConfiguration motif,
        DesktopConfiguration? defaults, IReadOnlySet<string>? unavailableItems, TitleContent? titleContent = null,
        string? detachedGroup = null)
    {
        var defaultValues = ReadSection(defaults, section, language).ToArray();
        var userValues = ReadSection(motif, section, language).ToArray();
        string rootTitle = "";
        bool uppercase = false;
        foreach (var (key, value) in defaultValues.Concat(userValues))
        {
            if (key.Equals("title.text", StringComparison.OrdinalIgnoreCase))
                rootTitle = value;
            else if (key.Equals("menu.title.uppercase", StringComparison.OrdinalIgnoreCase))
                uppercase = value switch
                {
                    "1" or "t" or "T" or "true" or "TRUE" or "True" => true,
                    "0" or "f" or "F" or "false" or "FALSE" or "False" => false,
                    _ => uppercase,
                };
        }
        var root = new MenuBuilder("", "", rootTitle);

        var custom = ReadItems(userValues);
        var inherited = ReadItems(defaultValues);
        var ordered = OrderItems(custom, inherited, detachedGroup);

        if (detachedGroup is not null)
        {
            string title = custom.FirstOrDefault(item => item.Key == detachedGroup)?.Label
                ?? ordered.FirstOrDefault(item => item.Key.StartsWith(detachedGroup + "_", StringComparison.Ordinal))?.Label
                ?? "";
            root = new MenuBuilder(detachedGroup, detachedGroup, title);
        }

        // A named parent must exist before its descendants. Preserve author order within a depth.
        foreach (var declaration in ordered.OrderBy(item => item.Key.Count(character => character == '_')))
        {
            var path = declaration.Key.Split('_');
            if (detachedGroup is not null)
            {
                if (path.Length == 1 || path[0] != detachedGroup)
                    continue;
                path = path[1..];
            }
            // Like the reference loops, the title has no visible entry for an undeclared root.
            if (path.Length > 1 && !root.Children.ContainsKey(path[0]))
                continue;
            if (path.Any(segment => unavailableItems?.Contains(segment) == true || titleContent?.Unavailable(segment) == true))
                continue;

            var parent = root;
            foreach (var segment in path)
            {
                if (!parent.Children.TryGetValue(segment, out var node))
                {
                    node = new MenuBuilder(segment, declaration.Key, declaration.Label);
                    parent.Children.Add(segment, node);
                }
                parent = node;
            }
        }
        return root.Materialize(uppercase, titleContent) with { IsDeclared = custom.Any() || inherited.Any() };
    }

    // The reference orders and hides all declarations *before* isUIKeyAction filters them.
    // A custom "group.a" can therefore shadow the default "a" without being a bindable row.
    internal static IEnumerable<(string Id, string Label)> KeyboardItems(DesktopStartupPlan startup,
        DesktopConfiguration defaults, string section, string prefix)
    {
        var custom = ReadItems(ReadSection(startup.Motif, section, startup.Language), prefix);
        var inherited = ReadItems(ReadSection(defaults, section, startup.Language), prefix);
        return OrderItems(custom, inherited, null).Select(item => (item.Key, item.Label));
    }

    private static List<MenuDeclaration> OrderItems(IEnumerable<MenuDeclaration> custom,
        IEnumerable<MenuDeclaration> inherited, string? detachedGroup)
    {
        var hidden = custom.Where(item => item.Label.Length == 0)
            .Select(item => item.Key).ToHashSet(StringComparer.Ordinal);
        var disabledLeaves = custom.Where(item => item.Label.Length == 0)
            .Select(item => item.Leaf).ToHashSet(StringComparer.Ordinal);
        disabledLeaves.ExceptWith(custom.Where(item => item.Label.Length > 0).Select(item => item.Leaf));
        var seenKeys = new HashSet<string>(StringComparer.Ordinal);
        var seenLeaves = new HashSet<string>(StringComparer.Ordinal);
        var ordered = new List<MenuDeclaration>();
        Add(custom, fromDefaults: false);
        Add(inherited, fromDefaults: true);
        return ordered;

        void Add(IEnumerable<MenuDeclaration> declarations, bool fromDefaults)
        {
            foreach (var item in declarations)
            {
                if (item.Label.Length == 0)
                {
                    hidden.Add(item.Key);
                    continue;
                }
                if (fromDefaults && (disabledLeaves.Contains(item.Leaf)
                    || (seenLeaves.Contains(item.Leaf) && item.Leaf != "back" && !IsSpacer(item.Leaf))))
                    continue;
                if (hidden.Contains(item.Key) || hidden.Any(parent => parent != detachedGroup &&
                        item.Key.StartsWith(parent + "_", StringComparison.Ordinal))
                    || !seenKeys.Add(item.Key))
                    continue;
                seenLeaves.Add(item.Leaf);
                ordered.Add(item);
            }
        }
    }

    private static IEnumerable<KeyValuePair<string, string>> ReadSection(
        DesktopConfiguration? definition, string section, string language)
    {
        if (definition is null)
            yield break;

        foreach (var name in new[] { section, $"{language}.{section}" })
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var (key, value) in definition.SectionEntries(name))
                if (seen.Add(key))
                    yield return new(key, value);
        }
    }

    private static IEnumerable<MenuDeclaration> ReadItems(IEnumerable<KeyValuePair<string, string>> values,
        string prefix = Prefix)
    {
        var flattened = new Dictionary<string, MenuDeclaration>(StringComparer.Ordinal);
        foreach (var (key, value) in values)
        {
            if (!key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || key.Length == prefix.Length)
                continue;
            var suffix = key[prefix.Length..];
            var leaf = suffix[(suffix.LastIndexOf('.') + 1)..].ToLowerInvariant();
            var flat = suffix.Replace('.', '_');
            flattened[flat] = new MenuDeclaration(flat, leaf, value);
        }
        return flattened.Values;
    }

    private static bool IsSpacer(string id)
    {
        if (!id.StartsWith("spacer", StringComparison.Ordinal))
            return false;
        foreach (var character in id.AsSpan("spacer".Length))
            if (!char.IsAsciiDigit(character))
                return false;
        return true;
    }

    private sealed record MenuDeclaration(string Key, string Leaf, string Label);

    private sealed class MenuBuilder(string id, string key, string label)
    {
        private string Id { get; } = id;
        private string Key { get; } = key;
        private string Label { get; } = label;
        public Dictionary<string, MenuBuilder> Children { get; } = new(StringComparer.Ordinal);

        public ScreenpackMenu Materialize(bool uppercase, TitleContent? titleContent) =>
            new(uppercase ? Label.ToUpperInvariant() : Label,
                Array.AsReadOnly(Items(uppercase, titleContent).ToArray())) { IsDeclared = true };

        private IEnumerable<ScreenpackMenuItem> Items(bool uppercase, TitleContent? titleContent)
        {
            foreach (var node in Children.Values)
            {
                if (titleContent is not null && node.Id == "back")
                    foreach (var item in titleContent.BeforeBack(Id, node.Key, Label))
                        yield return item;
                yield return new(node.Id, node.Key, node.Label,
                    node.Children.Count > 0 ? node.Materialize(uppercase, titleContent) : null, IsSpacer(node.Id));
            }
        }
    }

    // main.f_start determines these title branches from the roster and player settings.
    private sealed class TitleContent(DesktopStartupPlan startup)
    {
        private static readonly Regex Whitespace = new("[\\t\\n\\v\\f\\r ]+", RegexOptions.CultureInvariant);
        private readonly Lazy<SelectRoster?> roster = new(() => SelectRoster.LoadIfAvailable(startup));
        private IReadOnlyList<SelectRosterStoryArc> StoryArcs => roster.Value?.StoryArcs ?? [];
        private IEnumerable<SelectRosterCharacter> BonusCharacters =>
            roster.Value?.Characters.Where(character => character.IsBonus) ?? [];

        public bool Unavailable(string id) => id switch
        {
            "storymode" => StoryArcs.Count == 0,
            "bonusgames" => !BonusCharacters.Any(),
            "versuscoop" => startup.Configuration.GetInt("Config", "Players") < 4,
            _ => false
        };

        public IEnumerable<ScreenpackMenuItem> BeforeBack(string id, string backKey, string label)
        {
            if (id == "storymode")
            {
                // Literal true is the default. Authored expressions remain data for a native mode implementation.
                foreach (var arc in StoryArcs)
                    if (arc.UnlockExpression == "true")
                        yield return Item(Whitespace.Replace(arc.Name, "_"), arc.DisplayName);
            }
            if (id == "bonusgames")
            {
                bool uppercase = label == label.ToUpperInvariant();
                foreach (var character in BonusCharacters)
                {
                    string name = character.Parameters.GetValueOrDefault("name", character.DisplayName);
                    yield return Item("bonus_" + Whitespace.Replace(name, "_"), uppercase ? name.ToUpperInvariant() : name)
                        with { BonusOpponent = character };
                }
            }

            ScreenpackMenuItem Item(string itemId, string caption) =>
                new(itemId, backKey[..^"back".Length] + itemId, caption, null, false);
        }
    }
}
