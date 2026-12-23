// R14. Run against the extracted release library and a disposable copy of Duel.
// Same causal input as ScopedMoveTimingChecks and CombatParameterChecks, with independent CNS oracles.
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;
using Ikemen.Core.Replay;

bool airOnly = args is [_, _, _, "--air-only"];
if (airOnly) args = args[..3];
if (args is not [var input, var work, var output]) throw new ArgumentException("Input, private content and evidence roots required");
const string folder = "chars/hit-confirm/", robot = folder + "robot.def", target = folder + "probe.def";
const string stage = "stages/robot-duel.def", fight = "reference/fight.def", config = "reference/config.ini";
const int seed = 783;
string Evidence(string file) => Path.Combine(output, file);
string Content(string file) => Path.Combine(work, file);
string Read(string file) => File.ReadAllText(Content(file));
void Add(string file, string value)
{
    using var writer = new StreamWriter(new FileStream(Content(file), FileMode.CreateNew));
    writer.Write(value);
}
static string Replace(string text, string old, string value, int count = 1)
{
    if (text.Split(old, StringSplitOptions.None).Length != count + 1) throw new InvalidDataException($"Fixture drift: {old}");
    return text.Replace(old, value, StringComparison.Ordinal);
}
foreach (var path in Directory.EnumerateFiles(input, "*", SearchOption.AllDirectories))
{
    var destination = Content(Path.GetRelativePath(input, path));
    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
    File.Copy(path, destination);
}
string Distance(int gap)
{
    string name = $"stages/d{gap}.def";
    Add(name, Replace(Replace(Read(stage), "p1startx = -52", "p1startx = -20"), "p2startx = 52", $"p2startx = {gap-20}"));
    return name;
}
var near = Distance(40);
var source = Read(robot);
var moves = Replace(Read(folder+"moves.cns"), "pausetime = 3,5", "pausetime = 3 + Random % 1,5", 2);
var sweep = Replace(Read(folder+"round.cns"), "ground.type = Trip", "guard.hittime = 6\nground.type = Trip");
Add(folder+"base.cns", moves);
Add(folder+"sweep.cns", sweep);
var probe = Replace(Replace(source, "st = moves.cns", "st = base.cns"), "st4 = round.cns", "st4 = sweep.cns");
Add(target, probe);
int first = moves.IndexOf("3 + Random % 1,5", StringComparison.Ordinal);
Add(folder+"a.cns", moves[..first]+"6 + Random % 1,8"+moves[(first+"3 + Random % 1,5".Length)..]);
Add(folder+"b.cns", Replace(sweep, "guard.hittime = 6", "guard.hittime = 11"));
Add(folder+"a.def", Replace(probe,"st = base.cns","st = a.cns"));
Add(folder+"b.def", Replace(probe,"st4 = sweep.cns","st4 = b.cns"));
var setup = MatchDefinition.Load(work, target, robot, near, fight, config, matchWins: 2).Setup;
var a = new MoveTimingParameters { Character = target, State = 200, HitPause = new() { AttackerOnHit = 6, DefenderOnHit = 8 } };
var b = new MoveTimingParameters { Character = target, State = 230, GuardHitTime = 11 };
CombatParameters Config(string name, CombatParameters parameters)
{
    string file = Evidence(name+".json");
    File.WriteAllText(file, JsonSerializer.Serialize(parameters));
    var parsed = CombatParameters.Read(file);
    if (parameters != parsed) throw new InvalidDataException("Parameter round trip changed "+name);
    return parsed;
}
var ab = Config("AB", new() { Moves = [b,a] });
var variants = new Dictionary<string, CombatParameters?> {
    ["default"] = null, ["A"] = Config("A", new() { Moves = [a] }), ["B"] = Config("B", new() { Moves = [b] }),
    ["AB"] = ab, ["restored"] = null
};
var results = new List<object>();
int status = 0, samples = 0;
void Require(bool ok, string detail)
{
    if (!ok) throw new Difference(detail);
}
void Case(string name, Action run)
{
    if (airOnly && name != "AIR") return;
    try { run(); results.Add(new { name, verdict = "pass" }); }
    catch (Exception e)
    {
        int code = e is Difference ? 1 : 2;
        status = Math.Max(status,code);
        results.Add(new { name, verdict = code==1 ? "difference" : "unavailable", error = e.ToString() });
    }
}
void Log(string key, object value) => File.AppendAllText(Evidence("observations.jsonl"), JsonSerializer.Serialize(new {key,value})+"\n");
void Save(string key, CombatFrame[] frames)
{
    CombatTrace.WriteDetails(Evidence(key+".json"),frames);
    samples += frames.Length;
    var contacts = frames.Where(x=>x.Contacts.Count>0).Select(x=>new { x.Frame, x.Tick, x.RngState, x.Player1.State,
        x.Player1.HitPauseTime, x.Player2.Hit.Shake, x.Player2.Hit.HitTime, x.Player2.Hit.ControlTime, x.Contacts });
    Log(key,new {count=frames.Length,contacts});
}
static string? Diff(JsonNode? left, JsonNode? right, string path)
{
    if (JsonNode.DeepEquals(left,right)) return null;
    if (left is JsonObject l && right is JsonObject r)
        foreach (var prop in l.Select(x=>x.Key).Union(r.Select(x=>x.Key)))
            if (Diff(l[prop],r[prop],path+"."+prop) is string field) return field;
    if (left is JsonArray u && right is JsonArray v && u.Count==v.Count)
        for (int i=0;i<u.Count;i++) if (Diff(u[i],v[i],$"{path}[{i}]") is string field) return field;
    return $"{path} expected {left}, actual {right}";
}
void Same(string key, CombatFrame[] expected, CombatFrame[] actual)
{
    Require(expected.Length==actual.Length,key+" sample count");
    for (int i=0;i<expected.Length;i++)
    {
        var l = JsonSerializer.SerializeToUtf8Bytes(expected[i]);
        var r = JsonSerializer.SerializeToUtf8Bytes(actual[i]);
        if (!l.AsSpan().SequenceEqual(r))
            Require(false,Diff(JsonNode.Parse(l),JsonNode.Parse(r),$"{key}[{i}]") ?? key+" serialization mismatch");
    }
}
FightingMatch Training(MatchDefinition definition, bool guard)
{
    var m = definition.StartTraining(seed);
    for (int i=0;i<180 && m.IntroPending;i++) m.StepIntro();
    Require(!m.IntroPending,"training intro limit");
    if (guard) m.SetTrainingDummy(new(Guard: TrainingDummyGuard.All));
    return m;
}
TwoPlayerInputFrame[] Tape(InputBits button) => Enumerable.Range(0,60).Select(i=>new TwoPlayerInputFrame(i,i==6?button:0,0)).ToArray();
CombatFrame[] Play(string key, MatchDefinition definition, TwoPlayerInputFrame[] tape, bool guard=false)
{
    var m = Training(definition,guard);
    var frames = tape.Select(x=>m.Step(x)).ToArray();
    Save(key,frames);
    return frames;
}
foreach (var button in new[] {InputBits.A,InputBits.C})
foreach (string kind in new[] {"hit","guard","whiff","other"})
{
    string key = $"{button}-{kind}";
    Case(key, () => {
        bool guard = kind=="guard", isA = button==InputBits.A;
        var selected = setup with { Stage = kind=="whiff" ? stage : near, Player1 = kind=="other" ? robot : target };
        var tape = Tape(button);
        var control = selected.Load(work);
        var baseline = Play(key+"-control",control,tape,guard);
        int contact = Array.FindIndex(baseline,x=>x.Contacts.Count>0);
        Require(baseline.Any(x=>x.Player1.State==(isA?200:230) && x.Player1.Hit.Attack.Count>0),"missing active attack");
        Require(kind=="whiff" ? contact<0 : contact>=0 && baseline.SelectMany(x=>x.Contacts).Count()==1 &&
            baseline[contact].Contacts.Single() is { Attacker: 1, Target: 2 } c && c.Guarded==guard,"wrong contact");
        var oracle = baseline;
        if ((isA && kind=="hit") || (!isA && guard))
        {
            oracle = Play(key+"-authored",(selected with { Player1=folder+(isA?"a":"b")+".def" }).Load(work),tape,guard);
            Same(key+" before contact",baseline[..contact],oracle[..contact]);
            var old = baseline[contact]; var changed = oracle[contact];
            Require(changed.Contacts.Count==1 && old.RngState==changed.RngState,"contact or RNG changed");
            int Exit(CombatFrame[] rows) => Array.FindIndex(rows,contact+1,x=>x.Player2.State==151) is int enter && enter>=0
                ? Array.FindIndex(rows,enter+1,x=>x.Player2.State!=151) : -1;
            if (isA)
                Require(changed.Player1.HitPauseTime-old.Player1.HitPauseTime==3 && changed.Player2.Hit.Shake-old.Player2.Hit.Shake==3,"A pause delta");
            else
            {
                Log(key+"-guard-end",new {baseline=Exit(baseline),authored=Exit(oracle)});
                Require(old.Player2.Hit.HitTime==6 && changed.Player2.Hit.HitTime==11 && Exit(baseline)>contact &&
                    Exit(oracle)-Exit(baseline)==5,"B guard stun duration");
            }
        }
        foreach (var (name,parameters) in variants)
        {
            var other = Training(control,guard);
            var match = Training((selected with {CombatParameters=parameters}).Load(work),guard);
            var tested = new CombatFrame[tape.Length]; var sibling = new CombatFrame[tape.Length];
            for (int i=0;i<tape.Length;i++) { tested[i]=match.Step(tape[i]); sibling[i]=other.Step(tape[i]); }
            Save(key+"-"+name,tested); Save(key+"-"+name+"-sibling",sibling);
            Same(key+"-"+name+"-sibling",baseline,sibling);
            Same(key+"-"+name, name.Contains(isA?'A':'B') ? oracle : baseline,tested);
        }
    });
}
Case("priority", () => {
    var global = new HitPauseParameters {AttackerOnHit=4, DefenderOnHit=7};
    var both = (setup with {CombatParameters=ab with {HitPause=global}}).Load(work);
    var wide = (setup with {CombatParameters=new(){HitPause=global}}).Load(work);
    foreach (var button in new[]{InputBits.A,InputBits.C})
    {
        var tape = Tape(button);
        var actual = Play("priority-"+button,both,tape);
        var wider = Play("wide-"+button,wide,tape);
        var normal = Play("priority-default-"+button,setup.Load(work),tape);
        var scoped = Play("priority-scoped-"+button,(setup with {CombatParameters=ab}).Load(work),tape);
        Same("priority "+button,button==InputBits.A?scoped:wider,actual);
        int k = Array.FindIndex(normal,x=>x.Contacts.Count>0);
        Require(k>=0 && wider[k].Player1.HitPauseTime-normal[k].Player1.HitPauseTime==1 &&
            wider[k].Player2.Hit.Shake-normal[k].Player2.Hit.Shake==2,"wide pause missing");
    }
    Require(new CombatParameters {Moves=[a,b]}==ab,"rule order changed definition");
});
Case("control", () => {
    Add("reference/fifty.def",Replace(Read(fight),"ctrl.time = 2","ctrl.time = 50"));
    Add("reference/fiftyone.def",Replace(Read(fight),"ctrl.time = 2","ctrl.time = 51"));
    var original = setup with { Fight="reference/fifty.def" };
    CombatFrame[] Run(string name, MatchSetup conf)
    {
        var m = conf.Load(work).StartLive(seed);
        var frames = Enumerable.Range(0,64).Select(i=>m.IntroPending ? m.StepIntro() : m.Step(new(m.NextFrame,0,0))).ToArray();
        Save(name,frames);
        return frames;
    }
    int First(CombatFrame[] rows) => Array.FindIndex(rows,x=>x.RoundState==2 && x.Player1.Control && x.Player2.Control);
    var before = Run("round50",original);
    var after = Run("round51",original with {CombatParameters=new(){Round=new(){ControlTime=51}}});
    Same("ctrl.time oracle",Run("authored51",setup with {Fight="reference/fiftyone.def"}),after);
    Same("ctrl.time restored",before,Run("restored50",original));
    Log("control",new {before=First(before),after=First(after)});
    Require(First(before)==52 && First(after)==53,"control frame 52 -> 53");
});
Case("commands", () => {
    var rows = new Dictionary<string,CombatFrame[]>();
    foreach (var (name,count) in new[]{("default",1),("three",3),("four",4),("restored",1)})
    {
        var definition = (setup with {CombatParameters=count==1 ? null : new(){Commands=new(){BufferTime=count}}}).Load(work);
        var match = definition.Start(seed);
        var frames = Enumerable.Range(0,7).Select(i=>match.Step(new(i,i==0?InputBits.B:0,0))).ToArray();
        Save("buffer-"+name,frames);
        rows.Add(name,frames);
        var active = frames.Select((f,i)=>(f,i)).Where(x=>x.f.Player1.Commands.Contains("neutral_followup")).Select(x=>x.i).ToArray();
        Log("buffer-"+name,active);
        Require(active.SequenceEqual(Enumerable.Range(0,count)) && frames.All(f=>!f.Player2.Commands.Contains("neutral_followup")),"buffer "+name);
    }
    Same("restored CMD",rows["default"],rows["restored"]);
    foreach (var (time,step,expected) in new[]{(9,5,true),(6,5,false),(9,4,false),(9,0,true)})
    {
        var match = (setup with {CombatParameters=new(){Commands=new(){Time=time,StepTime=step}}}).Load(work).Start(seed);
        var frames = Enumerable.Range(0,9).Select(i=>match.Step(new(i,i switch {
            0=>InputBits.Down,3=>InputBits.Down|InputBits.Right,8=>InputBits.Right|InputBits.X,_=>InputBits.None},0))).ToArray();
        Save($"motion-{time}-{step}",frames);
        Require(frames[8].Player1.Commands.Contains("qcf_x")==expected,$"command time {time}, step {step}");
    }
});
Case("yaccel", () => {
    Add(folder+"gravity.cns",Replace(Read(folder+"body.cns"),"yaccel = .44","yaccel = .60"));
    Add(folder+"gravity.def",Replace(probe,"body.cns","gravity.cns",2));
    var far = setup with {Stage=Distance(160)};
    var tape = Tape(InputBits.Up);
    var before = Play("jump44",far.Load(work),tape);
    var after = Play("jump60",(far with {Player1=folder+"gravity.def"}).Load(work),tape);
    (int start,int apex,float y,int land) Measure(CombatFrame[] rows)
    {
        int start = Array.FindIndex(rows,x=>x.Player1.State==50);
        float y = rows.Min(x=>x.Player1.Position.Y);
        return (start,Array.FindIndex(rows,x=>x.Player1.Position.Y==y),y,Array.FindIndex(rows,x=>x.Player1.State==52));
    }
    var old = Measure(before); var changed = Measure(after);
    Log("jump",new {original=new {old.start,old.apex,old.y,old.land}, modified=new {changed.start,changed.apex,changed.y,changed.land}});
    Require(old.start>=6 && old.start==changed.start && old.apex>changed.apex && changed.apex>changed.start &&
        old.y<changed.y && changed.y<0 && old.land>changed.land && changed.land>changed.apex,"jump boundaries");
    Same("jump launch",before[..old.start],after[..old.start]);
    Require(before.Zip(after).All(x=>JsonSerializer.Serialize(x.First.Player2)==JsonSerializer.Serialize(x.Second.Player2)),
        "jump escaped P1");
    Same("jump restore",before,Play("jump-restore",far.Load(work),tape));
});
Case("AIR", () => {
    const string airPath = folder+"robot.air";
    string air = Read(airPath);
    int start = air.IndexOf("[Begin Action 200]",StringComparison.Ordinal);
    int pos = air.IndexOf("12,-20,32,-5",start,StringComparison.Ordinal);
    Require(pos>=start && pos<air.IndexOf("[Begin Action 220]",StringComparison.Ordinal),"AIR 200 element missing");
    var stages = new[] { (40,near), (44,Distance(44)), (48,Distance(48)) };
    string variant = work+"-air";
    if (Directory.Exists(variant)) throw new IOException("Use a fresh AIR directory");
    // Keep every DEF reference and AIR source identity intact, including line endings.
    foreach (string file in Directory.EnumerateFiles(work,"*",SearchOption.AllDirectories))
    {
        string relative = Path.GetRelativePath(work,file);
        string dest = Path.Combine(variant,relative);
        Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
        if (relative.Replace('\\','/')!=airPath) File.Copy(file,dest);
        else
        {
            byte[] original = File.ReadAllBytes(file);
            int index = pos+"12,-20,3".Length;
            Require(original.AsSpan().SequenceEqual(System.Text.Encoding.UTF8.GetBytes(air)) && original[index]=='2',"AIR encoding or edge");
            byte[] edited = (byte[])original.Clone();
            edited[index] = (byte)'6';
            using (var writer = new FileStream(dest,FileMode.CreateNew)) writer.Write(edited);
            var actual = File.ReadAllBytes(dest);
            Require(edited.SequenceEqual(actual) && original.Zip(actual).Count(x=>x.First!=x.Second)==1,"AIR writeback");
            Log("AIR-edit",new {airPath,index,action=200,element=2,from=32,to=36,
                before=Convert.ToHexString(SHA256.HashData(original)),after=Convert.ToHexString(SHA256.HashData(actual))});
        }
    }
    foreach (var (gap,stagePath) in stages)
    {
        var selected = setup with {Stage=stagePath};
        var tape = Tape(InputBits.A);
        var before = Play("AIR-default-"+gap,selected.Load(work),tape);
        var after = Play("AIR-long-"+gap,selected.Load(variant),tape);
        int Contact(CombatFrame[] rows) => Array.FindIndex(rows,x=>x.Contacts.Count>0);
        int active = Array.FindIndex(before,x=>x.Player1.Hit.Attack.Count!=0);
        Log("AIR-"+gap,new {active,original=Contact(before),modified=Contact(after)});
        Require(active==8 && before[active].Player1.Hit.Attack.Count==1 && after[active].Player1.Hit.Attack.Count==1 &&
            before[active].Player1.Hit.Attack.Single().Right==12 &&
            (before[active].Player1.Hit.Attack.Single() with {Right=16})==after[active].Player1.Hit.Attack.Single() &&
            Contact(before)==(gap==40?active:-1) && Contact(after)==(gap<=44?active:-1),"reach at "+gap);
        Same("AIR startup",before[..(active-1)],after[..(active-1)]);
        Require(before[active-1].Player1.Hit.Attack.Count==0 && after[active-1].Player1.Hit.Attack.Count==0,"early hitbox");
        Same("AIR restore",before,Play("AIR-restored-"+gap,selected.Load(work),tape));
        Same("AIR other attack",Play("AIR-C-"+gap,selected.Load(work),Tape(InputBits.C)),
            Play("AIR-C-long-"+gap,selected.Load(variant),Tape(InputBits.C)));
    }
});
void Reject<T>(string key, Action act, Func<T,bool> reason) where T:Exception
{
    try { act(); }
    catch (T exception) when (reason(exception)) { Log(key,new {exception.Message,type=typeof(T).Name}); return; }
    throw new Difference(key+" accepted");
}
foreach (var (field,p) in new (string,CombatParameters)[] {
    ("ControlTime",new(){Round=new(){ControlTime=0}}), ("BufferTime",new(){Commands=new(){BufferTime=0}}),
    ("AttackerOnHit",new(){Moves=[a with {HitPause=new(){AttackerOnHit=-1}}]}),
    ("GuardHitTime",new(){Moves=[b with {GuardHitTime=-1}]}) })
    Case("reject-"+field,()=>Reject<ArgumentOutOfRangeException>(field,()=>(setup with {CombatParameters=p}).Load(work),e=>e.ParamName==field));
Case("duplicate",()=>Reject<ArgumentException>("duplicate",()=>(setup with {CombatParameters=new(){Moves=[a,a]}}).Load(work),
    e=>e.Message.Contains("Duplicate move timing")));
Case("diagnostic", () => {
    var tuned = (setup with {CombatParameters=ab}).Load(work);
    string file = Evidence("diagnostic.json");
    var tape = Tape(InputBits.A);
    DiagnosticReplay.Write(file,tuned,seed,tape);
    var replay = DiagnosticReplay.Read(file);
    Require(replay.Match.CombatParameters==ab && replay.Tape.Seed==seed && replay.Tape.Frames.SequenceEqual(tape),"diagnostic input");
    Same("replay AB",Play("recorded",tuned,tape),Play("playback",replay.LoadDefinition(work,tuned.Setup),replay.Tape.Frames.ToArray()));
    foreach (var name in new[]{"default","A","B"})
        Reject<InvalidDataException>("wrong-"+name,()=>replay.LoadDefinition(work,tuned.Setup with {CombatParameters=variants[name]}),
            e=>e.Message.Contains("combat parameters"));
    var json = JsonNode.Parse(File.ReadAllText(file))!.AsObject();
    Require(json["simulationVersion"]!.GetValue<int>()==4,"wrong diagnostic version");
    json["simulationVersion"]=3;
    string stale = Evidence("stale.json");
    File.WriteAllText(stale,json.ToJsonString());
    Reject<InvalidDataException>("stale",()=>DiagnosticReplay.Read(stale),e=>e.Message.Contains("combat parameters"));
});
// Exercise the Core paths used by native hosts. No sockets, Godot or GO process in this job.
Case("synchronized-settings", () => {
    var modes = new DesktopGameModes<DesktopStartupPlan>();
    modes.Register("reference/match.lua", x=>x);
    DesktopStartupPlan Open() => modes.Open(work,["-config",config,"-nojoy","-p1",target,"-p2",robot,"-s",near],persist:false);
    var clean = Open();
    var tape = Tape(InputBits.A);
    var reference = Play("clean-quick",QuickVersusMatch.Load(clean).Definition,tape);
    Require(reference.Any(x=>x.Contacts.Count==1),"quick challenge did not contact");
    var header = NetplaySessionSettings.Capture(clean);
    const string local = "combat-parameters.json";
    Add(local,JsonSerializer.Serialize(ab));
    var dirty = Open();
    var explicitLocal = QuickVersusMatch.Load(dirty,dirty.CommandLine,default,null,CombatParameters.Read(Content(local))).Definition;
    var changed = Play("local-quick",explicitLocal,tape);
    int k = Array.FindIndex(reference,x=>x.Contacts.Count==1);
    Require(changed[k].Player1.HitPauseTime-reference[k].Player1.HitPauseTime==3,"local override ineffective");
    void Untuned(string key, DesktopStartupPlan plan, TwoPlayerInputFrame[] inputs)
    {
        var match = QuickVersusMatch.Load(plan).Definition;
        Require(match.Setup.CombatParameters is null,key+" inherited parameters");
        Same(key,reference,Play(key,match,inputs));
    }
    Untuned("quick-default",dirty,tape);
    var captured = NetplaySessionSettings.Capture(dirty);
    Log("sync",new {header,captured});
    Require(JsonSerializer.Serialize(header)==JsonSerializer.Serialize(captured),"local values escaped into negotiation");
    Untuned("net-apply",NetplaySessionSettings.Apply(dirty,header),tape);
    var injection = new ReplaySetting("CombatParameters.Round.ControlTime","51");
    var bad = new PublicReplayHeader(header.Strict,header.Host.Append(injection));
    Reject<InvalidDataException>("net-injection",()=>NetplaySessionSettings.Apply(dirty,bad),e=>e.Message.Contains(injection.Path));
    foreach (bool inject in new[]{false,true})
    {
        string key = inject?"public-injection":"public";
        using var stream = new FileStream(Evidence(key+".replay"),FileMode.CreateNew,FileAccess.ReadWrite);
        var writer = new PublicReplayWriter(stream,inject?bad:header);
        writer.WriteSync(new(seed,0));
        var slots = new ReplayControllerInput[ReplayControllerInput.ControllerCount];
        foreach (var x in tape) { slots[0]=new(x.Player1,default); writer.WriteFrame(slots); }
        stream.Flush();
        var reader = new PublicReplayReader(stream);
        Require(reader.ReadSync()==new ReplaySync(seed,0),"sync");
        var settings = ReplaySessionSettings.Create(dirty.Configuration,reader.Header);
        Log(key+"-issues",settings.HostSettingIssues);
        Require(inject ? settings.HostSettingIssues.Count==1 && settings.HostSettingIssues.Single()==
            new ReplayHostSettingIssue(injection,ReplayHostSettingIssueKind.UnknownPath) : settings.HostSettingIssues.Count==0,"host field policy");
        var decoded = new List<TwoPlayerInputFrame>();
        while (reader.ReadFrame(slots)==ReplayFrameReadResult.Frame)
            decoded.Add(new(decoded.Count,slots[0].Buttons,slots[1].Buttons));
        Require(decoded.SequenceEqual(tape),"public inputs");
        Untuned(key,dirty with {Configuration=settings.Configuration},decoded.ToArray());
    }
});
string core = typeof(MatchDefinition).Assembly.Location;
using var dll = File.OpenRead(core);
var receipt = new {
    airOnly,
    scope="R14 Core self-comparison, not GO parity, exported host or network transport",
    core, sha256=Convert.ToHexString(SHA256.HashData(dll)),seed,samples,status,results
};
File.WriteAllText(Evidence("receipt.json"),JsonSerializer.Serialize(receipt,new JsonSerializerOptions{WriteIndented=true}));
return status;

sealed class Difference(string message) : Exception(message) { }
