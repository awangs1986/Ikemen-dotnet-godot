// Ikemen GO v1.0.0 system.go Select.AddChar / Select.preloadCharAssets.
// See THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Runtime.CompilerServices;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core;

/// <summary>Loads selection visuals and key mapping from a character definition before any fight starts.</summary>
public sealed class SelectPortraits
{
    private static readonly string[] Buttons = ["a", "b", "c", "x", "y", "z", "a2", "b2", "c2", "x2", "y2", "z2"];
    // start.f_playWave's cursor key is scoped to a roster reference and the active game,
    // not a (possibly shared) DEF filename and not the motif bank. A missing pair is cached too.
    private sealed class CursorSounds : Dictionary<ScreenpackSoundCue, SoundEntry?> { }
    private static readonly ConditionalWeakTable<DesktopStartupPlan,
        ConditionalWeakTable<SelectRosterCharacter, CursorSounds>> cursorSounds = new();

    /// <summary>Resolves a character select or palette preview wave, only when requested.
    /// A positive scan limit stops at the first match; zero uses a full bank scan. The first
    /// result for a given character and cue wins, regardless of later scan limits.</summary>
    public static SoundEntry? GetCursorWave(DesktopStartupPlan startup, SelectRosterCharacter character,
        ScreenpackSoundCue cue, uint scanLimit = uint.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(startup);
        ArgumentNullException.ThrowIfNull(character);
        if (!cue.IsEnabled || character.DefinitionPath is not { Length: > 0 } definition) return null;
        var cache = cursorSounds.GetOrCreateValue(startup).GetValue(character, static _ => new());
        lock (cache)
        {
            if (cache.TryGetValue(cue, out var entry)) return entry;
            string root = startup.ContentRoot;
            definition = CursorAsset(root, definition);
            var files = FindSection(ReadSections(root, definition), startup.Language, "files");
            string name = ScreenpackAssets.NormalizeReference(files?.Get("sound")?.Text ?? "");
            if (name.Length == 0) return cache[cue] = null;
            if (Path.IsPathRooted(name) || name.Contains(':') || name.Split('/').Contains(".."))
                throw new InvalidDataException($"{definition}: expected a relative character sound path.");
            string path = ScreenpackAssets.BesideDefinition(definition, name);
            string resolved = CursorAsset(root, path);
            return cache[cue] = SoundBank.ReadSelectionWave(resolved, DesktopMotifFile.Read(root, resolved),
                cue.Group, cue.Number, scanLimit);
        }
    }


    // Only read game-local loose files or archive members. Check the physical archive before
    // Find opens it, including case-folded lookups. Do not follow links out of a roster tree.
    private static string CursorAsset(string root, string path)
    {
        path = path.Replace('\\', '/');
        if (Path.IsPathRooted(path) || path.Contains(':') || path.Split('/').Contains(".."))
            throw new InvalidDataException("Expected a game-local selection asset.");
        int separator = DesktopMotifFile.ArchiveSeparator(path);
        string outer = separator < 0 ? path : path[..separator];
        string found = DesktopStartup.ExistingFile(root, outer)
            ?? throw new FileNotFoundException($"Missing selection asset '{outer}'.", outer);
        string current = root;
        foreach (string part in found.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, part);
            if ((File.GetAttributes(current) & (FileAttributes.ReparsePoint | FileAttributes.Device)) != 0)
                throw new InvalidDataException("Expected a regular selection asset.");
        }
        return separator < 0 ? found : DesktopMotifFile.Find(root, found + path[separator..])
            ?? throw new FileNotFoundException($"Missing selection asset '{path}'.", path);
    }
    private readonly int[] paletteMap;
    private readonly Lazy<(AirActionTable? Actions, Vector2 Scale)> animation;
    private readonly Lazy<IndexedSpriteArchive?> preview;
    public IndexedSpriteArchive? Sprites { get; }
    public IReadOnlyList<int> AvailablePalettes { get; }
    internal IReadOnlyList<int> DefaultPalettes { get; }
    public int LocalWidth { get; }
    public float PortraitScale { get; }
    public AirActionTable? Actions => animation.Value.Actions;
    public Vector2 AnimationScale => animation.Value.Scale;

    public bool HasAction(int number) => Actions?.Find(number) is { Elements.Count: > 0 };

    /// <summary>Returns the authored UI duration of a character portrait action.</summary>
    public int AnimationLength(int number) => Actions?.Find(number)?.CreateCursor().PlaybackLength ?? 0;

    private SelectPortraits(IndexedSpriteArchive? sprites, int[] paletteMap, int[] availablePalettes, int[] defaultPalettes,
        int localWidth, float portraitScale, Lazy<(AirActionTable? Actions, Vector2 Scale)> animation,
        Func<IndexedSpriteArchive?> loadPreview)
    {
        Sprites = sprites;
        this.paletteMap = paletteMap;
        AvailablePalettes = Array.AsReadOnly(availablePalettes);
        DefaultPalettes = Array.AsReadOnly(defaultPalettes);
        LocalWidth = localWidth;
        PortraitScale = portraitScale;
        this.animation = animation;
        preview = new(loadPreview);
    }

    /// <summary>Uses palette-aware preload rules when the motif applies a character palette.</summary>
    public IndexedSpriteArchive? GetPreviewArchive(bool applyPalette) => applyPalette ? preview.Value : Sprites;

    public static SelectPortraits Load(DesktopStartupPlan startup, string characterDefinition) =>
        Load(startup, characterDefinition, includeArtwork: true);

    internal static SelectPortraits LoadPreview(DesktopStartupPlan startup, string characterDefinition,
        ScreenpackPreviewArtwork artwork, CharacterSection[]? sections = null) =>
        Load(startup, characterDefinition, includeArtwork: true, artwork, strictPreload: true, sections);

    // Check declared paths before a deferred startup publishes the title. Keep actual decode on the worker.
    internal static CharacterSection[] PreparePreview(DesktopStartupPlan startup, string characterDefinition)
    {
        string definition = characterDefinition.Replace('\\', '/');
        string root = startup.ContentRoot;
        var sections = ReadSections(root, definition);
        var files = FindSection(sections, startup.Language, "files");
        _ = FindPreviewReference(root, definition, files?.Get("anim"), allowData: false);
        if (FindPreloadSprite(root, definition) is null)
            _ = FindPreviewReference(root, definition, files?.Get("sprite"), allowData: true);
        return sections;
    }

    /// <summary>Reads the palette slots known before the worker finishes the character's sprite archive.</summary>
    public static SelectPortraits LoadDeclaredPalettes(DesktopStartupPlan startup, string characterDefinition) =>
        Load(startup, characterDefinition, includeArtwork: false);

    private static SelectPortraits Load(DesktopStartupPlan startup, string characterDefinition, bool includeArtwork,
        ScreenpackPreviewArtwork? artwork = null, bool strictPreload = false, CharacterSection[]? prepared = null)
    {
        string definition = characterDefinition.Replace('\\', '/');
        string root = startup.ContentRoot;
        var sections = prepared ?? ReadSections(root, definition);
        var files = LocalSection("files");
        var info = LocalSection("info");
        var palette = LocalSection("palette ", "keymap");
        int limit = Math.Clamp(startup.Configuration.GetInt("Config", "PaletteMax"), 0, ushort.MaxValue);
        var keymap = Buttons.Select((key, index) =>
        {
            int mapped = palette?.Get(key) is { } field ? CharacterIni.ReadInteger(field.Text) : index + 1;
            return mapped >= 1 && mapped <= limit ? mapped : 1;
        }).ToArray();

        int declaredWidth = CharacterIni.ReadInteger(info?.Get("localcoord")?.Text.Split(',', 2)[0] ?? "");
        int localWidth = declaredWidth > 0 ? declaredWidth : 320;
        var animation = new Lazy<(AirActionTable? Actions, Vector2 Scale)>(
            includeArtwork ? LoadAnimation : () => (null, Vector2.One));
        IndexedSpriteArchive? archive = null;
        if (includeArtwork)
        {
            // Select.AddChar first uses the CNS metadata and AIR table to prepare the sprite preload.
            var animationTable = animation.Value.Actions;
            var selectedArtwork = artwork?.ResolveSprites(animationTable);
            var path = FindPreloadSprite(root, definition) ?? PreviewReference("sprite", allowData: true);
            if (path is not null)
                archive = IndexedSpriteArchive.Decode(DesktopMotifFile.Read(root, path), path, selectedArtwork,
                    character: true);
        }
        var paletteFiles = CharacterPaletteFiles.Entries(files, limit).ToArray();
        var declaredSlots = paletteFiles.Select(entry => entry.Slot);
        var embeddedSlots = archive?.EmbeddedPaletteSlots ?? Enumerable.Empty<int>();
        // Select.AddChar advertises declared ACT slots before loading their bytes.
        var available = declaredSlots.Concat(embeddedSlots.Where(slot => slot <= limit)).Distinct().Order().ToArray();
        float portraitScale = Number(info?.Get("portraitscale"), 1);
        var defaults = ReadDefaultPalettes(info?.Get("pal.defaults")?.Text, available.Length);
        return new(archive, keymap, available.Length == 0 ? [1] : available, defaults, localWidth, portraitScale, animation,
            () => archive?.CreateCharacterPreview(LoadPaletteFiles()));

        IEnumerable<(int Slot, byte[] Data)> LoadPaletteFiles()
        {
            foreach (var (slot, value) in paletteFiles)
                if (CharacterPaletteFiles.Read(root, definition, value.Text).Bytes is { } bytes)
                    yield return (slot, bytes);
        }

        CharacterSection? LocalSection(string name, string? subnamePrefix = null) =>
            FindSection(sections, startup.Language, name, subnamePrefix);

        string? FileReference(string key) => files?.Get(key) is { } reference
            ? ScreenpackAssets.ResolveBeside(root, definition, reference.Text) : null;

        string? PreviewReference(string key, bool allowData) => strictPreload
            ? FindPreviewReference(root, definition, files?.Get(key), allowData) : FileReference(key);

        (AirActionTable? Actions, Vector2 Scale) LoadAnimation()
        {
            var size = FileReference("cns") is { } cns
                ? CharacterIni.Read(cns, DesktopMotifFile.Read(root, cns)).FirstOrDefault(section => section.Name == "size")
                : null;
            if (PreviewReference("anim", allowData: false) is not { } air) return (null, Vector2.One);
            var table = AirActionTable.Read(air, DesktopMotifFile.Read(root, air));
            if (size is null) return (table, Vector2.One);
            float fallback = 320f / localWidth;
            return (table, new(Number(size.Get("xscale"), fallback), Number(size.Get("yscale"), fallback)));
        }
    }

    private static CharacterSection[] ReadSections(string root, string definition) =>
        CharacterIni.Read(definition, DesktopMotifFile.Read(root, definition)).ToArray();

    private static CharacterSection? FindSection(CharacterSection[] sections, string language, string name,
        string? subnamePrefix = null)
    {
        var relevant = sections.Where(section => subnamePrefix is null ||
            section.Subname.StartsWith(subnamePrefix, StringComparison.Ordinal));
        return relevant.FirstOrDefault(section => section.Name == $"{language}.{name}")
            ?? relevant.FirstOrDefault(section => section.Name == name);
    }

    private static string? FindPreloadSprite(string root, string definition) =>
        DesktopMotifFile.Find(root, Path.ChangeExtension(definition, null) + "_preload.sff");

    private static string? FindPreviewReference(string root, string definition, IniValue? reference, bool allowData)
    {
        if (reference is null) return null;
        int comment = reference.Text.IndexOf(';');
        string name = CharacterIni.Unquote((comment < 0 ? reference.Text : reference.Text[..comment]).Trim(), files: true)
            .Replace('\\', '/');
        if (name.Length == 0) return null;
        // Unlike the actual battle loader, menu AIR previews do not fall back to data/.
        var path = allowData ? ScreenpackAssets.Search(root, name, "", definition, "", "data/")
            : ScreenpackAssets.Search(root, name, "", definition, "");
        return path ?? throw new FileNotFoundException(
            $"Failed to preload {definition}: {reference.Key} references '{name}' at line {reference.Line}.", name);
    }

    /// <summary>Maps the one-based selection button to the character's palette slot.</summary>
    public int PaletteForButton(int button) =>
        button >= 1 && button <= paletteMap.Length ? paletteMap[button - 1] : 1;

    /// <summary>Resolves a direct button palette already used by another member of the same team.</summary>
    public int ResolveDirectTeamPalette(int mapped, IReadOnlySet<int> used)
    {
        if (!used.Contains(mapped)) return mapped;

        // start.f_selectPal cycles the six primary slots unless the character
        // declares extended defaults or the button explicitly selected the second bank.
        var extended = DefaultPalettes.Where(palette => palette > 6).Distinct().Order().ToArray();
        int[] cycle = extended.Length > 0
            ? Enumerable.Range(1, 6).Concat(extended).ToArray()
            : Enumerable.Range(1, mapped > 6 ? 12 : 6).ToArray();
        int index = Math.Max(0, Array.IndexOf(cycle, mapped));
        for (int offset = 1; offset <= cycle.Length; offset++)
        {
            int candidate = cycle[(index + offset) % cycle.Length];
            if (AvailablePalettes.Contains(candidate) && !used.Contains(candidate)) return candidate;
        }

        // The final select-menu conflict check then tries the remaining validated slots.
        return AvailablePalettes.Where(palette => palette > mapped)
            .Concat(AvailablePalettes.Where(palette => palette < mapped))
            .FirstOrDefault(palette => !used.Contains(palette), mapped);
    }

    private static int[] ReadDefaultPalettes(string? text, int paletteCount)
    {
        var defaults = new List<int>();
        foreach (string part in (text ?? "").Split(','))
        {
            string term = part.TrimStart();
            int value = CharacterIni.ReadInteger(term);
            // getCharInfo keeps the declared order and bounds defaults by the list length.
            if (value > 0 && value <= paletteCount) defaults.Add(value);
            if (term.Any(char.IsWhiteSpace)) break;
        }
        return defaults.Count == 0 ? [1] : defaults.ToArray();
    }

    private static float Number(IniValue? field, float fallback) =>
        float.TryParse(field?.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out float number) && float.IsFinite(number)
            ? number : fallback;
}
