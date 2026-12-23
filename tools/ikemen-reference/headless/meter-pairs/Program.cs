// CPU-only test adapter; reuse the normal importer and match snapshot API.
using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

string dest = Path.GetFullPath(args[1]), game = Path.Combine(dest, "game");
ZipFile.ExtractToDirectory(args[0], game);
const string actor = "chars/hit-confirm/robot.def", author = "chars/hit-confirm/meter.def";
const string body = "chars/hit-confirm/body.cns", config = "reference/config.ini";
var settings = File.ReadAllText(Path.Combine(game, config));
File.WriteAllText(Path.Combine(game, author), File.ReadAllText(Path.Combine(game, actor))
    .Replace("[Info]", "[Info]\nikemenversion = 1.0")
    .Replace("st4 = round.cns", "st4 = round.cns\nst5 = meter.cns"));
File.WriteAllText(Path.Combine(game, body), File.ReadAllText(Path.Combine(game, body))
    .Replace("[Data]", "[Data]\ndizzypoints = 713\nguardpoints = 817")
    .Replace("defence = 100", "defence = 200"));
var jobs = JsonSerializer.Deserialize<Job[]>(File.ReadAllText(Path.Combine(dest, "jobs.json")))!;
foreach (var job in jobs)
{
    string dir = Path.Combine(dest, job.Name);
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(game, "chars/hit-confirm/meter.cns"), job.Script);
    File.WriteAllText(Path.Combine(game, config),
        settings.Replace("[Options]", $"[Options]\nDizzy = {job.Dizzy}\nGuardBreak = {job.Guard}") +
        $"\n[Debug]\nConsoleRows = {job.Rows}\n");
    var match = MatchDefinition.Load(game, author, actor, "stages/robot-duel.def",
        "reference/fight.def", config).Start(783);
    object Step(FightingMatch run)
    {
        var f = run.Step(new(run.NextFrame, InputBits.None, InputBits.None));
        if (f.Contacts.Count > 0 || f.RoundState != 2 || f.RoundRestarted)
            throw new InvalidOperationException(job.Name + " unexpected match conditions");
        return new
        {
            T = f.ScriptGameTime, f.Tick, f.RngState, A = f.Player1.Life, B = f.Player2.Life,
            Log = f.Player1.DebugClipboard?.Single(), Warnings = run.ConsoleHistory.ToArray()
        };
    }
    var frames = new List<object>();
    var cuts = new List<(int, FightingMatchSnapshot)>();
    for (int i = 0; i < 11; ++i)
    {
        frames.Add(Step(match));
        if (i is 1 or 2 or 4 or 8) cuts.Add((i + 1, match.CaptureSnapshot()));
    }
    File.WriteAllText(Path.Combine(dir, "frames.json"), JsonSerializer.Serialize(frames));
    foreach (var (cut, frozen) in cuts)
    {
        var fork = frozen.Restore();
        var restored = JsonSerializer.Serialize(Enumerable.Range(cut, frames.Count - cut).Select(_ => Step(fork)).ToArray());
        File.WriteAllText(Path.Combine(dir, $"restore-{cut}.json"), restored);
        if (restored != JsonSerializer.Serialize(frames.Skip(cut)))
            throw new InvalidOperationException(job.Name + " restore after " + cut);
    }
}
record Job(string Name, string Script, int Rows, int Dizzy, int Guard);
