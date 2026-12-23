using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Content;
using Ikemen.Core.States;

var options = new Dictionary<string,string>();
for (int i = 0; i < args.Length; i += 2)
    if (i + 1 >= args.Length || args[i] is not ("--root" or "--def" or "--input" or "--config")
        || !options.TryAdd(args[i], args[i + 1])) return Usage();
if (!options.TryGetValue("--root", out var root) || !options.TryGetValue("--def", out var definition)
    || !options.TryGetValue("--input", out var tape)) return Usage();

var format = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
try
{
    var package = new CharacterPackageImporter(root, definition, options.GetValueOrDefault("--config")).Reload();
    var fighter = FighterStateProgram.Load(root, package).CreateFighter();
    var executions = new List<StateExecution>();
    fighter.ControllerExecuted += executions.Add;
    using var input = JsonDocument.Parse(File.ReadAllBytes(tape));
    var frames = new List<object>();
    foreach (var tick in input.RootElement.EnumerateArray())
    {
        executions.Clear();
        fighter.Step((InputBits)tick.GetProperty("input").GetInt16(), tick.GetProperty("facing").GetInt32(),
            tick.GetProperty("roundState").GetInt32());
        var cursor = fighter.Animation;
        frames.Add(new {
            state = fighter.StateNumber, time = fighter.StateTime, action = fighter.ActionNumber,
            airElement = cursor?.State.ElementIndex, elementTime = cursor?.State.ElementTime,
            drawElement = cursor?.Presented.ElementIndex, fighter.Control, fighter.VelocityX,
            fighter.VelocityY, fighter.VelocityZ, executions = executions.ToArray()
        });
    }
    Console.WriteLine(JsonSerializer.Serialize(new { frames }, format));
    return 0;
}
catch (StateCompileException error)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(error.Diagnostic, format));
    return 1;
}
catch (Exception error) when (error is IOException or FormatException or JsonException or KeyNotFoundException
    or ArgumentException or CharacterImportException or InvalidOperationException)
{
    Console.Error.WriteLine(error.Message);
    return 2;
}

static int Usage()
{
    Console.Error.WriteLine("StateInspector --root GAME --def CHARACTER.def [--config GAME.ini] --input TICKS.json");
    return 2;
}
