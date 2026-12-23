using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

// A private test content root. Stage and character data are copied, never edited in the installation.
// Each KFM alias adds only a controlled X/Z placement to the character definition.
if (args.Length != 3 || !OperatingSystem.IsWindows() || Environment.UserInteractive ||
    System.Diagnostics.Process.GetCurrentProcess().SessionId != 0)
    throw new InvalidOperationException("Windows headless content fixture required.");
var root = Directory.GetParent(Environment.CurrentDirectory)?.FullName ?? throw new DirectoryNotFoundException();
if (root != Environment.GetEnvironmentVariable("PI_JOB_ROOT") || Path.GetFileName(Environment.CurrentDirectory) != "driver")
    throw new InvalidOperationException("Private root only.");
var game = Path.Combine(root, "inputs", "game");
if (Directory.Exists(game)) throw new IOException("Occupied content folder.");
var official = Path.GetFullPath(args[1]);
static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
if (Digest(File.ReadAllBytes(typeof(FightingMatch).Assembly.Location)) != args[0])
    throw new InvalidDataException("Core mismatch.");
var manifest = new SortedDictionary<string, string>();
void Install(string key, byte[] data)
{
    var path = Path.Combine(game, key);
    Directory.CreateDirectory(Path.GetDirectoryName(path)!);
    using var stream = File.Open(path, FileMode.CreateNew, FileAccess.Write);
    stream.Write(data);
    manifest.Add(key, Digest(data));
}
using (var assets = JsonDocument.Parse(File.ReadAllBytes("content-members.json")))
{
    foreach (var entry in assets.RootElement.EnumerateArray())
    {
        if (entry.GetProperty("disposition").GetString() != "retained") continue;
        string key = entry.GetProperty("path").GetString()!;
        if (key.StartsWith("lib/", StringComparison.Ordinal)) continue;
        if (key.Contains(':') || key.Contains("..") || key.Contains('\\') || Path.IsPathRooted(key))
            throw new InvalidDataException(key);
        var bytes = File.ReadAllBytes(Path.Combine(official, key));
        if (entry.GetProperty("sha256").GetString() != Digest(bytes)) throw new InvalidDataException(key);
        Install(key, bytes);
    }
}
const string config = "save/depth.ini";
Install(config, Encoding.UTF8.GetBytes("[Config]\nFirstRun=0\nLanguage=en\n[Video]\nEnableModel=1\n"));
var basis = File.ReadAllText(Path.Combine(game, "chars/kfm/kfm.def"), Encoding.Latin1);
if (basis.Split("[Files]").Length != 2) throw new InvalidDataException("Unexpected character definition.");
var gaps = new[] { 0f, 7f, 7.125f, -7f, -7.125f, 24f };
for (int i = 0; i < gaps.Length; i++)
{
    var value = gaps[i].ToString(CultureInfo.InvariantCulture);
    string script = "[StateDef -4]\nif roundState = 2 && timeElapsed = 1 {\n" +
                    "    if playerNo = 1 {PosSet{x:-20;z:0;}}\n" +
                    "    if playerNo = 2 {PosSet{x:20;z:" + value + ";}}\n}";
    Install($"chars/kfm/setup{i}.zss", Encoding.ASCII.GetBytes(script));
    Install($"chars/kfm/setup{i}.def", Encoding.Latin1.GetBytes(basis.Replace("[Files]", $"[Files]\nst1 = setup{i}.zss")));
}

static object Actor(FighterFrame actor) =>
    new { actor.Slot, actor.State, actor.StateTime, actor.Action, actor.Life, actor.Position, actor.StageScale };
static string Advance(FightingMatch match, int tick)
{
    var f = match.IntroPending ? match.StepIntro()
        : match.Step(new(match.NextFrame, tick == 211 ? InputBits.X : InputBits.None, InputBits.None));
    return JsonSerializer.Serialize(new
    {
        visit = tick, f.ScriptGameTime, f.StageAnimationTicks, f.RngState, f.Frame, f.Tick, f.Time,
        players = new[] { Actor(f.Player1), Actor(f.Player2) },
        contacts = f.Contacts.Select(c => new { c.Attacker, c.Target, c.Attack, c.Hurt }).ToArray()
    });
}
var rows = new List<object>();
string Output(string file) => Path.Combine(root, "evidence", file);
foreach (string name in new[] { "stage0", "stageZ", "stage3d", "stage3d_outline" })
    for (int i = 0; i < gaps.Length; i++)
    {
        string fighter = $"chars/kfm/setup{i}.def";
        string stage = $"stages/{name}.def";
        var def = MatchDefinition.Load(game, fighter, fighter, stage, "data/fight.def", config);
        var match = def.StartLive(7919);
        var snapshots = new Dictionary<int, FightingMatchSnapshot>();
        string file = $"{name}-{i}.jsonl";
        var trace = new List<string>();
        for (int t = 0; t < 238; t++)
        {
            if (t is 207 or 212 or 215) snapshots.Add(t, match.CaptureSnapshot());
            trace.Add(Advance(match, t));
        }
        using (var writer = new StreamWriter(File.Open(Output(file), FileMode.CreateNew, FileAccess.Write)))
            foreach (var line in trace) writer.WriteLine(line);
        var restores = new Dictionary<int, int?>();
        foreach (var (start, checkpoint) in snapshots)
        {
            var replay = checkpoint.Restore();
            restores[start] = null;
            for (int t = start; t < trace.Count; t++)
                if (trace[t] != Advance(replay, t)) { restores[start] = t; break; }
        }
        rows.Add(new { name, gap = gaps[i], file, frames = trace.Count, digest = Digest(File.ReadAllBytes(Output(file))),
            def.Stage.Width, def.Stage.Height, def.Stage.GroundLine, model = def.Stage.Model?.Path, restores });
    }
using (var output = File.Open(Output("summary.json"), FileMode.CreateNew, FileAccess.Write))
    JsonSerializer.Serialize(output, new { core = args[0], seed = 7919, manifest, rows, verdict = "depth-captured" });
