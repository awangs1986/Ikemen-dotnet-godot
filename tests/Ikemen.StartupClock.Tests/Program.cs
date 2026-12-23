using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Godot;

if (args.Length != 1 || !Path.IsPathFullyQualified(args[0]) || Path.Exists(args[0]))
    throw new ArgumentException("Specify a fresh absolute evidence directory.");
string root = Directory.CreateDirectory(args[0]).FullName;
string scene = Path.Combine(root, "scenario.json");
string file = Path.Combine(root, "clock.json");
string trace = Path.Combine(root, "trace.json");
string receipt = trace + ".startup-clock.json";
const string original = """{"schema":1,"id":"clock-unit","entry":"game","seed":783,"ui_from_startup":true,"limits":{"ui":500,"battle":500},"input":[]}""";
File.WriteAllText(scene, original);
string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
string binding = Hash(scene);
var results = new List<string>();
void Check(bool ok, string label)
{
    if (!ok) throw new Exception("Unexpected condition: " + label);
    results.Add(label);
}
void Reject(string label, Action action)
{
    try { action(); }
    catch (Exception e) when (e is InvalidDataException or InvalidOperationException or FormatException or IOException or JsonException)
    {
        results.Add(label);
        return;
    }
    throw new Exception("Expected rejection: " + label);
}

string Row(string role, string phase, int ordinal, ulong elapsed) =>
    JsonSerializer.Serialize(new { role, phase, ordinal, elapsed_us = elapsed });
string initial = Row("initial", "startup", 0, 0);
string motif = Row("check", "motif-fight", 0, 19_999);
string roster = Row("check", "roster", 1, 20_000);
string reset = Row("reset", "roster", 1, 20_002);
string menu = Row("check", "menu-start", 0, 40_001);
string Body(params string[] reads) => "{\"schema\":1,\"scenario_sha256\":\"" + binding + "\",\"reads\":[" + string.Join(",", reads) + "]}";
string valid = Body(initial, motif, roster, reset, menu);
StartupClockTape Load(string json, string? hash = null)
{
    File.WriteAllText(file, json);
    return StartupClockTape.Open(file, hash ?? Hash(file), scene, trace);
}

// The caller requests a reset only on the live 20 ms comparison. No decisions enter the tape.
int Consume(StartupClockTape clock)
{
    ulong deadline = clock.Read("initial", "startup", 0) + 20_000;
    int due = 0;
    foreach (var (phase, ordinal) in new[] { ("motif-fight", 0), ("roster", 1), ("menu-start", 0) })
    {
        if (clock.Read("check", phase, ordinal) < deadline) continue;
        due++;
        deadline = clock.Read("reset", phase, ordinal) + 20_000;
    }
    clock.Finish();
    return due;
}

Check(StartupClockTape.FromEnvironment(() => throw new Exception("Ordinary launch inspected diagnostic gates")) is null,
    "default-disabled");
Reject("missing-path", () => StartupClockTape.Open(null, binding, scene, trace));
Reject("missing-tape-hash", () => StartupClockTape.Open(file, null, scene, trace));
Reject("absent-trace", () => StartupClockTape.Open(file, binding, scene, null));
Reject("absent-scenario", () => StartupClockTape.Open(file, binding, null, trace));
Reject("bad-pin", () => Load(valid, new string('0', 64)));
Reject("scenario-mismatch", () => Load(valid.Replace(binding, new string('0', 64))));
Reject("unexpected-decision", () => Load(valid.Replace("\"reads\":", "\"due\":true,\"reads\":")));
Reject("duplicate-field", () => Load(valid.Replace("\"schema\":", "\"schema\":1,\"schema\":")));
Reject("unknown-schema", () => Load(valid.Replace("\"schema\":1", "\"schema\":2")));
Reject("excessive-bytes", () => Load(new string(' ', 1_048_577)));
Reject("excessive-count", () => Load(Body(Enumerable.Repeat(initial, 8193).ToArray())));
Reject("invalid-initial", () => Load(Body(Row("initial","startup",0,1),motif,menu)));
Reject("time-regression", () => Load(Body(initial,roster,motif)));
Reject("overflow", () => Load(Body(initial,motif,Row("check","menu-start",0,ulong.MaxValue))));
Reject("wrong-phase", () => Consume(Load(valid.Replace("motif-fight","roster"))));
Reject("wrong-ordinal", () => Consume(Load(valid.Replace("\"ordinal\":1","\"ordinal\":2"))));
Reject("wrong-role", () => Consume(Load(valid.Replace("reset","check"))));
Reject("missing-reset", () => Consume(Load(Body(initial,motif,roster,menu))));
Reject("unexpected-reset", () => Consume(Load(Body(initial,motif,Row("reset","motif-fight",0,19_999),roster,reset,menu))));
Reject("exhausted", () => Consume(Load(Body(initial,motif,roster,reset))));
Reject("trailing", () => Consume(Load(Body(initial,motif,roster,reset,menu,menu))));
var frozen = Load(valid);
Reject("changed-trace", () => frozen.LockScenario(scene,trace+".other"));
File.WriteAllText(scene,original.Replace("783","784"));
Reject("changed-scenario", () => frozen.LockScenario(scene,trace));
foreach (var (label,badScene) in new[] {
    ("engine",original.Replace("game","engine")),
    ("no-startup",original.Replace("true","false")),
    ("network",original.Replace("\"input\":[]","\"input\":[],\"delay_input\":[]"))
})
{
    File.WriteAllText(scene,badScene);
    Reject(label, () => Load(valid.Replace(binding,Hash(scene))));
}
File.WriteAllText(scene,original);
File.WriteAllText(file,valid);
Environment.SetEnvironmentVariable("IKEMEN_STARTUP_CLOCK",file);
Environment.SetEnvironmentVariable("IKEMEN_STARTUP_CLOCK_SHA256",Hash(file));
Environment.SetEnvironmentVariable("IKEMEN_ACCEPTANCE_SCENARIO",scene);
Environment.SetEnvironmentVariable("IKEMEN_ACCEPTANCE_TRACE",trace);
Reject("host-not-authorized", () => StartupClockTape.FromEnvironment(() => false));
Check(!File.Exists(receipt),"rejections-emit-no-success");
var active = StartupClockTape.FromEnvironment(() => true)!;
using (active.LockScenario(scene,trace))
    Check(Consume(active)==1,"below-equal-and-after-reset");
Reject("read-after-finish", () => active.Read("check","roster",1));
Reject("repeat-finish",active.Finish);
Reject("receipt-exists", () => Load(valid));
using var doc=JsonDocument.Parse(File.ReadAllBytes(receipt));
var body=doc.RootElement;
Check(body.GetProperty("clock_sha256").GetString()==Hash(file) &&
      body.GetProperty("scenario_sha256").GetString()==binding &&
      body.GetProperty("read_count").GetInt32()==5 && !File.Exists(trace), "explicit-identity-no-game-trace");
Console.WriteLine(JsonSerializer.Serialize(new { pass = true, cases = results, count = results.Count }));
