// MenuProperties, TextProperties and f_menuWindow from Ikemen GO v1.0.0.
// See ../THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Ikemen.Core.Content;

namespace Ikemen.Core;

/// <summary>A menu font declaration. File is a content reference, resolved by the consumer.</summary>
public sealed record ScreenpackMenuFont(bool IsDeclared, int Index, string? File, int Bank, int Alignment,
    int Red, int Green, int Blue, int Alpha, int Height)
{
    public bool FileIsResolved { get; init; }
    public bool IsDisabled => IsDeclared && Index < 0 && File is null;
}

public readonly record struct ScreenpackMenuWindow(float Left, float Top, float Right, float Bottom);

public sealed record ScreenpackTextStyle(ScreenpackMenuFont Font, Vector2 Offset, Vector2 Scale, Vector2 LocalSize,
    int Layer, ScreenpackMenuWindow? Window)
{
    public float BitmapXShear { get; init; }
    public bool BitmapLinearSampling { get; init; }
}

public sealed record ScreenpackFooterText(string Text, ScreenpackTextStyle Style);

public sealed record ScreenpackLoadingWait(ScreenpackFooterText Caption, ScreenpackSpriteStyle Artwork, string? Storyboard);

public sealed record ScreenpackFooterOverlay(Vector2 LocalSize, ScreenpackMenuWindow? Window,
    byte Red, byte Green, byte Blue, byte SourceAlpha, byte DestinationAlpha, int Layer);

public sealed record ScreenpackMenuFooter(ScreenpackFooterOverlay Overlay, ScreenpackFooterText Title,
    ScreenpackFooterText Info, ScreenpackFooterText Version);

public sealed record ScreenpackMenuArrow(ScreenpackSpriteStyle Sprite, Vector2 LocalSize, int Layer,
    ScreenpackMenuWindow? Window);

/// <summary>Zero-based menu row. Anchor is in local units, before the sprite's own offset and axes.</summary>
public readonly record struct ScreenpackMenuRowBackground(int Index, bool Active, ScreenpackSpriteStyle Sprite,
    Vector2 Anchor, Vector2 LocalSize, int Layer, ScreenpackMenuWindow Window);

public sealed record ScreenpackMenuCursorStyle(Vector2 LocalSize, byte Red, byte Green, byte Blue, int Layer,
    byte PulseMidpoint, byte PulseAmplitude, int PulsePeriod, float TweenFactor, bool SnapOnOpen, bool SnapOnWrap);

/// <summary>The logical layout, text styles and scroll parameters of one Screenpack menu section.</summary>
public sealed class ScreenpackMenuStyle
{
    private const string TitleSection = "Title Info";
    private static readonly Vector2 DefaultLocalSize = new(320, 240);

    public bool IsDeclared { get; }
    public bool HasPosition { get; }
    public bool HasSpacing { get; }
    public Vector2 LocalSize { get; }
    public Vector2 Position { get; }
    public Vector2 ItemSpacing { get; }
    public Vector2 WindowMarginsY { get; }
    public int VisibleItems { get; }
    public Vector2 TweenFactor { get; }
    public Vector2 ItemTweenFactor { get; }
    public bool SnapOnWrap { get; }
    public bool UppercaseItems { get; }
    public ScreenpackTextStyle Title { get; }
    public ScreenpackTextStyle Item { get; }
    public ScreenpackTextStyle ActiveItem { get; }
    public ScreenpackTextStyle SelectedItem { get; }
    public ScreenpackTextStyle ActiveSelectedItem { get; }
    public ScreenpackTextStyle Value { get; }
    public ScreenpackTextStyle ActiveValue { get; }
    public ScreenpackMenuFooter? Footer { get; }
    public ScreenpackMenuWindow BoxCoordinates { get; }
    public ScreenpackFooterOverlay? BoxBackground { get; }
    public ScreenpackMenuCursorStyle? BoxCursor { get; }
    public ScreenpackMenuArrow? ArrowUp { get; }
    public ScreenpackMenuArrow? ArrowDown { get; }
    private sealed record RowArt(ScreenpackSpriteStyle Sprite, Vector2 Spacing, Vector2 LocalSize, int Layer);
    private readonly RowArt? inactiveBackground, activeBackground;
    public bool HasRowBackgrounds => inactiveBackground is not null || activeBackground is not null;

    public ScreenpackMenuRowBackground? GetRowBackground(int index, bool active, float scrollOffset)
    {
        var art = active ? activeBackground : inactiveBackground;
        if (art is null) return null;
        // f_menuCommonDraw: a zero-spacing background stays pinned even while the text scrolls.
        Vector2 anchor = Position;
        if (art.Spacing != Vector2.Zero)
            anchor += art.Spacing * index - new Vector2(0, scrollOffset);
        // f_replay applies the menu row window to both roles, overriding any individual art window.
        return new(index, active, art.Sprite, anchor, art.LocalSize, art.Layer, GetWindow());
    }

    public ScreenpackMenuMotion Motion => new(VisibleItems, ItemSpacing.Y, TweenFactor.X, SnapOnWrap);

    public static ScreenpackMenuStyle Load(DesktopStartupPlan startup, string section) =>
        Load(startup.Motif, section, startup.Language,
            section.Equals(ScreenpackReplayMenu.Section, StringComparison.OrdinalIgnoreCase)
                ? ScreenpackReplayMenu.Defaults : null);

    public static ScreenpackMenuStyle Load(DesktopConfiguration motif, string section, string language,
        DesktopConfiguration? defaults = null)
    {
        ArgumentNullException.ThrowIfNull(motif);
        ArgumentException.ThrowIfNullOrWhiteSpace(section);
        language = language.Trim().ToLowerInvariant();
        language = language.Length > 2 ? language[..2] : language;
        return new(new Settings(defaults, motif, section, language), new Settings(defaults, motif, "Info", language),
            new Settings(defaults, motif, "Files", language), section,
            section.Equals(TitleSection, StringComparison.OrdinalIgnoreCase) ? motif : null);
    }

    public static ScreenpackMenuStyle Parse(string definition, string section, string language = "en",
        string? defaultDefinition = null) =>
        Load(DesktopConfiguration.Parse(definition, firstWins: true), section, language,
            defaultDefinition is null ? null : DesktopConfiguration.Parse(defaultDefinition, firstWins: true));

    public ScreenpackMenuWindow GetWindow(Vector2 additionalOffset = default)
    {
        if (WindowMarginsY == Vector2.Zero)
            return new(0, 0, LocalSize.X, LocalSize.Y);
        float anchor = Position.Y + additionalOffset.Y;
        return new(0, Math.Max(0, anchor - WindowMarginsY.X), LocalSize.X,
            anchor + (VisibleItems - 1) * ItemSpacing.Y + WindowMarginsY.Y);
    }

    internal ScreenpackMenuStyle(Settings menu, Settings info, Settings files, string section, DesktopConfiguration? titleMotif)
    {
        int defaultLayer = IsPauseSection(section) ? 2 : 0;
        LocalSize = PositiveSize(info.IntegerVector("localcoord", DefaultLocalSize), DefaultLocalSize);
        HasPosition = menu.Contains("menu.pos");
        HasSpacing = menu.Contains("menu.item.spacing");
        Position = menu.Vector("menu.pos", new(1000, 900));
        ItemSpacing = menu.Vector("menu.item.spacing", Vector2.Zero);
        WindowMarginsY = menu.Vector("menu.window.margins.y", Vector2.Zero);
        VisibleItems = menu.Integer("menu.window.visibleitems", 0);
        TweenFactor = menu.Vector("menu.tween.factor", Vector2.Zero);
        ItemTweenFactor = menu.Vector("menu.item.tween.factor", Vector2.Zero);
        SnapOnWrap = menu.Flag("menu.tween.wrap.snap");
        UppercaseItems = menu.Flag("menu.item.uppercase");
        Title = Text("title");
        Item = Text("menu.item");
        ActiveItem = Text("menu.item.active");
        SelectedItem = Text("menu.item.selected");
        ActiveSelectedItem = Text("menu.item.selected.active");
        Value = Text("menu.item.value");
        ActiveValue = Text("menu.item.value.active");
        if (titleMotif is not null) Footer = ReadFooter(menu, files, LocalSize, titleMotif);
        (BoxCoordinates, BoxBackground, BoxCursor) = ReadBoxes(menu, section, LocalSize);
        ArrowUp = Arrow("menu.arrow.up");
        ArrowDown = Arrow("menu.arrow.down");
        // The replay list (including Back) has no per-item paramname. Other menus can override by name.
        if (section.Equals(ScreenpackReplayMenu.Section, StringComparison.OrdinalIgnoreCase))
        {
            inactiveBackground = StaticBackground("menu.item.bg");
            activeBackground = StaticBackground("menu.item.active.bg");
        }

        RowArt? StaticBackground(string prefix)
        {
            // Never substitute the fallback sprite for a declared AIR action.
            if (menu.Integer(prefix + ".anim", -1) >= 0) return null;
            var sprite = ScreenpackSelectLayout.ReadSprite(menu, prefix, new(-1, -1, 0, Vector2.Zero, Vector2.One));
            if (sprite.Group < 0 || sprite.Number < 0) return null;
            return new(sprite, menu.Vector(prefix + ".spacing", Vector2.Zero),
                PositiveSize(menu.IntegerVector(prefix + ".localcoord", LocalSize), LocalSize),
                menu.Integer(prefix + ".layerno", 0));
        }

        ScreenpackMenuArrow? Arrow(string prefix)
        {
            var sprite = ScreenpackSelectLayout.ReadSprite(menu, prefix, new(-1, -1, 0, Vector2.Zero, Vector2.One));
            if (sprite.Animation < 0 && (sprite.Group < 0 || sprite.Number < 0)) return null;
            var window = menu.Window(prefix + ".window");
            return new(sprite, PositiveSize(menu.IntegerVector(prefix + ".localcoord", LocalSize), LocalSize),
                menu.Integer(prefix + ".layerno", defaultLayer), window == default(ScreenpackMenuWindow) ? null : window);
        }

        ScreenpackTextStyle Text(string prefix) => ReadText(menu, files, prefix, LocalSize, defaultLayer: defaultLayer);

        IsDeclared = HasPosition || HasSpacing
            || TextKeys.Any(prefix => TextFields.Any(field => menu.Contains(prefix + field)))
            || MenuKeys.Any(menu.Contains) || menu.Keys.Any(IsBoxKey) || ArrowUp is not null || ArrowDown is not null
            || HasRowBackgrounds;
    }

    private static readonly string[] TextKeys =
        ["title", "menu.item", "menu.item.active", "menu.item.selected", "menu.item.selected.active",
         "menu.item.value", "menu.item.value.active"];
    private static readonly string[] TextFields = [".font", ".offset", ".scale", ".localcoord", ".layerno", ".window"];
    private static readonly string[] MenuKeys =
        ["menu.window.visibleitems", "menu.window.margins.y", "menu.tween.factor",
         "menu.item.tween.factor", "menu.tween.wrap.snap", "menu.item.uppercase"];

    private static bool IsBoxKey(string key) => key.StartsWith("menu.boxcursor.", StringComparison.OrdinalIgnoreCase)
        || key.StartsWith("menu.boxbg.", StringComparison.OrdinalIgnoreCase);

    private static bool IsPauseSection(string section) => section.Equals("Pause Menu", StringComparison.OrdinalIgnoreCase)
        || section.EndsWith(" pause menu", StringComparison.OrdinalIgnoreCase);

    private static (ScreenpackMenuWindow Coordinates, ScreenpackFooterOverlay? Background, ScreenpackMenuCursorStyle? Cursor)
        ReadBoxes(Settings menu, string section, Vector2 localSize)
    {
        const string cursor = "menu.boxcursor.", background = "menu.boxbg.";
        string sectionName = section.ToLowerInvariant();
        bool title = sectionName == "title info";
        bool pause = IsPauseSection(section);
        bool panel = pause || sectionName is "option info" or "replay info";
        int layer = pause ? 2 : 0;
        var coordinates = menu.Window(cursor + "coords") ?? (title ? new(-40, -10, 39, 2) : new(-5, -10, 154, 3));
        var shadeAlpha = menu.IntegerVector(background + "alpha", menu.Contains(background + "alpha") ? Vector2.Zero : new(0, 128));
        var shade = Flag(background + "visible", panel) ? new ScreenpackFooterOverlay(Size(background), null,
            Color(background, 0, 0), Color(background, 1, 0), Color(background, 2, 0),
            Alpha((int)shadeAlpha.X), Alpha((int)shadeAlpha.Y), menu.Integer(background + "layerno", layer)) : null;
        string[] pulse = menu.Parts(cursor + "pulse");
        var focus = Flag(cursor + "visible", title || panel || sectionName == "attract mode")
            ? new ScreenpackMenuCursorStyle(Size(cursor), Color(cursor, 0, 255), Color(cursor, 1, 255), Color(cursor, 2, 255),
                menu.Integer(cursor + "layerno", layer), Alpha(Component(pulse, 0, 30)), Alpha(Component(pulse, 1, 20)),
                Component(pulse, 2, 30), menu.Vector(cursor + "tween.factor", new(.5f, 0)).X,
                menu.Flag(cursor + "tween.snap"), menu.Flag(cursor + "tween.wrap.snap")) : null;
        return (coordinates, shade, focus);

        Vector2 Size(string prefix) => PositiveSize(menu.IntegerVector(prefix + "localcoord", Vector2.Zero),
            menu.Keys.Any(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) &&
                !string.IsNullOrWhiteSpace(menu.Value(key))) ? localSize : DefaultLocalSize);
        bool Flag(string key, bool fallback) => menu.Contains(key) ? menu.Flag(key) : fallback;
        byte Color(string prefix, int channel, int fallback) => unchecked((byte)Component(menu.Parts(prefix + "col"), channel, fallback));
        static int Component(string[] parts, int index, int fallback) => parts.Length == 0 ? fallback
            : index < parts.Length ? ParseInteger(parts[index], 0) : 0;
        static byte Alpha(int channel) => (byte)Math.Clamp(channel, 0, byte.MaxValue);
    }

    internal static ScreenpackTextStyle ReadText(Settings section, Settings files, string prefix, Vector2 localSize,
        Vector2 defaultOffset = default, ScreenpackMenuFont? defaultFont = null, int defaultLayer = 0) => new(
        defaultFont is not null && !section.Contains(prefix + ".font") ? defaultFont : ReadFont(section, files, prefix + ".font"),
        section.Vector(prefix + ".offset", defaultOffset),
        section.Vector(prefix + ".scale", Vector2.One),
        PositiveSize(section.IntegerVector(prefix + ".localcoord", localSize), localSize),
        section.Integer(prefix + ".layerno", defaultLayer), section.Window(prefix + ".window"));

    /// <summary>Resolves the caption shown on the black Screenpack startup frame.</summary>
    public static ScreenpackFooterText ReadStartupCaption(DesktopStartupPlan startup) =>
        ReadLoadingCaption(startup, new(null, startup.Motif, TitleSection, startup.Language));

    /// <summary>Resolves the selection wait's loading fields with inheritance from the title's startup caption.</summary>
    public static ScreenpackLoadingWait ReadLoadingWait(DesktopStartupPlan startup)
    {
        var title = new Settings(null, startup.Motif, TitleSection, startup.Language);
        const string prefix = "loading.";
        const string wait = "loading.wait.";
        var fields = new Settings(title.Keys.Where(key => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .Select(key => KeyValuePair.Create(key, title.Value(key)!))
            .Concat(title.Keys.Where(key => key.StartsWith(wait, StringComparison.OrdinalIgnoreCase))
                .Select(key => KeyValuePair.Create(prefix + key[wait.Length..], title.Value(key)!))));
        var artwork = ScreenpackSelectLayout.ReadSprite(fields, "loading", new(-1, -1, -1, Vector2.Zero, Vector2.One));
        var storyboard = ScreenpackAssets.ResolveBeside(startup.ContentRoot, startup.MotifPath, title.Value("loading.storyboard") ?? "");
        return new(ReadLoadingCaption(startup, fields), artwork, storyboard);
    }

    private static ScreenpackFooterText ReadLoadingCaption(DesktopStartupPlan startup, Settings title)
    {
        var info = new Settings(null, startup.Motif, "Info", startup.Language);
        var files = new Settings(null, startup.Motif, "Files", startup.Language);
        var size = PositiveSize(info.IntegerVector("localcoord", DefaultLocalSize), DefaultLocalSize);
        int width = (int)size.X;
        int height = (int)size.Y;
        var fallback = startup.Motif.TryGetValue("Select Info", "cell.spacing", out _) && !title.Contains("loading.offset")
            ? new Vector2(width - 1 - 10 * height / 320, height - 8) : Vector2.Zero;
        var font = new ScreenpackMenuFont(true, -1, "default-3x5.def", 0, -1, 191, 191, 191, 255, -1);
        var style = ReadText(title, files, "loading", size, fallback, font) with
        {
            // Motif.drawLoading sets the text sprite's coordinates and clip to the whole motif.
            LocalSize = size,
            Window = null,
            BitmapXShear = title.Vector("loading.xshear", Vector2.Zero).X,
            BitmapLinearSampling = true,
        };
        return new(title.Value("loading.text") ?? "LOADING...", style);
    }

    private static ScreenpackMenuFooter ReadFooter(Settings menu, Settings files, Vector2 localSize,
        DesktopConfiguration motif)
    {
        // applyCustomDefaults first requires cell.spacing in the base Select Info section.
        bool compute = motif.TryGetValue("Select Info", "cell.spacing", out _);
        int width = (int)localSize.X, height = (int)localSize.Y;
        int inset = width / 160;
        const string overlay = "footer.overlay";
        string[] color = menu.Parts(overlay + ".col");
        var alpha = menu.Value(overlay + ".alpha") switch
        {
            null => new Vector2(255, 100),
            "" => Vector2.Zero,
            _ => menu.IntegerVector(overlay + ".alpha", new(0, 255))
        };
        var window = NeedsComputedDefault(overlay + ".window")
            ? new ScreenpackMenuWindow(0, height - 7, width, height)
            : Window(overlay + ".window");
        var rectangle = new ScreenpackFooterOverlay(
            PositiveSize(menu.IntegerVector(overlay + ".localcoord", Vector2.Zero), localSize),
            window,
            unchecked((byte)Component(color, 0, 0)), unchecked((byte)Component(color, 1, 0)),
            unchecked((byte)Component(color, 2, color.Length == 0 ? 64 : 0)),
            Alpha(alpha.X), Alpha(alpha.Y), menu.Integer(overlay + ".layerno", 0));

        string version = NeedsComputedDefault("footer.version.text")
            ? $"{DesktopStartup.ReleaseVersion} - {DesktopStartup.ReleaseBuildTime}"
            : menu.Value("footer.version.text") ?? "";

        return new(rectangle,
            Text("footer.title", menu.Value("footer.title.text") ?? "I.K.E.M.E.N. GO", 1, inset),
            Text("footer.info", menu.Value("footer.info.text") ?? "Press F1 or hold Menu for info", 0, width / 2),
            Text("footer.version", version, -1, width - 1 - inset));

        bool NeedsComputedDefault(string key) => compute && !motif.TryGetValue(TitleSection, key, out _);

        ScreenpackFooterText Text(string prefix, string content, int alignment, int x)
        {
            var font = new ScreenpackMenuFont(true, -1, "default-3x5.def", 0, alignment, 191, 191, 191, 255, -1);
            var style = ReadText(menu, files, prefix, localSize, defaultFont: font) with
            {
                Window = Window(prefix + ".window")
            };
            if (NeedsComputedDefault(prefix + ".offset")) style = style with { Offset = new(x, height) };
            if (menu.Value(prefix + ".scale") == "") style = style with { Scale = Vector2.Zero };
            return new(content, style);
        }

        ScreenpackMenuWindow? Window(string key)
        {
            string[] parts = menu.Parts(key);
            var bounds = new ScreenpackMenuWindow(Component(parts, 0, 0), Component(parts, 1, 0),
                Component(parts, 2, 0), Component(parts, 3, 0));
            return bounds == default ? null : bounds;
        }

        static int Component(string[] parts, int index, int fallback) =>
            index < parts.Length ? ParseInteger(parts[index], fallback) : fallback;
        static byte Alpha(float channel) => (byte)Math.Clamp(channel, 0, byte.MaxValue);
    }

    internal static ScreenpackMenuFont ReadFont(Settings menu, Settings files, string key)
    {
        string[] parts = menu.Parts(key);
        string selector = parts.Length == 0 ? "" : parts[0];
        int index = -1, defaultHeight = -1;
        string? file = null;
        if (int.TryParse(selector, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed))
        {
            index = parsed;
            if (index >= 0)
            {
                (file, defaultHeight) = FontSlot(files, index);
            }
        }
        else if (selector.Length != 0)
            file = FileReference(selector);

        int height = Get(7, -1);
        return new(menu.Contains(key), index, file, Get(1, 0), Get(2, 0), Get(3, 255), Get(4, 255), Get(5, 255),
            Get(6, 255), height == -1 ? defaultHeight : height);

        int Get(int i, int fallback) => i < parts.Length ? ParseInteger(parts[i], fallback) : fallback;
    }

    internal static (string? File, int Height) FontSlot(Settings files, int index)
    {
        string slot = $"font{index}";
        return (FileReference(files.Value(slot + ".font") ?? files.Value(slot)), files.Integer(slot + ".height", -1));
    }

    private static string? FileReference(string? value) => string.IsNullOrWhiteSpace(value)
        ? null : CharacterIni.Unquote(value.Trim(), files: true).Replace('\\', '/');

    internal static Vector2 PositiveSize(Vector2 size, Vector2 fallback) => size.X > 0 && size.Y > 0 ? size : fallback;

    private static int ParseInteger(string value, int fallback) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : fallback;

    internal sealed class Settings
    {
        private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);

        public Settings(DesktopConfiguration? defaults, DesktopConfiguration motif, string section, string language)
        {
            Apply(defaults, section);
            if (language.Length > 0) Apply(defaults, $"{language}.{section}");
            Apply(motif, section);
            if (language.Length > 0) Apply(motif, $"{language}.{section}");
        }

        internal Settings(IEnumerable<KeyValuePair<string, string>> fields)
        {
            foreach (var (key, value) in fields) values[key] = value;
        }

        public IEnumerable<string> Keys => values.Keys;
        public bool Contains(string key) => values.ContainsKey(key);
        public string? Value(string key) => values.GetValueOrDefault(key);
        public string[] Parts(string key) => Value(key)?.Split(',', StringSplitOptions.TrimEntries) ?? [];
        public int Integer(string key, int fallback) => ParseInteger(Value(key) ?? "", fallback);
        public bool Flag(string key) => Value(key)?.Trim() is "1" or "t" or "T" or "true" or "True" or "TRUE";

        public Vector2 IntegerVector(string key, Vector2 defaults)
        {
            var parts = Parts(key);
            return new(parts.Length > 0 ? ParseInteger(parts[0], (int)defaults.X) : defaults.X,
                parts.Length > 1 ? ParseInteger(parts[1], (int)defaults.Y) : defaults.Y);
        }

        public Vector2 Vector(string key, Vector2 defaults) => ParseVector(Value(key), defaults);

        internal static Vector2 ParseVector(string? value, Vector2 defaults)
        {
            string[] parts = value?.Split(',', StringSplitOptions.TrimEntries) ?? [];
            return new(Get(0, defaults.X), Get(1, defaults.Y));

            float Get(int index, float fallback) =>
                index < parts.Length && float.TryParse(parts[index], NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                    && float.IsFinite(number) ? number : fallback;
        }

        public ScreenpackMenuWindow? Window(string key)
        {
            var parts = Parts(key);
            if (parts.Length != 4) return null;
            return new(ParseInteger(parts[0], 0), ParseInteger(parts[1], 0),
                ParseInteger(parts[2], 0), ParseInteger(parts[3], 0));
        }

        private void Apply(DesktopConfiguration? source, string section)
        {
            if (source is null) return;
            foreach (var (key, value) in source.SectionEntries(section))
                values[key] = value;
        }
    }
}
