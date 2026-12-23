// Disposable, device-free live controls for the eight initially unobserved routes.
using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

var output = Path.GetFullPath(args[1]);
var root = Path.Combine(output, "game");
ZipFile.ExtractToDirectory(args[0], root);
const string hero = "chars/hit-confirm/robot.def", probe = "chars/hit-confirm/edges.def";
const string stage = "stages/robot-duel.def", fight="reference/fight.def", config="reference/config.ini";
var mods = Path.Combine(root,"chars/hit-confirm");
File.WriteAllText(Path.Combine(root, probe), File.ReadAllText(Path.Combine(root, hero))
    .Replace("[Info]", "[Info]\nikemenversion = 1.0")
    .Replace("st4 = round.cns", "st4 = round.cns\nst5 = edges.cns\nmovelist = primary.txt\nmovelist1 = alternate.txt"));
File.WriteAllText(Path.Combine(mods,"primary.txt"), "first list");
File.WriteAllText(Path.Combine(mods,"alternate.txt"), "second list");
File.WriteAllText(Path.Combine(root,"reference/edges.def"), """
    [Info]
    localcoord = 320,240
    [SceneDef]
    spr =
    startscene = 0
    [Scene 0]
    end.time = 4
    clearcolor = 123, 57, 8
    """);
File.WriteAllText(Path.Combine(root,stage),File.ReadAllText(Path.Combine(root,stage))
    .Replace("autoturn = 1", "autoturn = 0")
    .Replace("[BGDef]", "[BGDef]\nmodel = edges.gltf") + """

    [BGCtrlDef]
    [BGCtrl3D]
    type = Visible
    ctrlid = 17
    time = 0, 96
    value = 1
    """);
File.WriteAllText(Path.Combine(root,"stages/edges.gltf"), """
    {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0,1]}],
     "nodes":[{"extras":{"id":17}},{"extras":{"id":18}}]}
    """);
string[] kinds = ["AfterImageTime","ChangeMoveList","ForceFeedback","ModifyBGCtrl3D",
                  "SprPriority","StoryBoard","TargetFacing","VelMul"];
string[] fields = ["time = 8","value = 1","time = 7\nlo = 143\nhi = 279",
                   "ctrlid = 17\nvalue = 0","value = 7","path = \"reference/edges.def\"",
                   "value = 1","x = -2"];
var startup = DesktopStartup.Load(root, ["-config",config], persist:false);
for (int index = 0; index < kinds.Length; index++)
foreach (var mode in new[]{"active","muted","absent"})
{
    string name = kinds[index].ToLowerInvariant() + "-" + mode;
    string init = index switch
    {
        0 => "type = AfterImage\ntime = 3\nlength = 10\ntimegap = 1\nframegap = 1",
        6 => "type = TargetAdd\nplayerid = (Player(2),ID)",
        7 => "type = VelSet\nx = 1.5",
        _ => "type = Null"
    };
    string controller = mode == "absent" ? "" : $"""
        [State -4, target]
        type = {kinds[index]}
        trigger1 = GameTime = 6{(mode == "muted" ? " && Var(29) = 1" : "")}
        {fields[index]}
        """;
    string script = $"""
        [Statedef -4]
        [State -4, fixture]
        {init}
        trigger1 = GameTime = {(index == 0 ? 5 : 6)}
        {controller}

        [State -4, result]
        type = DisplayToClipboard
        trigger1 = 1
        text = "%d:%d:%d"
        params = (Player(2),Facing), Floor(2 * Vel X), NumTarget
        """;
    File.WriteAllText(Path.Combine(mods,"edges.cns"), script);
    File.WriteAllText(Path.Combine(output,name+".cns"), script);
    var match = MatchDefinition.Load(root,probe,hero,stage,fight,config).Start(783);
    match.SetFightStoryboardLoader(path => ScreenpackStoryboard.Load(startup, path));
    object Sample(FightingMatch run)
    {
        var f = run.Step(new(run.NextFrame,InputBits.None,InputBits.None));
        if (f.Contacts.Count != 0 || f.RoundRestarted) throw new InvalidOperationException(name);
        return new
        {
            T=f.ScriptGameTime, f.Tick, f.RngState, f.Player1.SpritePriority,
            Trail=f.Player1.AfterImages?.Count ?? 0,
            Text=run.CommandLists().Select(m=>m.Text).ToArray(),
            Feedback=f.ForceFeedback, Story=f.Storyboard?.Serial,
            Scene=f.Storyboard?.Definition.Scenes[0].Clear,
            Model=f.StageModel is not null, Hidden=f.StageModel?.HiddenIds?.Order().ToArray(),
            Read=f.Player1.DebugClipboard?.Single(), Warnings=run.ConsoleHistory.ToArray()
        };
    }
    var frames = new List<object>();
    var cuts = new List<(int, FightingMatchSnapshot)>();
    for (int i = 0; i < 12; ++i)
    {
        frames.Add(Sample(match));
        if (i is 1 or 2 or 6) cuts.Add((i + 1, match.CaptureSnapshot()));
    }
    File.WriteAllText(Path.Combine(output,name+".json"), JsonSerializer.Serialize(frames));
    foreach (var (cut, freeze) in cuts)
    {
        var fork = freeze.Restore();
        var copy = JsonSerializer.Serialize(Enumerable.Range(cut, frames.Count - cut).Select(_ => Sample(fork)).ToArray());
        File.WriteAllText(Path.Combine(output,name+"-"+cut+".json"),copy);
        if (copy != JsonSerializer.Serialize(frames.Skip(cut))) throw new InvalidOperationException(name+" restore "+cut);
    }
    Console.WriteLine("PASS "+name);
}
