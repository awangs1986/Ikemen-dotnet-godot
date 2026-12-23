// Ikemen GO v1.0.0 hiscore_rank.go: tallyRun, computeAndSaveRanking and defKey.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ikemen.Core.Combat;

namespace Ikemen.Core;

public sealed record TimeAttackRecord(int Score, double Time, int Win, int Lose, int Consecutive, string Name,
    [property: JsonPropertyName("chars")] IReadOnlyList<string> Characters,
    [property: JsonPropertyName("tmode")] int TeamMode,
    [property: JsonPropertyName("ailevel")] int AiLevel);

public sealed record TimeAttackPlacement(int Place, IReadOnlyList<TimeAttackRecord> Ranking);

/// <summary>
/// Published scores and tallies are platform integers in the original 64-bit reader.
/// They are independent of the 32-bit live accumulator and of the legacy C# projection.
/// </summary>
public sealed record PublishedRankingRecord(long Score, double Time, long Win, long Lose, long Consecutive, string Name,
    [property: JsonPropertyName("chars")] IReadOnlyList<string> Characters,
    [property: JsonPropertyName("tmode")] int TeamMode,
    [property: JsonPropertyName("ailevel")] int AiLevel)
{
    internal void RequireLegacyRange()
    {
        if (!Fits(Score) || !Fits(Win) || !Fits(Lose) || !Fits(Consecutive))
            throw new JsonException("Ranking value exceeds the supported integer range.");

        static bool Fits(long value) => value is >= int.MinValue and <= int.MaxValue;
    }

    internal TimeAttackRecord LegacyRow()
    {
        RequireLegacyRange();
        return new((int)Score, Time, (int)Win, (int)Lose, (int)Consecutive, Name, Characters, TeamMode, AiLevel);
    }
}

public sealed record PublishedRankingPlacement(int Place, IReadOnlyList<PublishedRankingRecord> Ranking);

/// <summary>Accumulates results from one campaign and writes its public stats.json records.</summary>
public class CampaignRunStatistics
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string path, mode, rankingType;
    private readonly int visible;
    private int wins, losses, consecutive, score;
    private bool finished;
    public int ElapsedTicks { get; private set; }
    public int Score => score;
    public int Wins => wins;
    public int Losses => losses;

    public CampaignRunStatistics(DesktopStartupPlan startup, string mode, string defaultRanking)
    {
        this.mode = mode;
        path = Path.GetFullPath(startup.StatsPath, startup.ContentRoot);
        var layout = new ScreenpackMenuStyle.Settings(null, startup.Motif, "Hiscore Info", startup.Language);
        visible = layout.Integer("window.visibleitems", 10);
        rankingType = (layout.Value("ranking." + mode) ?? defaultRanking).Trim().ToLowerInvariant();
    }

    public void RecordMatch(int winner, int elapsed, int opponentRoundsWon, int matchScore)
    {
        if (finished) throw new InvalidOperationException("The campaign has already been saved.");
        ElapsedTicks += elapsed;
        score = matchScore;
        if (winner == 1) wins++;
        else if (winner == 2) losses++;
        consecutive = winner == 1 && opponentRoundsWon == 0 ? consecutive + 1 : 0;
    }

    public bool WouldRank(bool cleared)
    {
        if (!ShouldRank(cleared)) return false;
        if (visible <= 0) return true;
        var rows = ReadRanking(Mode(Read(path)));
        var prospective = new PublishedRankingRecord(score, Round(ElapsedTicks / 60d), wins, losses, consecutive, "", [], 0, 0);
        return Sort(rows.Append(prospective)).Take(visible).Any(row => ReferenceEquals(row, prospective));
    }

    public TimeAttackPlacement Finish(bool cleared, string characterDefinition, int difficulty)
        => Finish(cleared, [characterDefinition], TeamMode.Single, difficulty);

    public TimeAttackPlacement Finish(bool cleared, IReadOnlyList<string> teamDefinitions, TeamMode teamMode, int difficulty)
    {
        // Reject an unrepresentable source before writing, even if that row would be displaced.
        var result = SaveResult(cleared, teamDefinitions, teamMode, difficulty, legacy: true);
        return new(result.Place, result.Ranking.Select(row => row.LegacyRow()).ToArray());
    }

    public PublishedRankingPlacement FinishPublished(bool cleared, string characterDefinition, int difficulty)
        => FinishPublished(cleared, [characterDefinition], TeamMode.Single, difficulty);

    public PublishedRankingPlacement FinishPublished(bool cleared, IReadOnlyList<string> teamDefinitions, TeamMode teamMode, int difficulty)
        => SaveResult(cleared, teamDefinitions, teamMode, difficulty, legacy: false);

    private PublishedRankingPlacement SaveResult(bool cleared, IReadOnlyList<string> teamDefinitions,
        TeamMode teamMode, int difficulty, bool legacy)
    {
        if (finished) throw new InvalidOperationException("The campaign has already been saved.");
        if (teamDefinitions.Count == 0) throw new ArgumentException("A campaign result needs a selected fighter.", nameof(teamDefinitions));
        var stats = Read(path);
        var mode = Mode(stats);
        var records = ReadRanking(mode);
        if (legacy)
            foreach (var record in records) record.RequireLegacyRange();
        var characters = teamDefinitions.Select(CharacterKey).ToArray();
        string lead = characters[0];
        double time = ElapsedTicks / 60d;
        stats["playtime"] = Round(Number(stats["playtime"]) + time);
        mode["playtime"] = Round(Number(mode["playtime"]) + time);
        // A failed run initializes a missing total, but does not normalize an existing legacy value.
        if (!cleared && !mode.ContainsKey("clear")) mode["clear"] = 0;
        if (cleared)
        {
            mode["clear"] = Increment(mode["clear"]);
            IncrementLeader(mode, lead);
        }

        int place = 0;
        if (ShouldRank(cleared))
        {
            var entry = new PublishedRankingRecord(score, Round(time), wins, losses, consecutive, "", characters, (int)teamMode, difficulty);
            var combined = Sort(records.Append(entry));
            records = (visible > 0 ? combined.Take(visible) : combined).ToArray();
            place = Array.FindIndex(records, row => ReferenceEquals(row, entry)) + 1;
            // Keep an empty list in memory for public callers. Go marshals an
            // empty selection read from an old record as a nil slice on disk.
            var ranking = JsonSerializer.SerializeToNode(records, Json)!.AsArray();
            for (int i = 0; i < records.Length; i++)
                if (records[i].Characters.Count == 0) ranking[i]!["chars"] = null;
            mode["ranking"] = ranking;
        }
        Write(path, stats);
        finished = true;
        return new(place, records);
    }

    private bool ShouldRank(bool cleared) => rankingType switch
    {
        "time" => cleared,
        "score" => score != 0,
        "win" => wins != 0,
        _ => false,
    };

    private IEnumerable<PublishedRankingRecord> Sort(IEnumerable<PublishedRankingRecord> records) => rankingType switch
    {
        "time" => records.OrderBy(row => row.Time),
        "score" => records.OrderByDescending(row => row.Score),
        _ => records.OrderByDescending(row => row.Win).ThenByDescending(row => row.Score),
    };

    public void SaveName(int place, string initials)
    {
        string name = initials.Trim();
        if (place <= 0 || name.Length == 0) return;
        var stats = Read(path);
        if (Mode(stats)["ranking"] is not JsonArray ranking || place > ranking.Count ||
            ranking[place - 1] is not JsonObject row)
            return;
        row["name"] = name;
        Write(path, stats);
    }

    /// <summary>Reads the saved rows without opening or writing a campaign. Null means the mode has no published table.</summary>
    public static IReadOnlyList<TimeAttackRecord>? ReadPublishedRanking(DesktopStartupPlan startup, string mode)
        => ReadPublishedTable(startup, mode)?.Select(row => row.LegacyRow()).ToArray();

    /// <summary>Reads the original 64-bit table without modifying it. Missing tables return null.</summary>
    public static IReadOnlyList<PublishedRankingRecord>? ReadPublishedTable(DesktopStartupPlan startup, string mode)
    {
        var stats = Read(Path.GetFullPath(startup.StatsPath, startup.ContentRoot));
        if (stats["modes"] is not JsonObject modes || modes[mode] is not JsonObject entry ||
            entry["ranking"] is not { } ranking)
            return null;
        return ranking is JsonArray ? ReadRanking(entry) : [];
    }

    public static string CharacterKey(string definition) =>
        Path.GetFileNameWithoutExtension(definition.Replace('\\', '/')).ToLowerInvariant();

    private static PublishedRankingRecord[] ReadRanking(JsonObject mode) =>
        mode["ranking"] is JsonArray rows ? rows.Select(ReadRow).ToArray() : [];

    // The original reads each field independently. Sparse rows occupy a place,
    // and nil slices are written back as JSON null, not as an empty array.
    private static PublishedRankingRecord ReadRow(JsonNode? value)
    {
        var row = value as JsonObject;
        var characters = row?["chars"] as JsonArray;
        return new(Integer(row?["score"]), Number(row?["time"]), Integer(row?["win"]),
            Integer(row?["lose"]), Integer(row?["consecutive"]), Text(row?["name"]),
            characters is null ? [] : characters.Select(Text).ToArray(),
            unchecked((int)Integer(row?["tmode"])), unchecked((int)Integer(row?["ailevel"])));
    }

    private static void IncrementLeader(JsonObject mode, string lead)
    {
        // Go writes "clearcount."+defKey via sjson. A dot denotes a path only
        // here; the ranked character name still retains the full defKey.
        var path = lead.Split('.');
        int remainingSlots = 65536;
        JsonNode? branch = mode["clearcount"];
        if (branch is not (JsonObject or JsonArray))
            mode["clearcount"] = branch = Container(path[0]);
        for (int i = 0; i < path.Length; i++)
        {
            string part = path[i];
            bool last = i + 1 == path.Length;
            if (branch is JsonArray list)
            {
                if (!IsIndex(part)) return; // sjson does not replace an existing array with a named field.
                // An empty or -1 array segment appends on a subsequent write.
                // Only an explicit 0 can change the first leader's counter.
                int index = list.Count;
                if ((part is not ("" or "-1") &&
                     !int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out index))
                    || index - list.Count >= remainingSlots)
                    throw new JsonException("Character index exceeds the supported clear-count table size.");
                while (list.Count <= index) { list.Add(null); remainingSlots--; }
                if (last) { list[index] = Increment(list[index]); return; }
                if (list[index] is not (JsonObject or JsonArray)) list[index] = Container(path[i + 1]);
                branch = list[index];
            }
            else
            {
                var fields = branch!.AsObject();
                if (last) { fields[part] = Increment(fields[part]); return; }
                if (fields[part] is not (JsonObject or JsonArray)) fields[part] = Container(path[i + 1]);
                branch = fields[part];
            }
        }

        static bool IsIndex(string key) => key == "-1" || key.All(char.IsAsciiDigit);
        static JsonNode Container(string key) => IsIndex(key) ? new JsonArray() : new JsonObject();
    }


    private static string Text(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : "";

    private static JsonObject Read(string path) => File.Exists(path) && new FileInfo(path).Length > 0
        ? JsonNode.Parse(File.ReadAllText(path))!.AsObject() : new();

    private JsonObject Mode(JsonObject root) => Object(Object(root, "modes"), mode);

    private static JsonObject Object(JsonObject parent, string key)
    {
        if (parent[key] is JsonObject child) return child;
        child = new();
        parent[key] = child;
        return child;
    }

    // Match gjson's distinct Int and Float conversions. Both accept boolean
    // values; a quoted decimal is not a valid integer even if it is a valid time.
    private static long Integer(JsonNode? node)
    {
        if (node is not JsonValue value) return 0;
        if (value.TryGetValue<long>(out var exact)) return exact;
        if (value.TryGetValue<string>(out var text))
        {
            var digits = text.AsSpan(text.StartsWith('-') ? 1 : 0);
            if (digits.IsEmpty || digits.ContainsAnyExceptInRange('0', '9')) return 0;
            if (long.TryParse(text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var parsed))
                return parsed;
            throw new JsonException("String counter exceeds the supported integer range.");
        }
        if (value.TryGetValue<bool>(out var flag)) return flag ? 1 : 0;
        // Do not round overflow to Int64.MinValue through a double conversion.
        if (!value.TryGetValue<decimal>(out var number) || number < long.MinValue || number > long.MaxValue)
            throw new JsonException("Numeric counter exceeds the supported integer range.");
        return (long)number;
    }

    private static long Increment(JsonNode? node)
    {
        long value = Integer(node);
        return value == long.MaxValue ? throw new JsonException("Clear counter exhausted.") : value + 1;
    }

    private static double Number(JsonNode? node)
    {
        if (node is not JsonValue value) return 0;
        if (value.TryGetValue<double>(out var number))
            return double.IsFinite(number) ? number : throw new JsonException("Statistics value is not finite.");
        if (value.TryGetValue<bool>(out var flag)) return flag ? 1 : 0;
        const NumberStyles style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent;
        if (!value.TryGetValue<string>(out var text) ||
            !double.TryParse(text, style, CultureInfo.InvariantCulture, out number)) return 0;
        return double.IsFinite(number) ? number : throw new JsonException("Statistics value is not finite.");
    }

    private static double Round(double number) => Math.Round(number * 100, MidpointRounding.AwayFromZero) / 100;

    private static void Write(string path, JsonObject stats)
    {
        string directory = Path.GetDirectoryName(path)!;
        Directory.CreateDirectory(directory);
        string temporary = Path.Combine(directory, Path.GetRandomFileName());
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream) JsonSerializer.Serialize(stream, stats, Json);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}

/// <summary>One Time Attack run, including retries and ranking by clear time.</summary>
public sealed class TimeAttackRun(DesktopStartupPlan startup) : CampaignRunStatistics(startup, "timeattack", "time");
