using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Commands;
using Ikemen.Core.Content;

if (args.Length is not (2 or 3))
{
    Console.Error.WriteLine("CommandInspector GAME_ROOT CHARACTER.def [GAME.ini] < input.json");
    return 2;
}
try
{
    var package = new CharacterPackageImporter(args[0], args[1], args.Length == 3 ? args[2] : null).Reload();
    var definition = FighterCommandSet.Load(args[0], package);
    using var tape = JsonDocument.Parse(Console.OpenStandardInput());
    var resolution = tape.RootElement.TryGetProperty("opposingDirections", out var mode)
        ? (OpposingDirectionResolution)mode.GetInt32() : OpposingDirectionResolution.Neutral;
    if (!Enum.IsDefined(resolution)) throw new FormatException("Expected opposingDirections in the range 0–4.");
    var players = new[] { definition.CreatePlayer(resolution), definition.CreatePlayer(resolution) };
    var frames = new List<object>();
    var intervals = players.Select(_ => definition.Names.ToDictionary(
        name => name, _ => new List<ValidInterval>(), StringComparer.Ordinal)).ToArray();
    foreach (var row in tape.RootElement.GetProperty("frames").EnumerateArray())
    {
        var input = row.GetProperty("input");
        var facing = row.GetProperty("facing");
        if (input.GetArrayLength() != 2 || facing.GetArrayLength() != 2)
            throw new FormatException("Expected two inputs and two facing directions per frame.");
        for (int p = 0; p < 2; p++)
        {
            int raw = input[p].GetInt32();
            if (raw is < 0 or > 0x3fff) throw new FormatException("Input outside the original 14-bit layout.");
            players[p].Step((InputBits)raw, facing[p].GetInt32(),
                Paused(row, "hitPause", p), Paused(row, "pauseEnd", p));
            foreach (string name in definition.Names.Where(players[p].IsActive))
            {
                var spans = intervals[p][name];
                int tick = frames.Count;
                if (spans.Count > 0 && spans[^1].last == tick - 1)
                    spans[^1] = spans[^1] with { last = tick };
                else spans.Add(new(tick, tick));
            }
        }
        frames.Add(new { frame = frames.Count, players = players.Select(p => new {
            active = definition.Names.Where(p.IsActive).ToArray(),
            memory = FighterCommandBuffer.CounterNames.Select(p.InputTime).ToArray(),
            previousMemory = FighterCommandBuffer.CounterNames.Select(p.PreviousInputTime).ToArray()
        }).ToArray() });
    }
    Console.WriteLine(JsonSerializer.Serialize(new { counters = FighterCommandBuffer.CounterNames, frames, intervals, diagnostics = definition.Diagnostics },
        new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase }));
    return 0;
}
catch (Exception error) when (error is IOException or CharacterImportException or FormatException
    or JsonException or KeyNotFoundException or InvalidOperationException or ArgumentException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static bool Paused(JsonElement row, string key, int player)
{
    if (!row.TryGetProperty(key, out var flags)) return false;
    if (flags.ValueKind != JsonValueKind.Array || flags.GetArrayLength() != 2)
        throw new FormatException($"Expected two {key} flags.");
    return flags[player].GetBoolean();
}

internal sealed record ValidInterval(int first, int last);
