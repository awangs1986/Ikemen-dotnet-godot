using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ikemen.Core.Combat;

/// <summary>A character selected after the first member of a Turns team.</summary>
public sealed record TurnsReserve(string Character, int? Palette = null);

/// <summary>A simultaneously active member selected after a Simul team's first fighter.</summary>
public sealed record SimulPartner(string Character, int? Palette = null, float AiLevel = 0);

/// <summary>A selected Tag teammate in the original player-slot order.</summary>
public sealed record TagPartner(string Character, int? Palette = null, float AiLevel = 0);

/// <summary>The music from one select.def row, shared when the same row is selected twice.</summary>
public sealed record RosterMemberMusic(int RosterLine, IReadOnlyList<string> Entries);

/// <summary>Ordered select.def music entries for a stage and the selected teams.</summary>
public sealed record MatchMusicOverrides(IReadOnlyList<string> Stage, IReadOnlyList<string> Player1, IReadOnlyList<string> Player2)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<string>? Launch { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CharacterVictoryOnly { get; init; }

    // Lead-only diagnostic setups use Player1 and Player2.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RosterMemberMusic>? FirstTeam { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<RosterMemberMusic>? SecondTeam { get; init; }

    internal MatchMusicOverrides Freeze() => new(Copy(Stage), Copy(Player1), Copy(Player2))
    {
        FirstTeam = CopyTeam(FirstTeam),
        SecondTeam = CopyTeam(SecondTeam),
        Launch = Launch is null ? null : Copy(Launch),
        CharacterVictoryOnly = CharacterVictoryOnly,
    };

    internal bool SameSelection(MatchMusicOverrides? other) => other is not null &&
        Stage.SequenceEqual(other.Stage) && Player1.SequenceEqual(other.Player1) && Player2.SequenceEqual(other.Player2) &&
        SameTeam(FirstTeam, other.FirstTeam) && SameTeam(SecondTeam, other.SecondTeam) &&
        CharacterVictoryOnly == other.CharacterVictoryOnly && (Launch ?? []).SequenceEqual(other.Launch ?? []);

    private static IReadOnlyList<string> Copy(IReadOnlyList<string> entries) => Array.AsReadOnly(entries.ToArray());

    private static IReadOnlyList<RosterMemberMusic>? CopyTeam(IReadOnlyList<RosterMemberMusic>? team) =>
        team is null ? null : Array.AsReadOnly(team.Select(member => member with { Entries = Copy(member.Entries) }).ToArray());

    private static bool SameTeam(IReadOnlyList<RosterMemberMusic>? first, IReadOnlyList<RosterMemberMusic>? second) =>
        first is null ? second is null : second is not null && first.Count == second.Count &&
            first.Zip(second).All(pair => pair.First.RosterLine == pair.Second.RosterLine &&
                pair.First.Entries.SequenceEqual(pair.Second.Entries));
}

public sealed record MatchSetup(string Player1, string Player2, string Stage, string Fight,
    string? Config = null, int? RoundTimeTicks = null)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MatchWins { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? MaxDraws { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? LifePercentage { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Motif { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Player1Palette { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public int? Player2Palette { get; init; }
    /// <summary>Ordered Turns reserves. An empty list selects one-member Turns.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TurnsReserve>? Player1TurnsReserves { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TurnsReserve>? Player2TurnsReserves { get; init; }
    /// <summary>Selected partners in order. A Simul team has one to three partners.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SimulPartner>? Player1SimulPartners { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<SimulPartner>? Player2SimulPartners { get; init; }
    /// <summary>Selected partners in order. A Tag team has one to three partners.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TagPartner>? Player1TagPartners { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<TagPartner>? Player2TagPartners { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? AutoGuard { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? Dizzy { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? GuardBreak { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? RedLife { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? StereoEffects { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? PanningRange { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? TurnsRecoveryBase { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public float? TurnsRecoveryBonus { get; init; }
    /// <summary>Preserves the loader used for a continued Turns lineup, including an unsaved menu setting.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? TurnsLoading { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MatchWinStreaks? InitialWinStreaks { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MatchModeContext? ModeContext { get; init; }
    /// <summary>Explicit battle timing adjustments. The authored timings are used when this is omitted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public CombatParameters? CombatParameters { get; init; }
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public MatchMusicOverrides? MusicOverrides { get; init; }

    public MatchDefinition Load(string root) => Load(root, legacyDirectionalInput: false);

    internal MatchDefinition Load(string root, bool legacyDirectionalInput) =>
        MatchDefinition.Load(root, Player1, Player2, Stage, Fight, Config, RoundTimeTicks, MatchWins, MaxDraws, Motif,
            roundTimeCounts: null, legacyDirectionalInput, LifePercentage, Player1Palette, Player2Palette,
            InitialWinStreaks, ModeContext, AutoGuard, Dizzy, GuardBreak, TurnsRecoveryBase, TurnsRecoveryBonus, RedLife,
            player1TurnsReserves: Player1TurnsReserves, player2TurnsReserves: Player2TurnsReserves,
            player1SimulPartners: Player1SimulPartners, player2SimulPartners: Player2SimulPartners,
            player1TagPartners: Player1TagPartners, player2TagPartners: Player2TagPartners,
            combatParameters: CombatParameters, musicOverrides: MusicOverrides, turnsLoading: TurnsLoading,
            stereoEffects: StereoEffects, panningRange: PanningRange);
}

/// <summary>A port diagnostic recording at the sampled input boundary, before FightingMatch.Step.</summary>
public sealed class DiagnosticReplay
{
    private const string Format = "ikemen-godot-diagnostic-replay";
    private const string Upstream = "81c6da71d689625e20db79586815b695da00dd6d";
    private const int Version = 1;
    private const int LegacySimulationVersion = 1;
    private const int SimulationVersion = 2;
    private const int ConfiguredSimulationVersion = 3;
    private const int MoveTimingSimulationVersion = 4;

    private static int SimulationFor(CombatParameters? parameters) => parameters switch
    {
        null => SimulationVersion,
        { Moves: not null } => MoveTimingSimulationVersion,
        _ => ConfiguredSimulationVersion,
    };
    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    public MatchSetup Match { get; }
    public CombatInputTape Tape { get; }
    private readonly SortedDictionary<string, string> assets;
    private readonly int simulationVersion;

    private DiagnosticReplay(MatchSetup match, CombatInputTape tape, SortedDictionary<string, string> assets,
        int simulationVersion) => (Match, Tape, this.assets, this.simulationVersion) = (match, tape, assets, simulationVersion);

    private static void RequireRelativePath(string path)
    {
        if (Path.IsPathRooted(path) || path.Contains('\\') || (path.Length >= 2 && path[1] == ':')
            || path.Split('/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException($"Replay resource must be relative to the selected game directory: {path}");
    }

    public MatchDefinition LoadDefinition(string gameRoot, MatchSetup? requested = null)
    {
        if (requested is not null)
        {
            void CheckPath(string field, string? expected, string? actual)
            {
                var relative = actual is null ? null
                    : Path.GetRelativePath(gameRoot, Path.Combine(gameRoot, actual)).Replace('\\', '/');
                if (expected != relative)
                    throw new InvalidDataException($"Replay match setting {field}: recorded {expected}, requested {actual}.");
            }
            CheckPath("player1", Match.Player1, requested.Player1);
            CheckPath("player2", Match.Player2, requested.Player2);
            CheckPath("stage", Match.Stage, requested.Stage);
            CheckPath("fight", Match.Fight, requested.Fight);
            CheckPath("config", Match.Config, requested.Config);
            CheckPath("motif", Match.Motif, requested.Motif);
            CheckReserves("player1TurnsReserves", Match.Player1TurnsReserves, requested.Player1TurnsReserves);
            CheckReserves("player2TurnsReserves", Match.Player2TurnsReserves, requested.Player2TurnsReserves);
            CheckSimulPartners("player1SimulPartners", Match.Player1SimulPartners, requested.Player1SimulPartners);
            CheckSimulPartners("player2SimulPartners", Match.Player2SimulPartners, requested.Player2SimulPartners);
            CheckTagPartners("player1TagPartners", Match.Player1TagPartners, requested.Player1TagPartners);
            CheckTagPartners("player2TagPartners", Match.Player2TagPartners, requested.Player2TagPartners);
            if (Match.MatchWins != requested.MatchWins)
                throw new InvalidDataException($"Replay match setting matchWins: recorded {Match.MatchWins}, requested {requested.MatchWins}.");
            if (Match.MaxDraws != requested.MaxDraws)
                throw new InvalidDataException($"Replay match setting maxDraws: recorded {Match.MaxDraws}, requested {requested.MaxDraws}.");
            if (Match.RoundTimeTicks != requested.RoundTimeTicks)
                throw new InvalidDataException($"Replay match setting roundTimeTicks: recorded {Match.RoundTimeTicks?.ToString() ?? "from config"}, requested {requested.RoundTimeTicks?.ToString() ?? "from config"}.");
            if (Match.LifePercentage != requested.LifePercentage)
                throw new InvalidDataException($"Replay match setting lifePercentage: recorded {Match.LifePercentage}, requested {requested.LifePercentage}.");
            if (Match.Player1Palette != requested.Player1Palette)
                throw new InvalidDataException($"Replay match setting player1Palette: recorded {Match.Player1Palette}, requested {requested.Player1Palette}.");
            if (Match.Player2Palette != requested.Player2Palette)
                throw new InvalidDataException($"Replay match setting player2Palette: recorded {Match.Player2Palette}, requested {requested.Player2Palette}.");
            if (Match.AutoGuard != requested.AutoGuard)
                throw new InvalidDataException($"Replay match setting autoGuard: recorded {Match.AutoGuard}, requested {requested.AutoGuard}.");
            if (Match.Dizzy != requested.Dizzy)
                throw new InvalidDataException($"Replay match setting dizzy: recorded {Match.Dizzy}, requested {requested.Dizzy}.");
            if (Match.GuardBreak != requested.GuardBreak)
                throw new InvalidDataException($"Replay match setting guardBreak: recorded {Match.GuardBreak}, requested {requested.GuardBreak}.");
            if (Match.RedLife != requested.RedLife)
                throw new InvalidDataException($"Replay match setting redLife: recorded {Match.RedLife}, requested {requested.RedLife}.");
            if (Match.StereoEffects != requested.StereoEffects)
                throw new InvalidDataException($"Replay match setting stereoEffects: recorded {Match.StereoEffects}, requested {requested.StereoEffects}.");
            if (Match.PanningRange != requested.PanningRange)
                throw new InvalidDataException($"Replay match setting panningRange: recorded {Match.PanningRange}, requested {requested.PanningRange}.");
            if (Match.CombatParameters != requested.CombatParameters)
                throw new InvalidDataException("The requested combat parameters differ from the recorded match.");
            if (!(Match.MusicOverrides?.SameSelection(requested.MusicOverrides) ?? requested.MusicOverrides is null))
                throw new InvalidDataException("The requested roster music differs from the recorded match.");
            if (Match.InitialWinStreaks.GetValueOrDefault() != requested.InitialWinStreaks.GetValueOrDefault())
                throw new InvalidDataException("The requested starting win streaks differ from the recorded match.");
            var recordedMode = Match.ModeContext ?? MatchModeContext.Standalone;
            var requestedMode = requested.ModeContext ?? MatchModeContext.Standalone;
            if (recordedMode.MatchNumber != requestedMode.MatchNumber || recordedMode.HomeTeam != requestedMode.HomeTeam
                || !string.Equals(recordedMode.Name ?? "", requestedMode.Name ?? "", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The requested match mode, match number or home team differs from the recorded match.");
            if (recordedMode.PersistLife != requestedMode.PersistLife ||
                recordedMode.Player1StartingLife != requestedMode.Player1StartingLife ||
                recordedMode.Player1TurnsOffset != requestedMode.Player1TurnsOffset ||
                !SameStartingLife(recordedMode.Player1TeamStartingLife, requestedMode.Player1TeamStartingLife))
                throw new InvalidDataException("The requested life persistence differs from the recorded match.");
            if (recordedMode.PersistMusic != requestedMode.PersistMusic ||
                recordedMode.ContinueRoundMusic != requestedMode.ContinueRoundMusic ||
                recordedMode.PersistRounds != requestedMode.PersistRounds)
                throw new InvalidDataException("The requested campaign music and round settings differ from the recorded match.");
            if (!SameSlots(recordedMode.StartingPowerBySlot, requestedMode.StartingPowerBySlot))
                throw new InvalidDataException("The requested starting slot power differs from the recorded match.");
            if (recordedMode.MaximumPower != requestedMode.MaximumPower)
                throw new InvalidDataException("The requested maximum-power setting differs from the recorded match.");
            if (recordedMode.Player1StartingStats != requestedMode.Player1StartingStats ||
                recordedMode.Player2StartingStats != requestedMode.Player2StartingStats ||
                !SameSlots(recordedMode.TeamStartingStats, requestedMode.TeamStartingStats))
                throw new InvalidDataException("The requested starting fighter stats differ from the recorded match.");
            if (!SameSlots(recordedMode.QuickSelectNumbers, requestedMode.QuickSelectNumbers))
                throw new InvalidDataException("The requested quick-match character references differ from the recorded match.");
            if (recordedMode.QuickWinsRequired != requestedMode.QuickWinsRequired)
                throw new InvalidDataException("The requested quick-match win requirements differ from the recorded match.");

            static bool SameStartingLife(IReadOnlyList<int?>? first, IReadOnlyList<int?>? second) =>
                first is null ? second is null : second is not null && first.SequenceEqual(second);
            static bool SameSlots<T>(IReadOnlyDictionary<int, T>? first, IReadOnlyDictionary<int, T>? second) where T : IEquatable<T> =>
                first is null ? second is null : second is not null && first.Count == second.Count &&
                    first.All(slot => second.TryGetValue(slot.Key, out var value) && slot.Value.Equals(value));
            if (recordedMode.SuppressDialogue != requestedMode.SuppressDialogue)
                throw new InvalidDataException("The requested dialogue behavior differs from the recorded match.");
            if (recordedMode.IsEarlyQuickVersus != requestedMode.IsEarlyQuickVersus)
                throw new InvalidDataException("The requested Quick Versus motif availability differs from the recorded match.");
            if (recordedMode.InitialScores != requestedMode.InitialScores)
                throw new InvalidDataException("The requested starting scores differ from the recorded match.");
            if (recordedMode.InitialWinCounts != requestedMode.InitialWinCounts)
                throw new InvalidDataException("The requested starting match win counts differ from the recorded match.");
            if (recordedMode.InitialTimeTicks != requestedMode.InitialTimeTicks)
                throw new InvalidDataException("The requested starting timer differs from the recorded match.");
            if (Match.TurnsRecoveryBase != requested.TurnsRecoveryBase || Match.TurnsRecoveryBonus != requested.TurnsRecoveryBonus)
                throw new InvalidDataException("The requested Turns recovery settings differ from the recorded match.");
            if (recordedMode.Player1TurnsOffset > 0 && Match.TurnsLoading.GetValueOrDefault() != requested.TurnsLoading.GetValueOrDefault())
                throw new InvalidDataException("The requested Turns loading setting differs from the recorded match.");

            void CheckReserves(string field, IReadOnlyList<TurnsReserve>? expected, IReadOnlyList<TurnsReserve>? actual)
            {
                if (expected?.Count != actual?.Count)
                    throw new InvalidDataException($"Replay match setting {field} has a different team mode or roster size.");
                if (expected is null || actual is null) return;
                for (int index = 0; index < expected.Count; index++)
                {
                    if (actual[index] is not { } member || expected[index].Palette != member.Palette)
                        throw new InvalidDataException($"Replay match setting {field}[{index}] has a different member or palette.");
                    CheckPath($"{field}[{index}]", expected[index].Character, member.Character);
                }
            }

            void CheckSimulPartners(string field, IReadOnlyList<SimulPartner>? expected, IReadOnlyList<SimulPartner>? actual)
            {
                if (expected?.Count != actual?.Count)
                    throw new InvalidDataException($"Replay match setting {field} has a different team mode or roster size.");
                if (expected is null || actual is null) return;
                for (int index = 0; index < expected.Count; index++)
                {
                    if (actual[index] is not { } member || expected[index].Palette != member.Palette || expected[index].AiLevel != member.AiLevel)
                        throw new InvalidDataException($"Replay match setting {field}[{index}] has a different member, palette or AI level.");
                    CheckPath($"{field}[{index}]", expected[index].Character, member.Character);
                }
            }

            void CheckTagPartners(string field, IReadOnlyList<TagPartner>? expected, IReadOnlyList<TagPartner>? actual)
            {
                if (expected?.Count != actual?.Count)
                    throw new InvalidDataException($"Replay match setting {field} has a different team mode or roster size.");
                if (expected is null || actual is null) return;
                for (int index = 0; index < expected.Count; index++)
                {
                    if (actual[index] is not { } member || expected[index].Palette != member.Palette || expected[index].AiLevel != member.AiLevel)
                        throw new InvalidDataException($"Replay match setting {field}[{index}] has a different member, palette or AI level.");
                    CheckPath($"{field}[{index}]", expected[index].Character, member.Character);
                }
            }
        }
        foreach (var (path, expected) in assets)
        {
            byte[] digest;
            if (DesktopMotifFile.ArchiveSeparator(path) >= 0)
            {
                if (DesktopMotifFile.Find(gameRoot, path) is not { } member)
                    throw new InvalidDataException($"Missing replay resource {path} (expected {expected}).");
                digest = SHA256.HashData(DesktopMotifFile.Read(gameRoot, member));
            }
            else
            {
                var fullPath = Path.Combine(gameRoot, path);
                if (!File.Exists(fullPath))
                    throw new InvalidDataException($"Missing replay resource {path} (expected {expected}).");
                using var file = File.OpenRead(fullPath);
                digest = SHA256.HashData(file);
            }
            var actual = Convert.ToHexString(digest).ToLowerInvariant();
            if (actual != expected)
                throw new InvalidDataException($"Replay content mismatch for {path}: expected {expected}, got {actual}.");
        }
        // Version 1 recordings always resolved opposite directions to neutral.
        // Older diagnostics always applied the campaign offset to the starting fighter.
        var setup = Match is { ModeContext.Player1TurnsOffset: > 0, TurnsLoading: null }
            ? Match with { TurnsLoading = false } : Match;
        var definition = setup.Load(gameRoot, legacyDirectionalInput: simulationVersion == LegacySimulationVersion);
        foreach (var entry in definition.AssetHashes)
            if (!assets.TryGetValue(entry.Key, out var hash) || hash != entry.Value)
                throw new InvalidDataException($"Different replay resource resolved while loading: {entry.Key}.");
        foreach (var key in assets.Keys)
            if (!definition.AssetHashes.ContainsKey(key))
                throw new InvalidDataException($"Recorded resource no longer selected: {key}.");
        return definition;
    }

    public static DiagnosticReplay Read(string path)
    {
        using var document = JsonDocument.Parse(File.ReadAllBytes(path));
        var root = document.RootElement;
        try
        {
            if (root.GetProperty("format").GetString() != Format)
                throw new InvalidDataException("Expected an Ikemen Godot diagnostic replay.");
            if (root.GetProperty("version").GetInt32() != Version)
                throw new InvalidDataException("Unsupported diagnostic replay version.");
            int simulationVersion = root.GetProperty("simulationVersion").GetInt32();
            if (simulationVersion is not (LegacySimulationVersion or SimulationVersion or ConfiguredSimulationVersion or MoveTimingSimulationVersion))
                throw new InvalidDataException("Replay simulationVersion differs from the current combat version.");
            if (root.GetProperty("upstreamRevision").GetString() != Upstream)
                throw new InvalidDataException("Replay upstreamRevision differs from the engine baseline.");
            if (string.IsNullOrWhiteSpace(root.GetProperty("build").GetString()))
                throw new InvalidDataException("Replay build is missing.");
            var match = root.GetProperty("match").Deserialize<MatchSetup>(Json);
            if (match is null || string.IsNullOrWhiteSpace(match.Player1) || string.IsNullOrWhiteSpace(match.Player2)
                || string.IsNullOrWhiteSpace(match.Stage) || string.IsNullOrWhiteSpace(match.Fight))
                throw new InvalidDataException("Replay match requires two character DEFs, a stage and a fight definition.");
            if ((simulationVersion == LegacySimulationVersion ? SimulationVersion : simulationVersion) != SimulationFor(match.CombatParameters))
                throw new InvalidDataException("Replay simulationVersion does not match its combat parameters.");
            if (match.Player1SimulPartners is not null || match.Player2SimulPartners is not null ||
                match.Player1TagPartners is not null || match.Player2TagPartners is not null)
                throw new InvalidDataException("This diagnostic replay version supports only two simultaneously active slots.");
            var assets = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var entry in root.GetProperty("assets").EnumerateObject())
            {
                RequireRelativePath(entry.Name);
                var hash = entry.Value.GetString();
                if (hash is null || hash.Length != 64 || !hash.All(char.IsAsciiHexDigit)
                    || !assets.TryAdd(entry.Name, hash.ToLowerInvariant()))
                    throw new InvalidDataException($"Invalid or duplicate replay hash for {entry.Name}.");
            }
            foreach (var file in new[] { match.Player1, match.Player2, match.Stage, match.Fight, match.Config, match.Motif })
            {
                if (file is null) continue;
                RequireAsset(file);
            }
            match = match with
            {
                Player1TurnsReserves = ReadReserves(match.Player1TurnsReserves),
                Player2TurnsReserves = ReadReserves(match.Player2TurnsReserves),
            };
            return new(match, CombatInputTape.ReadFrames(root), assets, simulationVersion);

            IReadOnlyList<TurnsReserve>? ReadReserves(IReadOnlyList<TurnsReserve>? reserves)
            {
                if (reserves is null) return null;
                var members = reserves.ToArray();
                foreach (var reserve in members)
                {
                    if (string.IsNullOrWhiteSpace(reserve?.Character))
                        throw new InvalidDataException("A recorded Turns reserve requires a character DEF.");
                    RequireAsset(reserve.Character);
                }
                return Array.AsReadOnly(members);
            }

            void RequireAsset(string file)
            {
                RequireRelativePath(file);
                if (!assets.ContainsKey(file)) throw new InvalidDataException($"Missing replay identity for {file}.");
            }
        }
        catch (Exception error) when (error is KeyNotFoundException or InvalidOperationException or FormatException)
        {
            throw new InvalidDataException($"Invalid diagnostic replay: {error.Message}", error);
        }
    }

    public static void Write(string path, MatchDefinition definition, int seed, IEnumerable<TwoPlayerInputFrame> inputs) =>
        Write(path, definition, seed, inputs, preMatchTime: 0);

    public static void Write(string path, MatchDefinition definition, int seed, IEnumerable<TwoPlayerInputFrame> inputs,
        int preMatchTime)
    {
        if (definition.HasPartnerSlots)
            throw new InvalidDataException("This diagnostic replay version supports only two simultaneously active slots.");
        if (seed <= 0 || seed == int.MaxValue) throw new InvalidDataException("Invalid replay RNG seed.");
        var pairs = new List<short[]>();
        var axes = new List<(PlayerAnalogInput First, PlayerAnalogInput Second)>();
        var roundSkips = new List<bool>();
        bool hasAnalog = false, hasRoundSkips = false;
        foreach (var input in inputs)
        {
            if (input.Tick != pairs.Count || (ushort)input.Player1 > 0x3fff || (ushort)input.Player2 > 0x3fff)
                throw new InvalidDataException($"Invalid input at replay frame {pairs.Count}.");
            pairs.Add([(short)input.Player1, (short)input.Player2]);
            axes.Add((input.Analog1, input.Analog2));
            roundSkips.Add(input.RoundSkipRequested);
            hasRoundSkips |= input.RoundSkipRequested;
            hasAnalog |= input.Analog1 != default || input.Analog2 != default;
        }
        if (pairs.Count == 0) throw new InvalidDataException("Cannot save a recording before its first input.");
        foreach (var file in definition.AssetHashes.Keys) RequireRelativePath(file);
        var recording = new
        {
            format = Format, version = Version, upstreamRevision = Upstream,
            simulationVersion = SimulationFor(definition.Setup.CombatParameters),
            build = typeof(FightingMatch).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion,
            seed, preMatchTime, match = definition.Setup, assets = definition.AssetHashes, inputs = pairs
        };
        string destination = Path.GetFullPath(path);
        string directory = Path.GetDirectoryName(destination)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (output)
            {
                if (hasAnalog || hasRoundSkips)
                {
                    var document = JsonSerializer.SerializeToNode(recording, Json)!.AsObject();
                    if (hasAnalog)
                        document["analog"] = JsonSerializer.SerializeToNode(
                            axes.Select(frame => new[] { frame.First.ToArray(), frame.Second.ToArray() }), Json);
                    if (hasRoundSkips) document["round_skip"] = JsonSerializer.SerializeToNode(roundSkips, Json);
                    JsonSerializer.Serialize(output, document, Json);
                }
                else JsonSerializer.Serialize(output, recording, Json);
            }
            File.Move(temporary, destination, overwrite: true);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }
    }
}
