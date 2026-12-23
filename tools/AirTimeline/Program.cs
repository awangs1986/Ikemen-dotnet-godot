using System.Text.Json;
using Ikemen.Core.Animation;
using Ikemen.Core.Content;

var options = new Dictionary<string, string>();
for (int i = 0; i < args.Length; i += 2)
{
    if (i + 1 >= args.Length || args[i] is not ("--root" or "--def" or "--config" or "--action"
        or "--tick" or "--count" or "--phase") || !options.TryAdd(args[i], args[i + 1]))
        return Usage();
}
string phase = options.GetValueOrDefault("--phase", "all");
if (!options.TryGetValue("--root", out string? root) || !options.TryGetValue("--def", out string? definition)
    || !int.TryParse(options.GetValueOrDefault("--action"), out int number)
    || !int.TryParse(options.GetValueOrDefault("--tick", "0"), out int start) || start < 0
    || !int.TryParse(options.GetValueOrDefault("--count", "1"), out int count) || count < 1
    || phase is not ("all" or "state" or "display" or "next")) return Usage();

try
{
    var package = new CharacterPackageImporter(root, definition, options.GetValueOrDefault("--config")).Reload();
    var cursor = AirActionTable.Load(root, package)[number].CreateCursor();
    for (int i = 0; i < start; i++) cursor.Advance();
    for (int i = 0; i < count; i++)
    {
        var state = cursor.State;
        cursor.Advance();
        var row = new Dictionary<string, object?> { ["action"] = number, ["tick"] = (long)start + i };
        if (phase is "all" or "state") row.Add("state", View(state));
        if (phase is "all" or "display") row.Add("display", View(cursor.Presented));
        if (phase is "all" or "next") row.Add("next", View(cursor.State));
        Console.WriteLine(JsonSerializer.Serialize(row));
    }
    return 0;
}
catch (Exception error) when (error is CharacterImportException or KeyNotFoundException or IOException
                              or UnauthorizedAccessException or ArgumentException)
{
    Console.Error.WriteLine(error.Message);
    return 1;
}

static object? View(AirFrameSample sample)
{
    var f = sample.Element;
    if (f is null) return null;
    static IEnumerable<float[]> BoxCoordinates(IEnumerable<AirBox> boxes) =>
        boxes.Select(b => new[] { b.Left, b.Top, b.Right, b.Bottom });
    return new {
        element = sample.ElementIndex, elementTime = sample.ElementTime, time = sample.Time,
        animTime = sample.AnimTime, loopEnd = sample.LoopEnd,
        group = f.Group, number = f.Number, offsetX = f.OffsetX, offsetY = f.OffsetY,
        duration = f.Duration, flipX = f.FlipX, flipY = f.FlipY,
        attack = BoxCoordinates(f.AttackBoxes), hurt = BoxCoordinates(f.HurtBoxes),
        source = f.Source, sourceLine = f.SourceLine
    };
}

static int Usage()
{
    Console.Error.WriteLine("AirTimeline --root GAME_ROOT --def CHARACTER.def [--config GAME.ini] --action NUMBER"
        + " [--tick FIRST] [--count TICKS] [--phase all|state|display|next]");
    return 2;
}
