using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

string dest = Path.GetFullPath(args[1]);
string game = Path.Combine(dest, "game");
ZipFile.ExtractToDirectory(args[0], game);
const string hero = "chars/hit-confirm/robot.def", probe = "chars/hit-confirm/observe.def";
const string baseConfig = "reference/config.ini", config = "reference/observe.ini";
var settings = File.ReadAllText(Path.Combine(game, baseConfig));
File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, hero))
    .Replace("[Info]", "[Info]\nikemenversion = 1.0")
    .Replace("st4 = round.cns", "st4 = round.cns\nst5 = reject.cns"));
var jobs = JsonSerializer.Deserialize<Job[]>(File.ReadAllText(Path.Combine(dest, "jobs.json")))!;
foreach (var job in jobs)
{
    string dir = Path.Combine(dest, job.Name);
    Directory.CreateDirectory(dir);
    File.WriteAllText(Path.Combine(game, "chars/hit-confirm/reject.cns"), job.Script);
    File.WriteAllText(Path.Combine(game, config), settings + $"\n[Debug]\nConsoleRows = {job.Rows}\n");
    var match = MatchDefinition.Load(game, probe, hero, "stages/robot-duel.def", "reference/fight.def", config).Start(783);
    object Step(FightingMatch run)
    {
        var saved = Console.Out;
        using var stdout = new StringWriter();
        Console.SetOut(stdout);
        try
        {
            var f = run.Step(new(run.NextFrame, InputBits.None, InputBits.None));
            if (f.Contacts.Count > 0 || f.RoundState != 2 || f.RoundRestarted)
                throw new InvalidOperationException(job.Name + " unexpected match conditions");
            var a = f.Player1;
            return new
            {
                T = f.ScriptGameTime, f.Tick, f.RngState,
                a.Life, a.State, a.Action, P = a.PowerMeter.Points,
                Log = a.DebugClipboard?.ToArray() ?? [],
                Other = f.Player2.DebugClipboard?.ToArray() ?? [],
                Warnings = run.ConsoleHistory.ToArray(), Stdout = stdout.ToString()
            };
        }
        finally
        {
            Console.SetOut(saved);
        }
    }
    var rows = new List<object>();
    var cuts = new List<(int, FightingMatchSnapshot)>();
    for (int i = 0; i < 5; ++i)
    {
        rows.Add(Step(match));
        if (i is 1 or 2) cuts.Add((i + 1, match.CaptureSnapshot()));
    }
    File.WriteAllText(Path.Combine(dir, "frames.json"), JsonSerializer.Serialize(rows));
    foreach (var (cut, frozen) in cuts)
    {
        var fork = frozen.Restore();
        var restored = JsonSerializer.Serialize(Enumerable.Range(cut, rows.Count - cut).Select(_ => Step(fork)).ToArray());
        File.WriteAllText(Path.Combine(dir, $"restore-{cut}.json"), restored);
        if (restored != JsonSerializer.Serialize(rows.Skip(cut)))
            throw new InvalidOperationException(job.Name + " restore after " + cut);
    }
}
record Job(string Name, string Script, int Rows);
