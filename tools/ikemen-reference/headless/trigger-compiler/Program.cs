using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Content;
using Ikemen.Core.States;

// The original compiles the eight probes after completing its neutral match.
// This reader only loads and compiles them, and never steps a state machine.
string inputs = Path.GetFullPath(args[0]);
var jobs = JsonSerializer.Deserialize<Job[]>(File.ReadAllText(args[1]))!;
var outcomes = new Dictionary<string, object>();
foreach (var job in jobs)
{
    string game = Path.Combine(inputs, job.Case);
    string stem = "chars/reference-walker/probe-" + job.Arm;
    string def = stem + ".def", script = stem + "." + job.Lang;
    if (File.ReadAllText(Path.Combine(game, script), Encoding.UTF8) != job.Script ||
        !File.ReadAllText(Path.Combine(game, def)).Contains("st1 = " + Path.GetFileName(script)))
        throw new InvalidDataException($"Unexpected character files for {job.Name}");

    StateDiagnostic? diagnostic = null;
    string? failure = null;
    try
    {
        var package = new CharacterPackageImporter(game, def, "reference/config.ini", null, "reference/fight.def").Reload();
        FighterStateProgram.Load(game, package);
    }
    catch (StateCompileException e)
    {
        diagnostic = e.Diagnostic;
    }
    catch (Exception e)
    {
        // A crash or a missing asset is never accepted as a parser rejection.
        failure = e.GetType().Name + ": " + e.Message;
    }
    string Digest(string file) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(game, file)))).ToLowerInvariant();
    outcomes.Add(job.Name, new
    {
        Compiled = diagnostic is null && failure is null,
        Failure = failure, Definition = Digest(def), Script = Digest(script),
        diagnostic?.Controller, diagnostic?.Field, diagnostic?.Expression, diagnostic?.Message,
        diagnostic?.SourceLine, diagnostic?.ReportedLine, diagnostic?.State,
        Source = diagnostic is null ? null : Path.GetFileName(diagnostic.Source.Replace('\\', '/'))
    });
}
Console.Write(JsonSerializer.Serialize(outcomes));

record Job(string Name, string Case, string Arm, string Script, string Lang);
