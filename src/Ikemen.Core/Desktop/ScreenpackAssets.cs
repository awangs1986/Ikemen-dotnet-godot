// Ikemen GO src/motif.go FilesProperties lookup and common.go SearchFile.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Ikemen.Core.Animation;
using Ikemen.Core.Audio;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.Sprites;

namespace Ikemen.Core;

/// <summary>Resolve content references relative to the selected screenpack's definition.</summary>
public sealed class ScreenpackAssets(DesktopStartupPlan startup)
{
    private readonly string definition = startup.MotifPath.Replace('\\', '/');
    private readonly Dictionary<string, IndexedSpriteArchive> spriteArchives = new(StringComparer.Ordinal);

    // Storyboards can reference the complete title SFF again while the title still owns it.
    // Neither this index nor its entries may keep a session or its decoded pixels alive.
    private sealed record SharedSprites(byte[] Digest, WeakReference<IndexedSpriteArchive> Archive);
    private static readonly ConditionalWeakTable<DesktopStartupPlan, Dictionary<string, SharedSprites>> sharedSprites = new();

    public DesktopStartupPlan Startup => startup;

    public string? Resolve(string reference) => ResolveBeside(startup.ContentRoot, definition, reference);

    internal static string? ResolveBeside(string root, string definition, string reference, string fallbackDirectory = "")
    {
        string name = NormalizeReference(reference);
        return name.Length == 0 ? null : Search(root, name, fallbackDirectory, definition, "", "data/");
    }

    internal static string NormalizeReference(string reference)
    {
        int comment = reference.IndexOf(';');
        return CharacterIni.Unquote((comment < 0 ? reference : reference[..comment]).Trim(), files: true)
            .Replace('\\', '/');
    }

    internal static string? Search(string root, string name, string fallbackDirectory, params string[] contexts)
    {
        if ((Path.IsPathFullyQualified(name) || DesktopMotifFile.ArchiveSeparator(name) >= 0)
            && DesktopMotifFile.Find(root, name) is { } direct) return direct;
        foreach (string context in contexts)
        {
            if (DesktopMotifFile.Find(root, Beside(context, name)) is { } found) return found;
            if (fallbackDirectory.Length != 0 && !name.StartsWith(fallbackDirectory, StringComparison.OrdinalIgnoreCase)
                && DesktopMotifFile.Find(root, Beside(context, fallbackDirectory + name)) is { } fallback) return fallback;
        }
        return null;

        static string Beside(string context, string reference) => context.Length == 0 || context.EndsWith('/')
            ? context + reference
            : DesktopMotifFile.ArchiveSeparator(context) >= 0
                ? BesideDefinition(context, reference)
                : JoinLooseSearchPath(Path.GetDirectoryName(context) ?? "", reference);
    }

    public byte[] Read(string reference)
    {
        string path = RequirePath(reference);
        return ReadResolved(path);
    }

    public byte[] ReadResolved(string path) => DesktopMotifFile.Read(startup.ContentRoot, path);

    /// <summary>Reads a dependency beside the resource which declared it, including entries in the same archive.</summary>
    public byte[] ReadBeside(string origin, string reference)
    {
        string root = startup.ContentRoot;
        string path = DesktopMotifFile.Find(root, BesideDefinition(origin, reference)) ?? Resolve(reference)
            ?? throw new FileNotFoundException($"{origin}: resource '{reference}' was not found.", reference);
        return ReadResolved(path);
    }

    public IndexedSpriteArchive? LoadSprites(string section = "Files", string key = "spr")
    {
        string reference = startup.Motif.GetValue(section, key);
        return string.IsNullOrWhiteSpace(reference) ? null : DecodeSpriteArchive(RequirePath(reference));
    }

    /// <summary>Reads and retains the decoded sprite bank for this Screenpack instance.</summary>
    public IndexedSpriteArchive ReadSpriteArchive(string reference) => ReadResolvedSpriteArchive(RequirePath(reference));

    /// <summary>Reads an archive whose path has already been resolved against its own DEF.</summary>
    public IndexedSpriteArchive ReadResolvedSpriteArchive(string path)
    {
        lock (spriteArchives)
        {
            if (!spriteArchives.TryGetValue(path, out var archive))
            {
                byte[] bytes = DesktopMotifFile.Read(startup.ContentRoot, path);
                archive = IndexedSpriteArchive.Decode(bytes, path);
                spriteArchives.Add(path, archive);
                var loaded = sharedSprites.GetValue(startup, static _ => new(StringComparer.Ordinal));
                var entry = new SharedSprites(SHA256.HashData(bytes), new(archive));
                lock (loaded) loaded[path] = entry;
            }
            return archive;
        }
    }

    internal static IndexedSpriteArchive ReadStoryboardSprites(DesktopStartupPlan startup, string path)
    {
        // Preserve file removal, replacement, and malformed-content diagnostics. Only reuse an
        // unmodified full decode from this exact startup and resolved path, never a character bank.
        byte[] bytes = DesktopMotifFile.Read(startup.ContentRoot, path);
        if (sharedSprites.TryGetValue(startup, out var loaded))
        {
            SharedSprites? entry;
            lock (loaded) loaded.TryGetValue(path, out entry);
            if (entry is not null && entry.Archive.TryGetTarget(out var archive)
                && SHA256.HashData(bytes).AsSpan().SequenceEqual(entry.Digest))
                return archive;
        }
        return IndexedSpriteArchive.Decode(bytes, path);
    }

    private IndexedSpriteArchive DecodeSpriteArchive(string path) =>
        IndexedSpriteArchive.Decode(DesktopMotifFile.Read(startup.ContentRoot, path), path);

    /// <summary>Opens the required fight DEF and declared common sound bank before registering a desktop roster.</summary>
    public string ReadStartupFightDefinition()
    {
        string path = ResolveFightDefinition(startup, startup.CommandLine.GetValueOrDefault("-fight"), early: false);
        var definition = CharacterIni.Read(path, ReadResolved(path));
        var files = definition.FirstOrDefault(section => section.Name == "files");
        // Preserve the authored fight-screen media boot order, while retaining the decoded data for use by a match.
        _ = OptionalFightAsset.Read(FightField("sff"), sprite =>
            Prepare(sprite, bytes => IndexedSpriteArchive.Decode(bytes, sprite)));
        _ = OptionalFightAsset.Read(FightField("snd"), snd =>
            Prepare(snd, bytes => SoundBank.Read(snd, bytes)));
        _ = OptionalFightAsset.Read(FightField("fightfx.sff"), sprite =>
            Prepare(sprite, bytes => IndexedSpriteArchive.Decode(bytes, sprite)));
        _ = OptionalFightAsset.Read(FightField("fightfx.air"), air =>
            Prepare(air, bytes => AirActionTable.Read(air, bytes)));

        // The fixed Go [Files] loader propagates common.snd errors, unlike some optional HUD artwork.
        var common = files?.Get("common.snd");
        if (common is not null)
        {
            string reference = CharacterIni.Unquote(common.Text, files: true).Replace('\\', '/');
            if (reference.Length != 0)
            {
                string selected = Search(startup.ContentRoot, reference, "", path, startup.MotifPath, "", "data/")
                    ?? throw new FileNotFoundException(
                        $"{path}:{common.Line}: required fight sound bank '{reference}' was not found.", reference);
                _ = Prepare(selected, bytes => SoundBank.Read(selected, bytes));
            }
        }
        // Numbered effect packs propagate definition and companion errors at the startup boundary.
        var prefixes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 1; i <= 3; i++)
        {
            if (files?.Get($"fx{i}") is not { } setting) continue;
            var pack = FightEffectSource.Read(startup.ContentRoot, path, startup.MotifPath, setting, ReadResolved, name => name);
            if (pack is null || !prefixes.Add(pack.Prefix)) continue;
            _ = pack.ReadOptionalArt("sff", sprite => Prepare(sprite, bytes => IndexedSpriteArchive.Decode(bytes, sprite)));
            _ = pack.ReadOptionalArt("air", air => Prepare(air, bytes => AirActionTable.Read(air, bytes)));
            if (pack.Resolve("snd") is { } snd) _ = Prepare(snd, bytes => SoundBank.Read(snd, bytes));
        }
        // Fight-screen fonts are loaded after the declared fight media, before roster registration.
        if (files is not null)
            foreach (var (key, field) in files.Values)
            {
                if (!key.StartsWith("font", StringComparison.Ordinal) ||
                    !int.TryParse(key.AsSpan(4), NumberStyles.None, CultureInfo.InvariantCulture, out _))
                    continue;
                string name = CharacterIni.Unquote(field.Text, files: true).Replace('\\', '/');
                if (name.Length == 0) continue;
                int height = CharacterIni.ReadInteger(files.Get(key + ".height")?.Text ?? "");
                var font = Search(startup.ContentRoot, name, "font/", path, startup.MotifPath, "", "data/");
                _ = OptionalFightAsset.Read(font, source =>
                {
                    ScreenpackFont.PreloadFightSlot(startup, Path.GetFullPath(source, startup.ContentRoot), height == 0 ? -1 : height);
                    return source;
                });
            }
        return path;

        string? FightField(string key)
        {
            if (files?.Get(key) is not { Text.Length: > 0 } field) return null;
            string reference = CharacterIni.Unquote(field.Text, files: true).Replace('\\', '/');
            return reference.Length == 0 ? null : Search(startup.ContentRoot, reference, "", path, startup.MotifPath, "", "data/");
        }

        T Prepare<T>(string name, Func<byte[], T> decode) where T : class =>
            startup.BootFightMedia.Prepare(startup.ContentRoot, name, ReadResolved(name), decode);
    }

    internal static string ResolveFightDefinition(DesktopStartupPlan startup, string? requested, bool early)
    {
        string motifPath = startup.MotifPath;
        string fight;
        if (requested is not null)
        {
            fight = requested;
            // An explicit override in the early quick-match branch runs before motif loading.
            if (early) motifPath = "";
        }
        else
        {
            fight = early ? "" : startup.Motif.GetValue($"{startup.Language}.Files", "fight");
            if (fight.Length == 0) fight = startup.Motif.GetValue("Files", "fight");
        }
        if (fight.Length == 0) fight = "fight.def";
        return ResolveBeside(startup.ContentRoot, motifPath, fight)
            ?? throw new FileNotFoundException($"Fight screen '{fight}' was not found.", fight);
    }

    public SoundBank? LoadSounds()
    {
        string reference = startup.Motif.GetValue("Files", "snd");
        if (string.IsNullOrWhiteSpace(reference)) return null;
        string path = RequirePath(reference);
        return SoundBank.Read(path, DesktopMotifFile.Read(startup.ContentRoot, path));
    }

    internal string RequirePath(string reference) => Resolve(reference)
        ?? throw new FileNotFoundException($"{definition}: screenpack asset '{reference}' was not found.", reference);

    // After a direct absolute miss, Go filepath.Join("context", "/asset") keeps the
    // context on POSIX. Path.Combine would discard it and retry the same missing path.
    internal static string JoinLooseSearchPath(string directory, string name) =>
        Path.Combine(directory, !OperatingSystem.IsWindows() && directory.Length != 0 ? name.TrimStart('/') : name);

    internal static string BesideDefinition(string definition, string name)
    {
        int separator = DesktopMotifFile.ArchiveSeparator(definition);
        if (separator < 0)
            return Path.Combine(Path.GetDirectoryName(definition) ?? "", name);

        int end = definition.LastIndexOf('/');
        string directory = end > separator ? definition[(separator + 1)..end] : "";
        var parts = new List<string>();
        foreach (string part in (directory + "/" + name).Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (parts.Count > 0) parts.RemoveAt(parts.Count - 1);
            }
            else parts.Add(part);
        }
        return definition[..separator] + "/" + string.Join('/', parts);
    }
}
