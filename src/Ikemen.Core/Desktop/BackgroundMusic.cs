// Ikemen GO v1.0.0 iniutils.go parseMusicSection and music.go Read.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Ikemen.Core.Content;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

public sealed record BackgroundMusicTrack(string FileName, string? Path, int Volume, int Loop, int LoopStart,
    int LoopEnd, int StartPosition, float Frequency, int LoopCount);

/// <summary>Ordered [Music] candidates and files relative to a Screenpack or stage DEF.</summary>
public sealed class BackgroundMusic
{
    private static readonly string[] FileExtensions =
        [".ogg", ".mp3", ".wav", ".flac", ".mid", ".midi", ".xm", ".mod", ".it", ".s3m"];
    private static readonly string[] RosterMusicAnchors = [".bgmusic", ".music", ".bgm"];
    private readonly string root, definition;
    private readonly Dictionary<string, BackgroundMusicTrack[]> tracks = new(StringComparer.Ordinal);

    public static BackgroundMusic ForMotif(DesktopStartupPlan startup) =>
        ForMotif(startup.ContentRoot, startup.MotifPath, startup.Motif, startup.Language);

    internal static BackgroundMusic ForMotif(string root, string definition, DesktopConfiguration motif, string language)
    {
        var music = new BackgroundMusic(root, definition, motif, language);
        // The original motif's embedded [Music] supplies silent candidates that still consume a draw.
        music.tracks.TryAdd("title", [EmptyTrack]);
        music.tracks.TryAdd("select", [EmptyTrack]);
        music.tracks.TryAdd("vs", [EmptyTrack]);
        music.tracks.TryAdd("option", [EmptyTrack]);
        music.tracks.TryAdd("replay", [EmptyTrack]);
        music.tracks.TryAdd("victory", [EmptyTrack]);
        music.tracks.TryAdd("continue_end", [EmptyTrack]);
        music.tracks.TryAdd("results", [EmptyTrack]);
        return music;
    }

    public static BackgroundMusic ForStage(string root, string definition) =>
        ForStage(root, definition, DesktopMotifFile.Read(root, definition));

    internal static BackgroundMusic ForStage(string root, string definition, byte[] bytes, string section = "Music") =>
        new(root, definition, DesktopConfiguration.Parse(Encoding.UTF8.GetString(bytes), firstWins: false), "", section);

    internal static BackgroundMusic ForStoryboardScene(string root, string definition, DesktopConfiguration document,
        string scene, string language) => new(root, definition, document, language, scene);

    private BackgroundMusic(string root, string definition)
    {
        this.root = root;
        this.definition = definition;
    }

    private BackgroundMusic(string root, string definition, DesktopConfiguration document, string language,
        string section = "Music") : this(root, definition)
    {
        var scopes = new Dictionary<string, Dictionary<string, List<string>>>(StringComparer.Ordinal);
        var fields = new ScreenpackMenuStyle.Settings(null, document, section, language);
        foreach (string field in fields.Keys)
        {
            var (scope, property) = Split(field);
            if (property is not ("file" or "volume" or "loop" or "loopstart" or "loopend" or "startposition" or "freqmul" or "loopcount"))
                continue;
            if (!scopes.TryGetValue(scope, out var options)) scopes.Add(scope, options = new(StringComparer.Ordinal));
            if (!options.TryGetValue(property, out var values)) options.Add(property, values = new());
            values.AddRange(fields.Parts(field));
        }
        foreach (var (scope, options) in scopes)
            tracks.Add(scope, Enumerable.Range(0, options.Values.Max(values => values.Count))
                .Select(index => ReadCandidate(options, index)).ToArray());
    }

    public BackgroundMusicTrack? Select(string scope)
    {
        if (!tracks.TryGetValue(Normalize(scope), out var options)) return null;
        return ResolveTrack(options[Random.Shared.Next(options.Length)]);
    }

    /// <summary>Chooses menu music on the agreed session RNG stream.</summary>
    public BackgroundMusicTrack? Select(string scope, ref int randomState)
    {
        var random = new CombatRandom(randomState);
        var selected = Select(scope, random);
        randomState = random.State;
        return selected;
    }

    internal bool HasCandidates(string scope) => tracks.ContainsKey(Normalize(scope));

    internal static BackgroundMusic ForScriptParameters(string root, string def, IReadOnlyList<string>? parameters) =>
        new BackgroundMusic(root, def).WithRosterOptions(parameters ?? [], replace: true);

    internal BackgroundMusicTrack ReadScriptTrack(string key, CombatRandom random)
    {
        int suffix = -1;
        foreach (string anchor in RosterMusicAnchors)
            suffix = Math.Max(suffix, key.LastIndexOf(anchor, StringComparison.OrdinalIgnoreCase));
        string scope = suffix < 0 ? key : key[..suffix];
        if (!tracks.TryGetValue(Normalize(scope), out var options)) return EmptyTrack;
        var track = options[random.Range(0, options.Length - 1)];
        return ResolveTrack(track) ?? track;
    }

    internal static BackgroundMusicTrack ReadScriptFile(string root, string fighterDef, string stageDef,
        string file, BackgroundMusicTrack options) =>
        options with { FileName = FileName(file), Path = ResolveFile(root, FileName(file), fighterDef, stageDef, "", "data/music.def") };

    internal BackgroundMusicTrack? Select(string scope, CombatRandom random) =>
        tracks.TryGetValue(Normalize(scope), out var options)
            ? ResolveTrack(options[random.Range(0, options.Length - 1)]) : null;

    internal BackgroundMusicTrack? SelectForMatch(string scope, CombatRandom random, HashSet<BackgroundMusicTrack> selections)
    {
        if (!tracks.TryGetValue(Normalize(scope), out var options) ||
            !options.Any(track => !string.IsNullOrWhiteSpace(track.FileName))) return null;

        // Shared stage candidates keep their identity across the fighters' individual maps.
        var selected = options.Length == 1 ? options[0] : options.FirstOrDefault(selections.Contains);
        if (selected is null)
        {
            selected = options[random.Range(0, options.Length - 1)];
            selections.Add(selected);
        }
        // The original automatic match path keeps the old Play call's one-candidate draw.
        // It takes place before file resolution or playback, including for unavailable files.
        _ = random.Range(0, 0);
        return ResolveTrack(selected);
    }

    private BackgroundMusicTrack? ResolveTrack(BackgroundMusicTrack track) =>
        track.FileName.Length == 0 ? null : track with { Path = ResolveFile(track.FileName) };

    private static BackgroundMusicTrack ReadCandidate(Dictionary<string, List<string>> options, int index)
    {
        return new(FileName(Field("file")), null, Integer("volume", 100), Integer("loop", 1), Integer("loopstart", 0),
            Integer("loopend", 0), Integer("startposition", 0), Float("freqmul", 1), Integer("loopcount", -1));

        string Field(string key) => options.TryGetValue(key, out var values) && index < values.Count ? values[index] : "";
        int Integer(string key, int fallback)
        {
            string value = Field(key);
            return value.Length == 0 ? fallback : int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : 0;
        }
        float Float(string key, float fallback)
        {
            string value = Field(key);
            return value.Length == 0 ? fallback : float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float number)
                && float.IsFinite(number) ? number : 0;
        }
    }

    internal static BackgroundMusicTrack EmptyTrack => new("", null, 100, 1, 0, 0, 0, 1, -1);

    private static string FileName(string value) => CharacterIni.Unquote(value, files: true).Replace('\\', '/');

    internal static bool IsRosterField(string key) =>
        !key.StartsWith("charparam", StringComparison.Ordinal) &&
        (key.StartsWith("music", StringComparison.Ordinal) || key.StartsWith("bgm", StringComparison.Ordinal) ||
            key.Contains(".music", StringComparison.Ordinal) || key.Contains(".bgm", StringComparison.Ordinal));

    internal BackgroundMusic WithRosterOptions(IReadOnlyList<string> entries, bool replace, string? onlyScope = null)
    {
        if (entries.Count == 0) return this;
        var music = new BackgroundMusic(root, definition);
        foreach (var (scope, candidates) in tracks) music.tracks.Add(scope, candidates);
        foreach (var (scope, candidates) in ReadRosterOptions(entries))
            if (onlyScope is null || onlyScope == scope)
                music.tracks[scope] = !replace && tracks.TryGetValue(scope, out var current)
                    ? [.. current, .. candidates] : candidates.ToArray();
        return music;
    }

    private static Dictionary<string, List<BackgroundMusicTrack>> ReadRosterOptions(IReadOnlyList<string> entries)
    {
        var scopes = new Dictionary<string, List<BackgroundMusicTrack>>(StringComparer.Ordinal);
        foreach (string entry in entries)
        {
            int equals = entry.IndexOf('=');
            if (equals < 0) continue;
            string key = entry[..equals].Trim().ToLowerInvariant();
            string value = entry[(equals + 1)..].Trim();
            int dot = RosterMusicAnchors.Max(anchor => key.LastIndexOf(anchor, StringComparison.Ordinal));
            if (dot < 0) dot = key.LastIndexOf('.');
            string scope = dot < 0 ? "" : Normalize(key[..dot].Trim());
            string field = key[(dot + 1)..].Trim();
            bool startsCandidate = field is "music" or "bgmusic";
            if (!startsCandidate && !field.StartsWith("bgm", StringComparison.Ordinal)) continue;
            if (!scopes.TryGetValue(scope, out var candidates)) scopes.Add(scope, candidates = new());
            if (startsCandidate)
                candidates.Add(ReadRosterTrack(value));
            else
            {
                if (candidates.Count == 0) candidates.Add(EmptyTrack);
                var track = candidates[^1];
                candidates[^1] = field switch
                {
                    "bgmvolume" => track with { Volume = RosterInteger(value) },
                    "bgmloop" => track with { Loop = RosterInteger(value) },
                    "bgmloopstart" => track with { LoopStart = RosterInteger(value) },
                    "bgmloopend" => track with { LoopEnd = RosterInteger(value) },
                    "bgmstartposition" => track with { StartPosition = RosterInteger(value) },
                    "bgmfreqmul" => track with { Frequency = float.TryParse(value, NumberStyles.Float,
                        CultureInfo.InvariantCulture, out float frequency) && float.IsFinite(frequency) ? frequency : 0 },
                    "bgmloopcount" => track with { LoopCount = RosterInteger(value) },
                    _ => track
                };
            }
        }
        return scopes;
    }

    private static BackgroundMusicTrack ReadRosterTrack(string value)
    {
        // Legacy rows put up to three numeric options after the audio filename.
        int end = FileExtensions.Max(extension =>
        {
            int index = value.LastIndexOf(extension, StringComparison.OrdinalIgnoreCase);
            return index < 0 ? 0 : index + extension.Length;
        });
        if (end == 0) return EmptyTrack with { FileName = FileName(value) };
        string[] options = value[end..].Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return EmptyTrack with
        {
            FileName = FileName(value[..end].Trim()),
            Volume = options.Length > 0 ? RosterInteger(options[0]) : 100,
            LoopStart = options.Length > 1 ? RosterInteger(options[1]) : 0,
            LoopEnd = options.Length > 2 ? RosterInteger(options[2]) : 0,
        };
    }

    private static int RosterInteger(string value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsed) ? parsed : 0;

    public static byte[] ReadTrack(string root, string path) => DesktopMotifFile.Read(root, path);

    private string? ResolveFile(string fileName) => ResolveFile(root, fileName, definition, "", "data/music.def");

    private static string? ResolveFile(string root, string fileName, params string[] definitions)
    {
        if (Path.IsPathFullyQualified(fileName) || DesktopMotifFile.ArchiveSeparator(fileName) >= 0)
            return DesktopMotifFile.Find(root, fileName);
        bool hasSoundDirectory = fileName.StartsWith("sound/", StringComparison.OrdinalIgnoreCase);
        foreach (string context in definitions)
        {
            var direct = ScreenpackAssets.BesideDefinition(context, fileName);
            if (DesktopMotifFile.Find(root, direct) is { } path) return path;
            if (hasSoundDirectory) continue;
            var inSound = ScreenpackAssets.BesideDefinition(context, Path.Combine("sound", fileName).Replace('\\', '/'));
            if (DesktopMotifFile.Find(root, inSound) is { } underSound) return underSound;
        }
        return null;
    }

    private static (string Scope, string Property) Split(string field)
    {
        string key = field.ToLowerInvariant();
        int dot = key.StartsWith("bgm.", StringComparison.Ordinal) ? -1 : key.LastIndexOf(".bgm", StringComparison.Ordinal);
        if (dot < 0 && !key.StartsWith("bgm", StringComparison.Ordinal)) dot = key.IndexOf('.');
        string scope = dot < 0 ? "" : key[..dot];
        string property = key[(dot + 1)..].Replace(".", "", StringComparison.Ordinal);
        return (Normalize(scope), property is "bgm" or "bgmusic" ? "file" : property.StartsWith("bgm", StringComparison.Ordinal) ? property[3..] : "");
    }

    private static string Normalize(string scope) => scope.ToLowerInvariant().Replace('.', '_');
}
