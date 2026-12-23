using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Content;
using Ikemen.Core.States;

string game = Path.GetFullPath(args[1]);
ZipFile.ExtractToDirectory(args[0], game);
const string hero = "chars/hit-confirm/robot.def", path = "chars/hit-confirm/";
var jobs = JsonSerializer.Deserialize<Job[]>(File.ReadAllText(args[2]))!;
var outcomes = new Dictionary<string, object>();
foreach (var job in jobs)
{
    string probe = path + "observe.def", script = "probe." + job.Language;
    string source = File.ReadAllText(Path.Combine(game, hero))
        .Replace("[Info]", "[Info]\nikemenversion = 1.0")
        .Replace("st4 = round.cns", "st4 = round.cns\nst5 = " + script);
    if (!source.Contains("st5 = " + script)) throw new InvalidOperationException("fixture drift");
    File.WriteAllText(Path.Combine(game, probe), source);
    File.WriteAllText(Path.Combine(game, path + script), job.Script);
    StateDiagnostic? diagnostic = null;
    string? crash = null;
    long? faultTick = null;
    try
    {
        var package = new CharacterPackageImporter(game, probe, "reference/config.ini", null, "reference/fight.def").Reload();
        FighterStateProgram.Load(game, package);
        if (job.Kind == "selfstate" && job.Name.EndsWith("-missing-value"))
        {
            // If compilation did not stop, observe the actual runtime outcome.
            var match = MatchDefinition.Load(game, probe, hero, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini").Start(783);
            for (int i = 0; i < 5; i++)
            {
                faultTick = match.NextFrame;
                match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                faultTick = null;
            }
        }
    }
    catch (StateCompileException e)
    {
        diagnostic = e.Diagnostic;
        if (!diagnostic.Source.Replace('\\','/').EndsWith(script, StringComparison.OrdinalIgnoreCase))
            throw;
    }
    catch (KeyNotFoundException e) when (job.Kind == "selfstate" && job.Name.EndsWith("-missing-value"))
    {
        crash = e.GetType().Name + ": " + e.Message;
    }
    outcomes.Add(job.Name, new
    {
        Compiled = diagnostic is null,
        Failure = crash, FaultInputTick = faultTick,
        diagnostic?.Controller, diagnostic?.Field, diagnostic?.Message,
        diagnostic?.SourceLine, diagnostic?.State
    });
}
Console.Write(JsonSerializer.Serialize(outcomes));

record Job(string Name, string Kind, string Language, string Script);
