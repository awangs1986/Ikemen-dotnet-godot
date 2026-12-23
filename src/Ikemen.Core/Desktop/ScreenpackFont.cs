// Ikemen GO v1.0.0 font.go loadFntV2, LoadFntSff and TextWidth.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core;

public enum ScreenpackFontKind { Bitmap, TrueType }
public enum ScreenpackFontBank { Palette, Sprite }

/// <summary>A Screenpack font definition and its authored bitmap glyphs or TrueType data.</summary>
public sealed class ScreenpackFont
{
    private static readonly ConditionalWeakTable<DesktopStartupPlan, IReadOnlyDictionary<int, ScreenpackFont>> preparedSlots = new();
    private readonly IndexedSpriteArchive? sprites;
    private readonly LegacyScreenpackFont? legacy;
    private readonly int firstBitmapPalette;
    public ScreenpackFontKind Kind { get; }
    public ScreenpackFontBank BankType { get; }
    public (int X, int Y) Size { get; }
    public (int X, int Y) Spacing { get; }
    public (int X, int Y) Offset { get; }
    public int Colors { get; }
    public string DefinitionPath { get; }
    public string FilePath { get; }
    public ReadOnlyMemory<byte> TrueTypeData { get; }
    /// <summary>Whether a glyph archive or TrueType face was actually provided.</summary>
    public bool HasGlyphPayload { get; }

    private ScreenpackFont(string definition, string file, CharacterSection? properties, int heightOverride,
        byte[]? bytes, LegacyScreenpackFont? legacy = null)
    {
        DefinitionPath = definition;
        FilePath = file;
        this.legacy = legacy;
        HasGlyphPayload = bytes is not null || legacy is not null;
        Kind = Is(properties?.Get("type"), "truetype") ? ScreenpackFontKind.TrueType : ScreenpackFontKind.Bitmap;
        BankType = Is(properties?.Get("banktype"), "sprite") ? ScreenpackFontBank.Sprite : ScreenpackFontBank.Palette;
        Size = Pair(properties?.Get("size"), value => Math.Clamp(value, 0, ushort.MaxValue));
        Spacing = Pair(properties?.Get("spacing"));
        Offset = Pair(properties?.Get("offset"));
        Colors = properties is null ? 0 : Math.Clamp(
            CharacterIni.ReadInteger(properties.Get("colors")?.Text ?? ""), 1, byte.MaxValue);
        if (Kind == ScreenpackFontKind.TrueType && bytes is not null)
        {
            if (heightOverride != -1) Size = (Size.X, unchecked((ushort)heightOverride));
            TrueTypeData = bytes;
        }
        else if (bytes is not null && legacy is null)
        {
            sprites = IndexedSpriteArchive.Decode(bytes, file);
            firstBitmapPalette = sprites.Sprites.FirstOrDefault(sprite =>
                sprite.Group == 0 || BankType == ScreenpackFontBank.Sprite)?.PaletteIndex ?? 0;
        }
    }

    /// <summary>Load the font specified by the Screenpack's [Files] fontN and fontN.height fields.</summary>
    public static ScreenpackFont? Load(DesktopStartupPlan startup, int slot)
    {
        ArgumentNullException.ThrowIfNull(startup);
        return preparedSlots.TryGetValue(startup, out var slots) && slots.TryGetValue(slot, out var prepared)
            ? prepared : LoadDeclaredSlot(startup, slot);
    }

    /// <summary>Read authored motif slots before the title; retain their decoded data for this startup plan.</summary>
    public static void PreloadDeclared(DesktopStartupPlan startup, Action<string> warn)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(warn);
        _ = preparedSlots.GetValue(startup, plan =>
        {
            var slots = new Dictionary<int, ScreenpackFont>();
            var seen = new HashSet<int>();
            foreach (var (key, _) in plan.Motif.SectionEntries("Files").Concat(plan.Motif.SectionEntries($"{plan.Language}.Files")))
            {
                if (!key.StartsWith("font", StringComparison.OrdinalIgnoreCase) ||
                    !int.TryParse(key.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out var slot) ||
                    !seen.Add(slot))
                    continue;
                try
                {
                    if (LoadDeclaredSlot(plan, slot) is { } font) slots.Add(slot, font);
                }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException
                    or NotSupportedException or ArgumentException)
                {
                    // Go motif loading reports the font failure and retains the other authored slots.
                    warn($"{plan.MotifPath}: could not preload Screenpack font slot {slot}: {error.Message}");
                }
            }
            return slots;
        });
    }

    private static ScreenpackFont? LoadDeclaredSlot(DesktopStartupPlan startup, int slot)
    {
        string key = "font" + slot.ToString(CultureInfo.InvariantCulture);
        string reference = startup.Motif.GetValue($"{startup.Language}.Files", key);
        if (string.IsNullOrWhiteSpace(reference)) reference = startup.Motif.GetValue("Files", key);
        if (string.IsNullOrWhiteSpace(reference)) return null;
        string heightText = startup.Motif.GetValue($"{startup.Language}.Files", key + ".height");
        if (heightText.Length == 0) heightText = startup.Motif.GetValue("Files", key + ".height");
        int height = heightText.Length == 0 ? -1 : CharacterIni.ReadInteger(heightText);
        return Load(startup, reference, height);
    }

    /// <summary>Load a font DEF or FNT, with an optional TrueType raster height override.</summary>
    public static ScreenpackFont Load(DesktopStartupPlan startup, string fontDef, int height = -1)
    {
        ArgumentNullException.ThrowIfNull(startup);
        string path = Resolve(startup, fontDef)
            ?? throw new FileNotFoundException($"{startup.MotifPath}: font definition '{fontDef}' was not found.", fontDef);
        return LoadResolved(startup, path, height);
    }

    // Imported character fonts already have a path chosen in character scope.
    public static ScreenpackFont LoadResolved(DesktopStartupPlan startup, string path, int height) =>
        ReadResolved(startup, path, height, prepareFightSlot: false);

    internal static void PreloadFightSlot(DesktopStartupPlan startup, string path, int height) =>
        _ = ReadResolved(startup, path, height, prepareFightSlot: true);

    private static ScreenpackFont ReadResolved(DesktopStartupPlan startup, string path, int height, bool prepareFightSlot)
    {
        path = DesktopStartup.Slash(path);
        byte[] definition = DesktopMotifFile.Read(startup.ContentRoot, path);
        if (Path.GetExtension(path).Equals(".fnt", StringComparison.OrdinalIgnoreCase))
            return Reuse("classic", definition, _ =>
            {
                var legacy = LegacyScreenpackFont.Read(definition, path);
                return new(path, path, legacy.Definition, -1, [], legacy);
            });
        var sections = CharacterIni.Read(path, definition);
        var properties = sections.FirstOrDefault(section => section.Name == "def");
        var asset = properties?.Get("file");
        // A metadata-only definition loads a font with no glyphs. Only an
        // explicit, nonempty payload reference must resolve to a file.
        if (asset is null || string.IsNullOrWhiteSpace(NormalizeReference(asset.Text)))
            return new(path, path, properties, height, bytes: null);
        string? file = Resolve(startup, asset.Text, path);
        if (file is null && Is(properties?.Get("type"), "truetype"))
            file = InstalledScreenpackFont.Find(NormalizeReference(asset.Text));
        if (file is null)
            throw new FileNotFoundException($"{path}:{asset.Line}: font file '{asset.Text}' was not found.", asset.Text);
        var payload = DesktopMotifFile.Read(startup.ContentRoot, file);
        string variant = height.ToString(CultureInfo.InvariantCulture) + ":" + Path.GetFullPath(file, startup.ContentRoot);
        ScreenpackFont Decode(byte[] _) => new(path, file, properties, height, payload);
        if (!prepareFightSlot && !startup.BootFightMedia.Contains<ScreenpackFont>(startup.ContentRoot, path, variant))
            return Decode(definition);
        // Both the authored definition and its separate font payload must still match.
        var identity = new byte[64];
        _ = SHA256.HashData(definition, identity.AsSpan(0, 32));
        _ = SHA256.HashData(payload, identity.AsSpan(32));
        return Reuse(variant, identity, Decode);

        ScreenpackFont Reuse(string variant, byte[] bytes, Func<byte[], ScreenpackFont> decode) =>
            prepareFightSlot
                ? startup.BootFightMedia.Prepare(startup.ContentRoot, path, bytes, decode, variant)
                : startup.BootFightMedia.Read(startup.ContentRoot, path, bytes, decode, variant);
    }

    /// <summary>Look up an authored bitmap glyph. A space has an advance but no sprite.</summary>
    public IndexedSprite? FindGlyph(Rune character, int bank = 0)
    {
        if (character.Value == ' ') return null;
        if (legacy is not null)
            return BankType == ScreenpackFontBank.Sprite && bank != 0 ? null : legacy.FindGlyph(character.Value);
        if (character.Value > ushort.MaxValue) return null;
        return sprites?.Find(BankType == ScreenpackFontBank.Sprite ? bank : 0, character.Value);
    }

    public byte[] DecodeGlyph(IndexedSprite glyph, int bank = 0)
    {
        if (legacy is not null) return legacy.DecodeGlyph(glyph, BankType == ScreenpackFontBank.Sprite ? 0 : bank);
        if (sprites is null) throw new InvalidOperationException("This font has no bitmap glyph archive.");
        int palette = glyph.PaletteIndex;
        if (sprites.Version == 1)
        {
            palette = firstBitmapPalette;
        }
        else
        {
            if (BankType == ScreenpackFontBank.Sprite || bank < 0 || bank >= sprites.PaletteCount) bank = 0;
            var declared = sprites.FindPalette(0, bank);
            var fallback = sprites.FindPalette(0, 0);
            int depth = declared?.Colors switch { 256 => 8, 32 => 5, _ => 0 };
            if (depth == glyph.ColorDepth)
                palette = declared?.Index ?? fallback?.Index ?? 0;
        }
        return sprites.DecodeFontGlyph(glyph, palette);
    }

    public int GlyphAdvance(Rune character, int bank = 0) =>
        character.Value == ' ' ? Size.X : FindGlyph(character, bank)?.Width ?? 0;

    /// <summary>Measure an unscaled bitmap line, using rune order and excluding the final spacing.</summary>
    public int MeasureBitmap(string text, int bank = 0, int extraSpacing = 0)
    {
        if (Kind == ScreenpackFontKind.TrueType) throw new InvalidOperationException("TrueType text must be measured by the font renderer.");
        int width = 0, spacing = Spacing.X + extraSpacing, consumed = 0;
        foreach (var character in text.EnumerateRunes())
        {
            consumed += character.Utf16SequenceLength;
            int advance = GlyphAdvance(character, bank);
            if (advance + spacing <= 0) continue;
            width += advance;
            if (consumed < text.Length) width += spacing;
        }
        return width;
    }

    private static bool Is(IniValue? field, string expected) => field?.Text.Equals(expected, StringComparison.OrdinalIgnoreCase) == true;

    private static (int X, int Y) Pair(IniValue? field, Func<int, int>? convert = null)
    {
        if (field is null) return default;
        string[] values = field.Text.Split(',');
        int x = CharacterIni.ReadInteger(values[0]);
        int y = values.Length > 1 ? CharacterIni.ReadInteger(values[1]) : 0;
        return convert is null ? (x, y) : (convert(x), convert(y));
    }

    internal static string? ResolveDefinition(string root, string motif, string name) =>
        ScreenpackAssets.Search(root, name, "font/", motif, "", "data/");

    private static string NormalizeReference(string reference)
    {
        int comment = reference.IndexOf(';');
        return CharacterIni.Unquote((comment >= 0 ? reference[..comment] : reference).Trim(), files: true)
            .Replace('\\', '/');
    }

    private static string? Resolve(DesktopStartupPlan startup, string reference, string? fontDefinition = null)
    {
        string name = NormalizeReference(reference);
        if (name.Length == 0) return null;
        string motif = startup.MotifPath.Replace('\\', '/');
        // Each root tries the exact reference before its font/ directory.
        return fontDefinition is null
            ? ResolveDefinition(startup.ContentRoot, motif, name)
            : ScreenpackAssets.Search(startup.ContentRoot, name, "font/", fontDefinition, motif, "", "data/");
    }
}
