using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace Ikemen.Core.Content;

// Ikemen GO v1.0.0 system.go Loader.loadCharacter, char.go Char.load and compiler.go CharCompiler.Compile.
public sealed class CharacterPackageImporter(string gameRoot, string definition, string? config = null,
    string? motifDefinition = null, string? fightDefinition = null)
{
    private readonly CharacterFileSearch search = new(gameRoot);
    private readonly CharacterImportSettings? sessionSettings;
    private readonly object gate = new();
    private volatile CharacterPackage? current;
    public CharacterPackage? Current => current;

    internal CharacterPackageImporter(string root, string definition, CharacterImportSettings sessionSettings)
        : this(root, definition) => this.sessionSettings = sessionSettings;

    public CharacterPackage Reload()
    {
        lock (gate)
        {
            CharacterPackage next = Load();
            current = next;
            return next;
        }
    }

    private CharacterPackage Load()
    {
        string? error = null;
        string? defPath = search.Find(definition, new[] { "" }, out error);
        if (defPath?.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) == true)
            defPath = DesktopMotifFile.FindArchiveDefinition(search.Root, defPath, out error);
        if (defPath is null)
            throw new CharacterImportException(new("", definition, 0, "def", definition, error ?? "Character definition not found."));
        string def = search.Relative(defPath);
        byte[] bytes = search.ReadBytes(defPath);
        var sections = CharacterIni.Read(def, bytes);
        var settings = sessionSettings ?? CharacterImportSettings.Read(search, config, motifDefinition, fightDefinition);
        var baseFiles = sections.FirstOrDefault(s => s.Name == "files");
        var files = sections.FirstOrDefault(s => s.Name == settings.Language + ".files") ?? baseFiles;
        CharacterSection? info = null;
        int[] coord = { 320, 240 };
        float portraitScale = 1;
        foreach (var section in sections)
        {
            bool localized = section.Name == settings.Language + ".info";
            if (!localized && (section.Name != "info" || info is not null)) continue;
            info = section;
            if (section.Get("localcoord") is IniValue value)
            {
                string[] parts = value.Text.Split(',');
                for (int i = 0; i < Math.Min(2, parts.Length); i++)
                    if (parts[i].Trim().Length > 0) coord[i] = CharacterIni.ReadInteger(parts[i]);
                if (coord[0] > 0) portraitScale = 320f / coord[0];
            }
            if (float.TryParse(section.Get("portraitscale")?.Text, NumberStyles.Float, CultureInfo.InvariantCulture,
                out float authoredScale) && float.IsFinite(authoredScale)) portraitScale = authoredScale;
            if (localized) break;
        }
        string name = CharacterIni.Unquote(info?.Get("name")?.Text ?? "", false);
        string displayName = CharacterIni.Unquote(info?.Get("displayname")?.Text ?? name, false);
        string author = CharacterIni.Unquote(info?.Get("author")?.Text ?? "", false);

        // Char.load overlays the first localized [Map] reached, then ignores further map sections.
        var maps = new Dictionary<string, string>(StringComparer.Ordinal);
        bool baseMapRead = false;
        foreach (var section in sections)
        {
            bool localized = section.Name == settings.Language + ".map";
            if (!localized && (section.Name != "map" || baseMapRead)) continue;
            foreach (var value in section.Values.Values) maps[value.Key] = value.Text;
            if (localized) break;
            baseMapRead = true;
        }

        var selectionReads = new List<CharacterDependency>();
        var dependencies = new List<CharacterDependency>();
        var warnings = new List<CharacterDiagnostic>();
        string charDir = Path.GetDirectoryName(defPath)!;
        string[] characterRoots = { charDir, "", "data" };
        string[] stateRoots = { charDir, "", settings.MotifDirectory, "data" };
        string[] commonRoots = { charDir, settings.MotifDirectory, settings.FightDirectory, "", "data" };

        string? Read(IniValue? value, CharacterResourceKind kind, string[] roots, string? searchFor = null,
            bool state = false, bool optional = false, bool selection = false)
        {
            if (value is null || value.Text.Length == 0) return null;
            string reference = searchFor ?? value.Text;
            var resource = search.Read(reference, roots);
            string unquoted = CharacterIni.Unquote(reference, true);
            if (resource.Error is not null && state && !unquoted.EndsWith(".zss", StringComparison.OrdinalIgnoreCase))
            {
                var alternate = search.Read(unquoted + ".zss", roots);
                if (alternate.Error is null) resource = alternate;
            }
            if (resource.Error is not null)
            {
                var diagnostic = new CharacterDiagnostic(name, value.Source, value.Line, value.Key, value.Text, resource.Error);
                if (!optional) throw new CharacterImportException(diagnostic);
                warnings.Add(diagnostic);
                return null;
            }
            (selection ? selectionReads : dependencies).Add(new(kind, value.Key, value.Source, value.Line,
                value.Text, resource.Path!, resource.Digest!));
            return resource.Path;
        }

        // Select.AddChar reads the CNS metadata. With immediate preloading, Select.preloadCharAssets
        // resolves AIR from the DEF and game root, and uses the optional <character>_preload.sff.
        Read(files?.Get("cns"), CharacterResourceKind.Constants, characterRoots, optional: true, selection: true);
        if (settings.BootLoadingMode <= 0)
        {
            Read(files?.Get("anim"), CharacterResourceKind.Animation, new[] { charDir }, selection: true);
            string preload = Path.ChangeExtension(def, null) + "_preload.sff";
            IniValue? sprite = search.Find(preload, new[] { "" }) is null ? files?.Get("sprite")
                : new IniValue("preload.sff", preload, def, 0);
            Read(sprite, CharacterResourceKind.Sprites, characterRoots, selection: true);
        }

        // Char.load gets command-list text from the same active [Files] section as
        // sprites and sound, not the base-only section used by the state compiler.
        bool primaryMoveListLoaded = false;
        foreach (var field in CharacterMoveLists.Entries(files))
        {
            if (field.Key == "movelist0" && primaryMoveListLoaded) continue;
            bool loaded = Read(field, CharacterResourceKind.MoveList, characterRoots, optional: true) is not null;
            if (field.Key == "movelist") primaryMoveListLoaded = loaded;
        }

        foreach (var value in settings.Common("const")) Read(value, CharacterResourceKind.CommonConstants, commonRoots);
        Read(files?.Get("cns"), CharacterResourceKind.Constants, characterRoots);
        Read(files?.Get("sprite"), CharacterResourceKind.Sprites, characterRoots);
        Read(files?.Get("anim"), CharacterResourceKind.Animation, characterRoots);
        foreach (var value in settings.Common("air")) Read(value, CharacterResourceKind.CommonAnimation, commonRoots);
        // The pinned Char.load continues when the SND callback fails.
        Read(files?.Get("sound"), CharacterResourceKind.Sound, characterRoots, optional: true);
        var shaderSection = sections.FirstOrDefault(section => section.Name == settings.Language + ".shaders")
            ?? sections.FirstOrDefault(section => section.Name == "shaders");
        if (shaderSection is not null)
            foreach (var shader in shaderSection.Values.Values)
                Read(shader, CharacterResourceKind.SpriteShader, characterRoots, optional: true);

        var command = baseFiles?.Get("cmd");
        string? resolvedCmd = Read(command, CharacterResourceKind.Commands, characterRoots);
        foreach (var value in settings.Common("cmd")) Read(value, CharacterResourceKind.CommonCommands, commonRoots);
        if (baseFiles is not null)
            foreach (var value in baseFiles.Values.Values.Where(v => CharacterImportSettings.NumberedKey(v.Key, "st"))
                .OrderBy(v => CharacterIni.ReadInteger(v.Key[2..])))
                Read(value, CharacterResourceKind.States, stateRoots, state: true);
        Read(command, CharacterResourceKind.CommandStates, stateRoots, searchFor: resolvedCmd, state: true);
        Read(baseFiles?.Get("stcommon"), CharacterResourceKind.CommonStates, stateRoots, state: true);
        foreach (var value in settings.Common("states"))
            Read(value, CharacterResourceKind.CommonStates, commonRoots, state: true);

        // Char.load and Char.loadFx walk the base Files and then the first localized
        // Files in source order. A localized-first section suppresses a later base;
        // a localized height can reuse a base path and FX lists are additive.
        var fightEffectFiles = new List<IniValue>();
        var fontFields = new Dictionary<int, (IniValue? Path, int Height)>();
        var fonts = new Dictionary<int, (string Path, int Height)>();
        foreach (var section in sections)
        {
            if (section != baseFiles && section != files) continue;
            if (section.Get("fx") is { } effects)
                foreach (var entry in effects.Text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                    fightEffectFiles.Add(effects with { Text = entry });
            foreach (var value in section.Values.Values)
            {
                const string prefix = "font";
                if (!value.Key.StartsWith(prefix, StringComparison.Ordinal)) continue;
                var tail = value.Key.AsSpan(prefix.Length);
                int digits = 0;
                while (digits < tail.Length && char.IsAsciiDigit(tail[digits])) digits++;
                if (digits == 0 || !int.TryParse(tail[..digits], NumberStyles.None, CultureInfo.InvariantCulture, out int slot))
                    continue;

                var spec = fontFields.GetValueOrDefault(slot);
                if (digits == tail.Length) spec.Path = value;
                else if (tail[digits..].SequenceEqual(".height")) spec.Height = CharacterIni.ReadInteger(value.Text);
                else continue;
                fontFields[slot] = spec;
            }
            if (section == files) break;
        }
        foreach (var (slot, spec) in fontFields.OrderBy(pair => pair.Key))
        {
            if (spec.Path is not { Text.Length: > 0 } value) continue;
            string nameInDef = CharacterIni.Unquote(value.Text.Trim(), files: true).Replace('\\', '/');
            string? resolved = ScreenpackAssets.Search(search.Root, nameInDef, "font/", def, "", "data/");
            if (resolved is null)
            {
                warnings.Add(new(name, value.Source, value.Line, value.Key, value.Text, "Character font definition not found."));
                continue;
            }
            string physical = DesktopStartup.PhysicalPath(search.Root, resolved);
            string? imported = Read(value, CharacterResourceKind.Font, [""], searchFor: physical, optional: true);
            if (imported is not null) fonts[slot] = (imported, spec.Height == 0 ? -1 : spec.Height);
        }

        // External ACT selection belongs after the character script inputs. The battle uses
        // these recorded identities when applying palettes after loading the fighter.
        foreach (var (_, value) in CharacterPaletteFiles.Entries(files, settings.PaletteLimit))
        {
            var (path, paletteBytes, paletteError) = CharacterPaletteFiles.Read(search.Root, def, value.Text);
            if (path is null || paletteBytes is null)
            {
                warnings.Add(new(name, value.Source, value.Line, value.Key, value.Text, paletteError ?? "Palette unavailable."));
                continue;
            }
            dependencies.Add(new(CharacterResourceKind.Palette, value.Key, value.Source, value.Line, value.Text, path,
                Convert.ToHexString(SHA256.HashData(paletteBytes)).ToLowerInvariant()));
        }

        return new(def, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), name, displayName,
            author, Array.AsReadOnly(coord), selectionReads.AsReadOnly(), dependencies.AsReadOnly(), warnings.AsReadOnly())
            {
                ConfigurationHashes = settings.SourceHashes, MapDefaults = maps,
                FightEffectFiles = fightEffectFiles.AsReadOnly(),
                RollbackNameBytes = info?.NameBytes ?? "",
                Language = settings.Language, ScriptOptions = settings.ScriptOptions, Fonts = fonts,
                LifebarName = CharacterIni.Unquote(info?.Get("lifebarname")?.Text ?? displayName, false),
                PortraitScale = portraitScale,
            };
    }
}
