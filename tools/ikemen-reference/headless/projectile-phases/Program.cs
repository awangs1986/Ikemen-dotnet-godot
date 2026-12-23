using System.Collections;
using System.Reflection;
using Ikemen.Core.Animation;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ikemen.Core;
using Ikemen.Core.Combat;

static class Program
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.KebabCaseLower) }
    };
    private sealed record Row(int Pass, string Site, int EngineTick, string Sample);
    private sealed record Publication(int ActorPass, int CommitPass, CombatFrame Frame);
    private sealed record Cut(int NextPass, int? PendingActor, FightingMatchSnapshot Snapshot);
    private sealed record Run(List<Row> Rows, List<Publication> Frames, List<float> Speeds);
    private sealed class Difference(string reason) : Exception(reason) { }
    private static void Require(bool ok, string reason)
    {
        if (!ok) throw new Difference(reason);
    }
    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
    private static void Write(string path, object value)
    {
        using var stream = File.Open(path, FileMode.CreateNew);
        JsonSerializer.Serialize(stream, value, Json);
    }

    public static int Main(string[] args)
    {
        var core = typeof(FightingMatch).Assembly;
        try
        {
            if (Hash(core.Location) != args[2]) throw new InvalidDataException("Unexpected loaded assembly");
            var results = new List<object>();
            foreach (var name in new[] { "cancel","cancel-mirror","separate","separate-mirror" })
                results.Add(Check(name, Path.Combine(args[0], name), args[1]));
            Write(Path.Combine(args[1], "restore.json"), new
            {
                scope = "Export07 Core read-only projectile sampling. Go advances AIR in cueDraw after commit. The raw commit cursor is recorded separately. No GGPO session.",
                pid = Environment.ProcessId, assembly = core.Location, coreSha256 = Hash(core.Location),
                mvid = core.ManifestModule.ModuleVersionId, results
            });
            Console.WriteLine("PASS R18 projectile callback checks");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return error is Difference ? 1 : 2;
        }
    }

    private static object Check(string name, string folder, string output)
    {
        string scene = Path.Combine(folder, "scenario.json");
        var input = JsonNode.Parse(File.ReadAllBytes(scene))!;
        var argv = input["arguments"]!.AsArray().Select(a => a!.GetValue<string>()).ToArray();
        var startup = DesktopStartup.Load(Path.Combine(folder,"game"), argv, persist: false);
        if (startup.LaunchMode != DesktopLaunchMode.Menu || startup.SystemScript != "reference/match.lua" ||
            input["entry"]!.GetValue<string>() != "engine" || input["seed"]!.GetValue<int>() != 783 ||
            input["input"]!.AsArray().Count != 0 || input["limits"]!["battle"]!.GetValue<int>() != 13)
            throw new InvalidDataException("Wrong engine fixture");
        var options = new Dictionary<string,string>
        {
            ["-p1"]="hit-confirm/robot.def", ["-p2"]="hit-confirm/robot.def", ["-s"]="stages/robot-duel.def",
            ["-time"]="99", ["-rounds"]="2"
        };
        foreach (var option in startup.CommandLine) options[option.Key] = option.Value;
        var selection = QuickVersusMatch.Load(startup,options);
        var match = selection.Definition.WithLogicTicksPerSecond(60).StartLive(783,selection.Player1.AiLevel,selection.Player2.AiLevel);
        Require(match.AllowsSplitQuickVersusActions(60,60), "Not a local QuickVS match");
        var host = File.ReadLines(Path.Combine(folder,"phases.jsonl")).Select(s => JsonNode.Parse(s)!).ToArray();
        var samples = new List<Sample>();
        int passes = host.Count(r => r["phase"]!.GetValue<string>()=="refresh");
        var second = QuickVersusMatch.Load(startup,options);
        var observed = second.Definition.WithLogicTicksPerSecond(60).StartLive(783,second.Player1.AiLevel,second.Player2.AiLevel);
        Require(passes==17,"Expected four opening and thirteen battle steps");
        var live = Play(match,passes,[],null,null);
        observed.PhaseObserved += phase =>
        {
            if (phase.Phase is CombatPhase.CollisionBegin or CombatPhase.HitCheck or CombatPhase.Commit)
                samples.Add(Capture(observed,phase));
        };
        var probed = Play(observed,passes,[],null,null);
        var phaseNames = Enum.GetNames<CombatPhase>().Select(JsonNamingPolicy.KebabCaseLower.ConvertName).ToHashSet();
        phaseNames.Add("frame");
        var expected = host.Where(r=>phaseNames.Contains(r["phase"]!.GetValue<string>())).Select(r=>
        {
            var stage = r["phase"]!.GetValue<string>();
            var s = r["sample"]!;
            return new Row(r["pass"]!.GetValue<int>(),stage,s[stage=="frame"?"tick":"engine_tick"]!.GetValue<int>(),s.ToJsonString());
        }).ToList();
        Write(Path.Combine(output,name+"-observed.json"),live.Rows);
        Same(expected,live.Rows,"live vs host phases");
        string trace = Trace(scene,output,name+"-live",live.Frames);
        var original = Path.Combine(folder,"trace.json");
        Require(File.ReadAllBytes(trace).SequenceEqual(File.ReadAllBytes(original)), "Live trace differs from host: "+Hash(trace));
        Same(live.Rows,probed.Rows,"with vs without projectile capture");
        var replay=Trace(scene,output,name+"-observed-trace",probed.Frames);
        Require(File.ReadAllBytes(replay).SequenceEqual(File.ReadAllBytes(original)),"Observer changed main trace");
        var source = Path.Combine(folder,"go-phases.json");
        var doc=JsonNode.Parse(File.ReadAllBytes(source))!;
        Require(doc["completion"]!.GetValue<string>()=="complete" && doc["enabled"]!.GetValue<bool>(),"Reference phases");
        var wanted=doc["rows"]!.AsArray().Where(q=>q!["phase"]!.GetValue<string>() is "collision-begin" or "hit-check" or "commit").ToArray();
        Require(wanted.Length==51 && samples.Count==51,"Missing boundary");
        var mismatches=new List<object>();
        var rawCursor=new List<object>();
        var joins=new List<object>();
        int pairs=0, boxes=0;
        for(int i=0;i<samples.Count;i++)
        {
            var actual=samples[i];
            var row=wanted[i]!;
            Require(row["engine_tick"]!.GetValue<int>()==actual.Tick && row["phase"]!.GetValue<string>()==actual.Phase &&
                    row["game_time"]!.GetValue<int>()==actual.GameTime && row["match_time"]!.GetValue<int>()==actual.MatchTime &&
                    row["pass"]!.GetValue<int>()==actual.Tick,"Unpaired stage or clock");
            var reference=row["shots"]!.AsArray().Select(o=>o!).ToList();
            joins.Add(new {actual.Tick, actual.Phase,reference, candidate=actual.Shots});
            if (reference.Count!=actual.Shots.Count) mismatches.Add(new {actual.Tick,actual.Phase,field="count",go=reference.Count,gd=actual.Shots.Count});
            foreach(var go in reference)
            {
                int Read(string k)=>go[k]!.GetValue<int>();
                var gd=actual.Shots.SingleOrDefault(v=>v.Side==Read("side") && v.Owner==Read("owner") && v.Id==Read("id"));
                if (gd is null) {mismatches.Add(new {actual.Tick,actual.Phase,field="identity",go}); continue;}
                pairs++;
                void Compare(string field,float left,float right)
                {
                    if (left!=right) mismatches.Add(new {actual.Tick,actual.Phase,gd.Id,field,go=left,gd=right});
                }
                Compare("x",go["x"]!.GetValue<float>(),gd.X);
                Compare("y",go["y"]!.GetValue<float>(),gd.Y);
                Compare("status",Read("status"),gd.Status);
                Compare("age",Read("age"),gd.Age);
                Compare("hits",Read("hits"),gd.Hits);
                if (actual.Phase=="commit")
                {
                    if(Read("element")!=gd.Element)
                        rawCursor.Add(new {actual.Tick,actual.Phase,gd.Id,go=Read("element"),gd=gd.Element,gd.Presented});
                }
                else
                {
                    Compare("element",Read("element"),gd.Element);
                    // Frozen R18 actions 4733 and 4734 have unit scale and no rotation.
                    // These reconstructed reference edges are not an independent Go box capture.
                    bool hurt=gd.Id==73 || Read("element")==1;
                    Compare("hurt-count",hurt?1:0,gd.Hurt.Count);
                    if(hurt && gd.Hurt.Count==1)
                    {
                        var b=gd.Hurt[0];
                        float x=go["x"]!.GetValue<float>(),y=go["y"]!.GetValue<float>();
                        Compare("left",x-3,b.Left); Compare("right",x+3,b.Right);
                        Compare("top",y-4,b.Top); Compare("bottom",y+4,b.Bottom);
                        boxes++;
                    }
                }
            }
        }
        bool cancel=name.StartsWith("cancel",StringComparison.Ordinal);
        var first=samples.Single(s=>s.Tick==7 && s.Phase=="collision-begin").Shots;
        var after=samples.Single(s=>s.Tick==7 && s.Phase=="hit-check").Shots;
        var committed=samples.Single(s=>s.Tick==7 && s.Phase=="commit").Shots;
        Write(Path.Combine(output,name+"-shots.json"),new {joins,rawCursor,mismatches});
        Require(first.Count==2 && first.All(s=>s.Status==0 && s.Hits==1 && s.Hurt.Count==1),"No active projectile pair");
        var a=first[0].Hurt[0]; var b2=first[1].Hurt[0];
        var overlap=a.Left<=b2.Right && b2.Left<=a.Right && a.Top<=b2.Bottom && b2.Top<=a.Bottom;
        Require(overlap==cancel && after.Count==2 && committed.Count==2 &&
                after.Concat(committed).All(s=>s.Status==(cancel?2:0) && s.Hits==(cancel?0:1)),"Trade or counterexample");
        Require(mismatches.Count==0,"Projectile disagreement "+name+" "+JsonSerializer.Serialize(mismatches.Take(1),Json));
        return new {name, trace=Hash(trace), observed=Hash(replay), reference=Hash(source), pairs, boxes, boundaries=samples.Count,
                    phases=live.Rows.Count, rawCursor, mismatches, first, after, committed, overlap};
    }

    private sealed record Shot(int Side,int Owner,long Instance,int Id,int Age,int Element,int Presented,int Hits,
        int Status,float X,float Y,IReadOnlyList<AirBox> Hurt);
    private sealed record Sample(int Tick,string Phase,int GameTime,int MatchTime,List<Shot> Shots);
    private static Sample Capture(FightingMatch match,CombatPhaseObservation point)
    {
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.Public|BindingFlags.NonPublic;
        static object Prop(object item,string key)=>item.GetType().GetProperty(key,flags)!.GetValue(item)!;
        static object Field(object item,string key)=>item.GetType().GetField(key,flags)!.GetValue(item)!;
        var physical=new Dictionary<(int,long),(int age,int element,int presented)>();
        foreach(var actor in (IEnumerable)Field(match,"roots"))
        foreach(var projectile in (IEnumerable)Prop(Prop(actor,"State"),"Projectiles"))
        {
            var cursor=(AirCursor)Field(projectile,"cursor");
            physical.Add(((int)Prop(projectile,"OwnerSlot"),(long)Prop(projectile,"Instance")),
                         ((int)Field(projectile,"age"),cursor.State.ElementIndex,cursor.Presented.ElementIndex));
        }
        var shots=new List<Shot>();
        foreach(var q in match.CaptureProjectileCollisions())
        {
            var raw=physical[(q.OwnerSlot,q.Instance)];
            shots.Add(new(q.OwnerSlot,q.OwnerId,q.Instance,q.Id,raw.age,raw.element,raw.presented,
                q.Hits,(int)q.Status,q.Position.X,q.Position.Y,q.Hurt.WorldBounds));
        }
        Require(shots.Count==physical.Count,"Partial snapshot");
        return new(point.EngineTick,JsonNamingPolicy.KebabCaseLower.ConvertName(point.Phase.ToString()),
                   point.GameTime,point.MatchTime,shots);
    }

    private static Run Play(FightingMatch match,int passes,List<float> speeds,int? pending,List<Cut>? snapshots)
    {
        var clock=new DesktopMatchClock(60,60);
        foreach (float rate in speeds) clock.EndPass(rate);
        var rows=new List<Row>();
        var frames=new List<Publication>();
        int p=speeds.Count;
        void OnPhase(CombatPhaseObservation sample) => rows.Add(new(p,
            JsonNamingPolicy.KebabCaseLower.ConvertName(sample.Phase.ToString()),sample.EngineTick,JsonSerializer.Serialize(sample,Json)));
        match.PhaseObserved+=OnPhase;
        for (;p<passes;p++)
        {
            if (!match.IntroPending && match.NextFrame==2 && pending is null)
                snapshots?.Add(new(p,null,match.CaptureSnapshot()));
            match.AdvanceRoundPresentation(clock.RoundAnnouncementStep,clock.LogicPending,_=>{});
            CombatFrame? release=null;
            int actorPass=pending??p;
            if (pending.HasValue)
            {
                Require(!clock.LogicPending,"Repeated actor pass");
                var draw=match.AdvancePendingLocalAction(clock.PositionInterpolation,clock.CompletesLogicTick);
                if (clock.CompletesLogicTick) { release=draw;pending=null; }
            }
            else
            {
                match.AdvanceWorldPresentation(clock);
                Require(clock.LogicPending,"Orphaned interpolation");
                var controls=new TwoPlayerInputFrame(match.IntroPending?-1:match.NextFrame,default,default);
                if (match.ShouldSplitLocalAction(clock)) { match.BeginLocalAction(controls);pending=p; }
                else release=match.IntroPending?match.StepIntro(controls):match.Step(controls);
            }
            if (release is { } frame)
            {
                frames.Add(new(actorPass,p,frame));
                var record=new { frame.Frame,frame.Tick,frame.ScriptGameTime,frame.RngState,
                    soundEventCount=frame.SoundEvents.Count,events=frame.SoundEvents,contactCount=frame.Contacts.Count };
                rows.Add(new(p,"frame",frame.Tick,JsonSerializer.Serialize(record,Json)));
            }
            speeds.Add(match.PresentationSpeedMultiplier);
            clock.EndPass(match.PresentationSpeedMultiplier);
            if (pending==p) snapshots?.Add(new(p+1,pending,match.CaptureSnapshot()));
        }
        match.PhaseObserved-=OnPhase;
        Require(pending is null,"Pending collision left at exit");
        return new(rows,frames,speeds);
    }

    private static string Trace(string scene,string output,string tag,List<Publication> frames)
    {
        var path=Path.Combine(output,tag+".json");
        var run=BehaviorAcceptanceRun.Open(scene,path);
        foreach (var record in frames.Where(f=>f.Frame.Frame>=0))
            run.ObserveBattle(record.Frame,null,"quickvs",record.ActorPass);
        Require(run.Passed && frames.Count==17,"Incomplete engine trace "+tag);
        return path;
    }

    private static void Same(List<Row> expected,List<Row> actual,string label)
    {
        for(int i=0;i<Math.Min(expected.Count,actual.Count);i++)
            if (expected[i]!=actual[i]) throw new Difference($"{label} row {i}: {expected[i]} vs {actual[i]}");
        Require(expected.Count==actual.Count,$"{label} count: {expected.Count} vs {actual.Count}");
    }

}
