// Ikemen GO v1.0.0 external/script/main.lua select.def loading and src/system.go Select.AddChar.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Ikemen.Core.Content;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

public enum SelectRosterEntryKind { Character, Random, Skip, Empty }

public sealed record SelectRosterCharacter(SelectRosterEntryKind Kind, string Reference, string? DefinitionPath,
    string DisplayName, int Slot, int SourceLine, IReadOnlyList<string> AssignedStages,
    IReadOnlyDictionary<string, string> Parameters)
{
    internal IReadOnlyList<string> MusicOptions { get; init; } = [];
    public int Order => SelectRoster.Integer(Parameters, "order") ?? 1;
    public int? OrderArcade => SelectRoster.Integer(Parameters, "orderarcade");
    public int OrderSurvival => SelectRoster.Integer(Parameters, "ordersurvival") ?? 1;
    public int Hidden => SelectRoster.Integer(Parameters, "hidden") ?? 0;
    public bool Excluded => Slot < 0;
    public int IncludeStage => SelectRoster.Integer(Parameters, "includestage") ?? 1;
    public string? MaxMatchesProfile => Parameters.GetValueOrDefault("maxmatches");
    public int? Time => SelectRoster.Integer(Parameters, "time");
    public int? Rounds => SelectRoster.Integer(Parameters, "rounds");
    public bool VictoryScreen => SelectRoster.Integer(Parameters, "victoryscreen") != 0;
    public bool IsBonus => Kind == SelectRosterEntryKind.Character &&
        double.TryParse(Parameters.GetValueOrDefault("bonus"), NumberStyles.Float, CultureInfo.InvariantCulture,
            out double bonus) && bonus == 1;
    public float? Ai =>
        float.TryParse(Parameters.GetValueOrDefault("ai"), NumberStyles.Float, CultureInfo.InvariantCulture,
            out float level) && float.IsFinite(level) ? level : null;
}

public sealed record SelectRosterStage(string Reference, string DefinitionPath, int Order, int IncludeStage,
    bool IsExtraStage, bool Hidden, IReadOnlyDictionary<string, string> Parameters)
{
    internal IReadOnlyList<string> MusicOptions { get; init; } = [];
}

public sealed record SelectRosterStoryArc(string Name, string DisplayName, string Path, string UnlockExpression);

/// <summary>The ordered character cells, stage choices and per-order match counts from a screenpack's select.def.</summary>
public sealed class SelectRoster
{
    private static readonly IReadOnlyList<int> DefaultArcade = Array.AsReadOnly(new[] { 6, 1, 1, 0, 0, 0, 0, 0, 0, 0 });
    private static readonly IReadOnlyList<int> DefaultTeam = Array.AsReadOnly(new[] { 4, 1, 1, 0, 0, 0, 0, 0, 0, 0 });
    private static readonly IReadOnlyList<int> DefaultSurvival = Array.AsReadOnly(new[] { -1, 0, 0, 0, 0, 0, 0, 0, 0, 0 });
    private readonly IReadOnlyDictionary<string, IReadOnlyList<int>> matchCounts;
    /// <summary>Resolved content-relative file read by the parser, if the roster has a portable source.</summary>
    internal string? SourcePath { get; private init; }
    public IReadOnlyList<SelectRosterCharacter> Characters { get; }
    public IReadOnlyList<SelectRosterStage> Stages { get; }
    public IReadOnlyList<SelectRosterStoryArc> StoryArcs { get; }
    public IReadOnlyList<int> ArcadeMaxMatches => MaxMatches("arcade");
    public IEnumerable<SelectRosterCharacter> RandomCandidates =>
        Characters.Where(character => character.Kind == SelectRosterEntryKind.Character &&
            !character.Excluded && character.Hidden <= 1);

    public MatchMusicOverrides? MatchMusic(string stagePath, SelectRosterCharacter player1, SelectRosterCharacter player2)
    {
        var stage = Stages.FirstOrDefault(item =>
            item.DefinitionPath.Equals(stagePath, StringComparison.OrdinalIgnoreCase))?.MusicOptions ?? [];
        return stage.Count == 0 && player1.MusicOptions.Count == 0 && player2.MusicOptions.Count == 0
            ? null : new(stage, player1.MusicOptions, player2.MusicOptions);
    }

    public MatchMusicOverrides? VersusMusic(string stagePath, IEnumerable<SelectRosterCharacter> first,
        IEnumerable<SelectRosterCharacter> second)
    {
        var stage = Stages.FirstOrDefault(item =>
            item.DefinitionPath.Equals(stagePath, StringComparison.OrdinalIgnoreCase))?.MusicOptions ?? [];
        return TeamMusic(stage, first, second) is { } music ? music with { CharacterVictoryOnly = true } : null;
    }

    internal static MatchMusicOverrides? TeamMusic(IReadOnlyList<string> stageMusic,
        IEnumerable<SelectRosterCharacter> first, IEnumerable<SelectRosterCharacter> second)
    {
        var firstTeam = first.Select(MusicFor).ToArray();
        var secondTeam = second.Select(MusicFor).ToArray();
        return stageMusic.Count == 0 && firstTeam.All(member => member.Entries.Count == 0) &&
            secondTeam.All(member => member.Entries.Count == 0) ? null : new(stageMusic, [], [])
            {
                FirstTeam = firstTeam,
                SecondTeam = secondTeam,
            };

        static RosterMemberMusic MusicFor(SelectRosterCharacter member) => new(member.SourceLine, member.MusicOptions);
    }

    private SelectRoster(List<SelectRosterCharacter> characters, List<SelectRosterStage> stages,
        List<SelectRosterStoryArc> storyArcs, Dictionary<string, IReadOnlyList<int>> matches)
    {
        Characters = characters.AsReadOnly();
        Stages = stages.AsReadOnly();
        StoryArcs = storyArcs.AsReadOnly();
        matchCounts = matches;
    }

    public IReadOnlyList<int> MaxMatches(string mode, string? profile = null)
    {
        string key = mode.Trim().Replace('.', '_').ToLowerInvariant();
        string? fallback = key switch
        {
            "teamcoop" or "netplayteamcoop" or "timeattack" => "arcade",
            "survivalcoop" or "netplaysurvivalcoop" => "survival",
            _ => null
        };
        if (!string.IsNullOrWhiteSpace(profile))
        {
            string prefix = profile.Trim().Replace('.', '_').ToLowerInvariant() + "_";
            if (matchCounts.TryGetValue(prefix + key, out var matches)) return matches;
            if (fallback is not null && matchCounts.TryGetValue(prefix + fallback, out matches)) return matches;
            if ((fallback ?? key) == "survival" && matchCounts.TryGetValue(prefix + "arcade", out matches)) return matches;
        }
        if (matchCounts.TryGetValue(key, out var value)) return value;
        if (fallback is not null && matchCounts.TryGetValue(fallback, out value)) return value;
        return (fallback ?? key) switch
        {
            "team" => DefaultTeam,
            "survival" => DefaultSurvival,
            _ => DefaultArcade
        };
    }

    internal IReadOnlyList<int> SurvivalMaxMatches(string mode, string? profile, TeamMode opponentMode)
    {
        // f_rosterMaxMatches checks the leader's team-specific profile before the global Survival table.
        if (!string.IsNullOrWhiteSpace(profile))
        {
            string prefix = profile.Trim().Replace('.', '_').ToLowerInvariant() + "_";
            if (matchCounts.TryGetValue(prefix + mode, out var modeMatches)) return modeMatches;
            if (matchCounts.TryGetValue(prefix + "survival", out var survivalMatches)) return survivalMatches;
            string fallback = opponentMode == TeamMode.Single ? "arcade" : "team";
            if (matchCounts.TryGetValue(prefix + fallback, out var teamMatches)) return teamMatches;
        }
        return matchCounts.GetValueOrDefault(mode) ?? matchCounts.GetValueOrDefault("survival") ?? DefaultSurvival;
    }

    public static SelectRoster Load(DesktopStartupPlan startup)
    {
        var assets = new ScreenpackAssets(startup);
        string path = assets.RequirePath(RosterReference(startup));
        return Read(startup, path, assets.ReadResolved(path));
    }

    internal static SelectRoster? LoadIfAvailable(DesktopStartupPlan startup)
    {
        var path = new ScreenpackAssets(startup).Resolve(RosterReference(startup));
        return path is null ? null : Read(startup, path, DesktopMotifFile.Read(startup.ContentRoot, path));
    }

    /// <summary>Loads the startup roster, allowing the host to refresh after registering each character cell.</summary>
    public static ValueTask<SelectRoster?> LoadAtStartup(DesktopStartupPlan startup, Func<ValueTask> characterLoaded) =>
        LoadAtStartup(startup, characterLoaded, null);

    /// <summary>Prepares cached character artwork before the host refreshes a registered cell.</summary>
    public static async ValueTask<SelectRoster?> LoadAtStartup(DesktopStartupPlan startup, Func<ValueTask> characterLoaded,
        ScreenpackSelectionAssets? synchronousAssets)
    {
        var path = new ScreenpackAssets(startup).Resolve(RosterReference(startup));
        if (path is null) return null;
        var parser = new Parser(startup, path);
        byte[] data = DesktopMotifFile.Read(startup.ContentRoot, path);
        foreach (var character in parser.ReadEntries(CharacterIni.DecodeValue(data).TrimStart('\uFEFF')))
        {
            if (synchronousAssets is not null && character.DefinitionPath is { } definition)
                synchronousAssets.RegisterCharacter(definition);
            await characterLoaded();
        }
        var roster = parser.Finish();
        // Go's eager startup materializes stage artwork during roster registration.
        // Keep the deferred worker and the existing character loading refreshes separate.
        if (synchronousAssets is not null)
            foreach (var stage in roster.Stages)
                synchronousAssets.RegisterStage(stage.DefinitionPath);
        return roster;
    }

    private static SelectRoster Read(DesktopStartupPlan startup, string path, byte[] data) =>
        new Parser(startup, path).Read(CharacterIni.DecodeValue(data).TrimStart('\uFEFF'));

    private static string RosterReference(DesktopStartupPlan startup)
    {
        string selected = startup.Motif.GetValue(startup.Language + ".Files", "select");
        if (selected.Length == 0) selected = startup.Motif.GetValue("Files", "select");
        return selected.Length == 0 ? "select.def" : selected;
    }

    /// <summary>Resolves Training's configured opponent using the same rules as a select.def character.</summary>
    public SelectRosterCharacter? TrainingOpponent(DesktopStartupPlan startup)
    {
        string reference = startup.Configuration.GetValue("Config", "TrainingChar").Trim();
        if (reference.Length == 0) return null;
        var registered = Characters.FirstOrDefault(character => character.Kind == SelectRosterEntryKind.Character
            && character.Reference.Equals(reference, StringComparison.OrdinalIgnoreCase));
        return registered ?? new Parser(startup).Read("[Characters]\n" + reference + ", exclude = 1")
            .Characters.FirstOrDefault(character => character.Kind == SelectRosterEntryKind.Character);
    }

    /// <summary>Resolves a configured stage even when it is absent from the manual stage list.</summary>
    public ScreenpackStagePortrait? TrainingStage(DesktopStartupPlan startup, ScreenpackSelectionAssets? assets = null)
    {
        string reference = startup.Configuration.GetValue("Config", "TrainingStage").Trim();
        if (reference.Length == 0) return null;
        var available = Stages.FirstOrDefault(stage => stage.Reference.Equals(reference, StringComparison.OrdinalIgnoreCase));
        string? path = available?.DefinitionPath ?? new Parser(startup).Read("[ExtraStages]\n" + reference)
            .Stages.FirstOrDefault(stage => stage.IsExtraStage)?.DefinitionPath;
        return path is null ? throw new FileNotFoundException($"Training stage '{reference}' was not found.", reference)
            : assets?.Stage(path) ?? ScreenpackStagePortrait.Load(startup, path);
    }

    internal static int? Integer(IReadOnlyDictionary<string, string> values, string key) =>
        int.TryParse(values.GetValueOrDefault(key), NumberStyles.Integer, CultureInfo.InvariantCulture, out int number)
            ? number : null;

    private sealed class Parser(DesktopStartupPlan startup, string? source = null)
    {
        private const string MaxMatchesSuffix = ".maxmatches";
        private static readonly IReadOnlyDictionary<string, string> EmptyParameters =
            new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
        private readonly List<SelectRosterCharacter> characters = new();
        private readonly List<SelectRosterCharacter> excluded = new();
        private readonly List<SelectRosterStage> stages = new();
        private readonly List<SelectRosterStoryArc> storyArcs = new();
        private readonly HashSet<string> stagePaths = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, IReadOnlyList<int>> matches = new(StringComparer.OrdinalIgnoreCase);
        private string section = "";
        private int slot;
        private bool grouped;

        internal SelectRoster Read(string text)
        {
            foreach (var _ in ReadEntries(text)) { }
            return Finish();
        }

        internal IEnumerable<SelectRosterCharacter> ReadEntries(string text)
        {
            int number = 0;
            foreach (string raw in text.Split('\n'))
            {
                number++;
                int comment = raw.IndexOf(';');
                string line = (comment < 0 ? raw : raw[..comment]).Trim();
                if (line.Length == 0) continue;
                int end = line.IndexOf(']');
                if (line.StartsWith('[') && end > 0)
                {
                    if (grouped) EndSlot();
                    section = Section(line[1..end]);
                    continue;
                }
                switch (section)
                {
                    case "characters":
                        if (ReadCharacter(line, number) is { } character) yield return character;
                        break;
                    case "extrastages": ReadExtraStage(line, number); break;
                    case "options": ReadOption(line); break;
                    case "storymode": ReadStoryArc(line); break;
                }
            }
        }

        internal SelectRoster Finish()
        {
            characters.AddRange(excluded);
            foreach (var character in characters)
                foreach (string path in character.AssignedStages)
                    if (stagePaths.Add(path))
                        stages.Add(new(path, path, 1, character.IncludeStage, false, false, EmptyParameters));
            if (!stages.Any(stage => stage.IncludeStage == 1))
            {
                string fallback = Normalize(startup.Configuration.GetValue("Debug", "StartStage"));
                if (ResolveStage(fallback, out _) is { } path)
                    stages.Add(new(fallback, path, 1, 1, false, false, EmptyParameters));
            }
            matches.TryAdd("timeattack", DefaultArcade);
            return new(characters, stages, storyArcs, matches)
            {
                SourcePath = source is { Length: > 0 } && !Path.IsPathRooted(source) &&
                    !source.Contains(':') && !source.Contains('\\') && !source.Split('/').Contains("..")
                    ? source : null
            };
        }

        private string Section(string heading)
        {
            string name = heading.Trim().ToLowerInvariant();
            string localized = startup.Language.ToLowerInvariant() + ".";
            return name.StartsWith(localized, StringComparison.Ordinal) ? name[localized.Length..] : name;
        }

        private SelectRosterCharacter? ReadCharacter(string line, int number)
        {
            if (TryAssignment(line, out string key, out string value) && key == "slot" && value == "{")
            {
                if (grouped) EndSlot();
                grouped = true;
                return null;
            }
            if (grouped && line == "}")
            {
                EndSlot();
                return null;
            }
            string[] fields = line.Split(',', StringSplitOptions.TrimEntries);
            string reference = Normalize(fields[0]);
            var parsed = ReadParameters(fields, out var stageReferences, out var music);
            int current = Integer(parsed, "exclude") == 1 ? -1 : slot;
            var kind = reference.ToLowerInvariant() switch
            {
                "randomselect" => SelectRosterEntryKind.Random,
                "skipslot" => SelectRosterEntryKind.Skip,
                "" or "dummyslot" => SelectRosterEntryKind.Empty,
                _ => SelectRosterEntryKind.Character
            };
            string? failure = null;
            string? path = kind == SelectRosterEntryKind.Character ? ResolveCharacter(reference, out failure) : null;
            string name = "";
            if (path is not null)
            {
                try { name = ReadDisplayName(path, reference); }
                catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
                {
                    failure = $"Could not read '{path}': {error.Message}";
                    path = null;
                }
            }
            if (path is null && kind == SelectRosterEntryKind.Character)
            {
                kind = SelectRosterEntryKind.Empty;
                Warn(number, reference, failure ?? "Character DEF not found.");
            }
            // main.f_charParam first checks whether the exact DEF named on the character
            // row exists; [ExtraStages] and the configured start stage call AddStage directly.
            string[] assigned = kind == SelectRosterEntryKind.Character
                ? stageReferences.Select(stage => DesktopMotifFile.Find(startup.ContentRoot, stage)).OfType<string>().ToArray() : [];
            var character = new SelectRosterCharacter(kind, reference, path, name, current, number,
                Array.AsReadOnly(assigned), parsed) { MusicOptions = music };
            (character.Excluded ? excluded : characters).Add(character);
            if (!character.Excluded && !grouped) slot++;
            return character;
        }

        private void EndSlot()
        {
            grouped = false;
            slot++;
        }

        private void ReadExtraStage(string line, int number)
        {
            string[] fields = line.Split(',', StringSplitOptions.TrimEntries);
            string reference = Normalize(fields[0]);
            if (ResolveStage(reference, out var error) is not { } path)
            {
                if (error is not null) Warn(number, reference, error);
                return;
            }
            var parameters = ReadParameters(fields, out _, out var music);
            stages.Add(new(reference, path, Integer(parameters, "order") ?? 1, 1, true,
                parameters.ContainsKey("unlock"), parameters) { MusicOptions = music });
            stagePaths.Add(path);
        }

        private void ReadOption(string line)
        {
            if (!TryAssignment(line, out string key, out string values) ||
                !key.EndsWith(MaxMatchesSuffix, StringComparison.Ordinal) || key.Length == MaxMatchesSuffix.Length)
                return;
            var counts = values.Split(',', StringSplitOptions.TrimEntries)
                .Select(value => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int count)
                    ? count : 0).ToArray();
            matches[key[..^MaxMatchesSuffix.Length].Replace('.', '_')] = Array.AsReadOnly(counts);
        }

        private void ReadStoryArc(string line)
        {
            if (!TryAssignment(line, out string key, out string value, normalizeKey: false)) return;
            if (key == "name")
            {
                storyArcs.Add(new(value, "", "", "true"));
                return;
            }
            if (storyArcs.Count == 0) return;
            var arc = storyArcs[^1];
            storyArcs[^1] = key switch
            {
                "displayname" => arc with { DisplayName = value },
                "path" => arc with { Path = value },
                "unlock" => arc with { UnlockExpression = value },
                _ => arc
            };
        }

        private static IReadOnlyDictionary<string, string> ReadParameters(string[] fields, out List<string> stages,
            out IReadOnlyList<string> musicOptions)
        {
            var parameters = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var music = new List<string>();
            stages = new();
            for (int i = 1; i < fields.Length; i++)
            {
                string field = fields[i];
                if (TryAssignment(field, out string key, out string value, allowEmptyValue: true))
                {
                    if (key == "unlock" && value.Length != 0)
                    {
                        // The legacy grammar consumes the remainder of the row as an unlock expression.
                        parameters[key] = string.Join(",", fields[i..]).Split('=', 2)[1].Trim();
                        break;
                    }
                    if (BackgroundMusic.IsRosterField(key)) music.Add(field);
                    if (value.Length != 0) parameters[key] = value;
                    continue;
                }
                string file = Normalize(field);
                if (file.EndsWith(".def", StringComparison.OrdinalIgnoreCase)) stages.Add(file);
            }
            musicOptions = music.AsReadOnly();
            return new ReadOnlyDictionary<string, string>(parameters);
        }

        private static bool TryAssignment(string text, out string key, out string value, bool normalizeKey = true,
            bool allowEmptyValue = false)
        {
            int equals = text.IndexOf('=');
            key = equals > 0 ? text[..equals].Trim() : "";
            if (normalizeKey) key = key.ToLowerInvariant();
            value = equals > 0 ? text[(equals + 1)..].Trim() : "";
            return key.Length != 0 && (allowEmptyValue || value.Length != 0);
        }

        private static string Normalize(string name) => CharacterIni.Unquote(name.Trim(), files: true).Replace('\\', '/');

        private void Warn(int line, string reference, string message)
        {
            if (source is not null) Console.Error.WriteLine($"{source}:{line}: '{reference}': {message}");
        }

        private string? ResolveStage(string reference, out string? error) =>
            DesktopMotifFile.ResolveStageDefinition(startup.ContentRoot, reference, out error);

        private string? ResolveCharacter(string reference, out string? error)
        {
            if (reference.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                return DesktopMotifFile.ResolveSelectionArchive(startup.ContentRoot, reference, "chars", out error);
            error = null;

            string file = reference.EndsWith(".def", StringComparison.OrdinalIgnoreCase) ? reference
                : reference.Contains('/') ? reference + ".def" : $"{reference}/{reference}.def";
            return FindCharacterFile(file, ["", "chars", "data", "data/chars"]);
        }

        private string? FindCharacterFile(string file, string[] searchPaths)
        {
            if ((Path.IsPathFullyQualified(file) || DesktopMotifFile.ArchiveSeparator(file) >= 0) &&
                DesktopMotifFile.Find(startup.ContentRoot, file) is { } explicitPath)
                return explicitPath;
            foreach (string directory in searchPaths)
                if (DesktopMotifFile.Find(startup.ContentRoot, Path.Combine(directory, file)) is { } path)
                    return path;
            return null;
        }

        private string ReadDisplayName(string path, string fallback)
        {
            var sections = CharacterIni.Read(path, DesktopMotifFile.Read(startup.ContentRoot, path));
            var info = sections.FirstOrDefault(s => s.Name == startup.Language + ".info")
                ?? sections.FirstOrDefault(s => s.Name == "info");
            return CharacterIni.Unquote(info?.Get("displayname")?.Text ?? info?.Get("name")?.Text ?? fallback, files: false);
        }
    }
}
