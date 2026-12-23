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
    private sealed record Draw(int Pass,int ActorPass,bool Commit,CombatFrame Frame);
    private sealed record Run(List<Row> Rows, List<Publication> Frames, List<float> Speeds,List<Draw> Draws);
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
            foreach (var name in Directory.GetDirectories(args[0]).Select(path => Path.GetFileName(path)).OrderBy(n=>n))
            {
                try { results.Add(Check(name!, Path.Combine(args[0], name!), args[1])); }
                catch (Exception error) { results.Add(new {name,error=error.ToString()}); }
            }
            Write(Path.Combine(args[1], "restore.json"), new
            {
                scope = "Export07 Core snapshot branches compared with host samples. No GGPO session.",
                pid = Environment.ProcessId, assembly = core.Location, coreSha256 = Hash(core.Location),
                mvid = core.ManifestModule.ModuleVersionId, results
            });
            Console.WriteLine("R20 Core branches completed");
            var values=JsonSerializer.SerializeToNode(results,Json)!.AsArray();
            return values.Count==22 && values.All(r=>r!["error"] is null && r["differences"]!.GetValue<int>()==0 &&
                    r["matched"]!.GetValue<int>()>0 && r["boundaries"]!.GetValue<int>()==16) ? 0 : 1;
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
            input["limits"]!["battle"]!.GetValue<int>() !=16)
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
        var captures = new List<Cut>();
        int passes = host.Count(r => r["phase"]!.GetValue<string>()=="refresh");
        var tape=input["input"]!.AsArray().ToDictionary(row=>row!["tick"]!.GetValue<int>(),
            row=>row!["players"]!.AsArray().Select(button=>(InputBits)button!.GetValue<int>()).ToArray());
        int limit=input["limits"]!["battle"]!.GetValue<int>();
        Run live = Play(match,passes,[],null,captures,tape);
        Require(live.Frames.Count==limit+4,"Unexpected frame count");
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
        var suffixes = new List<object>();
        var full=live.Frames.Select(f=>JsonSerializer.Serialize(f,Json)).ToArray();
        int boundaries=0, pending=0;

        var go=JsonNode.Parse(File.ReadAllBytes(Path.Combine(folder,"go-phases.json")))!;
        // char.go Explod.cueDraw and ExplodVar(facing) both use trueFacing().
        // e.facing alone is the movement axis, not the sprite direction.
        var spriteFacing=go["auxiliary"]!.AsArray().Select(v=>v!)
            .Where(v=>v["event"]!.GetValue<string>()=="script-print" &&
                      v["text"]!.GetValue<string>().StartsWith("[r20] ",StringComparison.Ordinal))
            .Select(v=>v["text"]!.GetValue<string>().Split(' ',StringSplitOptions.RemoveEmptyEntries))
            .ToDictionary(v=>(Tick:int.Parse(v[1]),Side:int.Parse(v[2]),Priority:int.Parse(v[7])),v=>int.Parse(v[8]));
        var originalDraws=go["rows"]!.AsArray().Select(v=>v!).Where(v=>v["phase"]!.GetValue<string>()=="sound")
            .ToDictionary(v=>v["pass"]!.GetValue<int>());
        Require(originalDraws.Count==passes && live.Draws.Count==passes,"Different host schedule");
        var owners=new Dictionary<int,int>();
        var observed=new Dictionary<(int Side,long Instance),(int Storage,int Priority)>();
        var originalSerial=new Dictionary<(int Side,int Priority),int>();
        var observedSerial=new Dictionary<(int Side,int Priority),long>();
        var joins=new List<object>();
        var issues=new List<object>();
        int matched=0, focus=0;
        foreach(var draw in live.Draws)
        {
            var row=originalDraws[draw.Pass];
            int tick=row["tick"]!.GetValue<int>();
            if(tick!=draw.Frame.Tick)
                issues.Add(new {draw.Pass,tick,field="tick",actual=draw.Frame.Tick});
            var raw=row["effects"]!.AsArray().Select(v=>v!).Where(e=>e["id"]!.GetValue<int>()==78).ToArray();
            var actual=draw.Frame.Explods.Where(e=>e.Id==78).ToArray();
            joins.Add(new {draw.Pass,draw.ActorPass,draw.Commit,tick,raw,actual});
            if(raw.Length!=actual.Length)
                issues.Add(new {draw.Pass,tick,field="count",expected=raw.Length,actual=actual.Length});
            foreach(var g in raw)
            {
                int Number(string key)=>g[key]!.GetValue<int>();
                int side=Number("side"), priority=Number("priority"), serial=Number("serial");
                var key=(side,priority);
                var own=row["players"]![side-1]!["id"]!.GetValue<int>();
                Require(Number("owner")==own,"Unexpected Go owner");
                if(owners.TryGetValue(side,out var prior)) Require(own==prior,"Changed owner");
                owners[side]=own;
                if(originalSerial.TryGetValue(key,out var old)) Require(old==serial,"Changed reference instance");
                originalSerial[key]=serial;
                var e=actual.SingleOrDefault(item=>item.OwnerSlot==side && item.Priority==priority);
                if(e is null) { issues.Add(new {draw.Pass,tick,field="identity",side,priority}); continue; }
                if(observedSerial.TryGetValue(key,out long before)) Require(before==e.Instance,"Changed Core instance");
                observedSerial[key]=e.Instance;
                if(observed.TryGetValue((side,e.Instance),out var previous)) Require(previous==(serial,priority),"Instance reused");
                observed[(side,e.Instance)]=(serial,priority);
                matched++;
                if(draw.Commit && tick>=6 && tick<=18 && side==1 && priority==2) focus++;
                void Compare(string field,float expect,float got)
                {
                    if(expect!=got) issues.Add(new {draw.Pass,draw.ActorPass,draw.Commit,tick,field,expect,got,side,priority});
                }
                Compare("x",g["inter"]![0]!.GetValue<float>(),e.Position.X);
                Compare("y",g["inter"]![1]!.GetValue<float>(),e.Position.Y);
                Compare("z",g["inter"]![2]!.GetValue<float>(),e.Position.Z);
                Compare("facing",spriteFacing[(tick,side,priority)],e.Facing);
                Compare("scale-x",g["scale"]![0]!.GetValue<float>(),e.Scale.X);
                Compare("scale-y",g["scale"]![1]!.GetValue<float>(),e.Scale.Y);
                Compare("action",Number("action"),e.Action);
            }
        }
        Write(Path.Combine(output,name+"-joins.json"),new {joins,issues});
        foreach(var cut in captures)
        {
            var branch=Play(cut.Snapshot.Restore(),passes,live.Speeds.Take(cut.NextPass).ToList(),cut.PendingActor,null,tape);
            Same(live.Rows.Where(r=>r.Pass>=cut.NextPass).ToList(),branch.Rows,"restored phases");
            Require(full.Skip(live.Frames.Count(f=>f.CommitPass<cut.NextPass))
                .SequenceEqual(branch.Frames.Select(f=>JsonSerializer.Serialize(f,Json))),"Restored frame drift");
            string DrawSample(Draw draw)=>JsonSerializer.Serialize(new {draw.Pass,draw.ActorPass,draw.Commit,draw.Frame.Explods},Json);
            Require(live.Draws.Where(d=>d.Pass>=cut.NextPass).Select(DrawSample).SequenceEqual(branch.Draws.Select(DrawSample)),
                    "Restored draw drift from "+cut.NextPass);
            if(cut.PendingActor is null) boundaries++; else pending++;
            suffixes.Add(new {cut.NextPass,cut.PendingActor,rows=branch.Rows.Count,draws=branch.Draws.Count});
        }
        Require(boundaries==limit,"Incomplete coverage");
        if(name is "siblings" or "replace")
        {
            int expectedInstances=name=="replace"?5:4;
            Require(observedSerial.Count==expectedInstances && originalSerial.Count==expectedInstances,"Creation count");
            if(name=="replace")
                Require(observedSerial[(1,2)]!=observedSerial[(1,4)],"Recycled slot reused a Core generation");
        }
        else Require(focus==13,"Missing GT6-18 position sample");
        var issueTypes=issues.Select(o=>JsonSerializer.SerializeToNode(o,Json)!["field"]!.GetValue<string>())
            .GroupBy(field=>field).ToDictionary(g=>g.Key,g=>g.Count());
        return new {name,passes,boundaries,pending,suffixes,matched,focus,issueTypes,
            mapping=observedSerial.Select(k=>new {k.Key.Side,k.Key.Priority,instance=k.Value,storage=originalSerial[k.Key],generationTag=k.Key.Priority}),
            differences=issues.Count,first=issues.Take(5),joinsSha256=Hash(Path.Combine(output,name+"-joins.json"))};
    }

    private static Run Play(FightingMatch match,int passes,List<float> speeds,int? pending,List<Cut>? snapshots, Dictionary<int,InputBits[]> tape)
    {
        var clock=new DesktopMatchClock(60,60);
        foreach (float rate in speeds) clock.EndPass(rate);
        var rows=new List<Row>();
        var frames=new List<Publication>();
        var draws=new List<Draw>();
        int p=speeds.Count;
        void OnPhase(CombatPhaseObservation sample) => rows.Add(new(p,
            JsonNamingPolicy.KebabCaseLower.ConvertName(sample.Phase.ToString()),sample.EngineTick,JsonSerializer.Serialize(sample,Json)));
        match.PhaseObserved+=OnPhase;
        for (;p<passes;p++)
        {
            if (!match.IntroPending && pending is null)
                snapshots?.Add(new(p,null,match.CaptureSnapshot()));
            match.AdvanceRoundPresentation(clock.RoundAnnouncementStep,clock.LogicPending,_=>{});
            CombatFrame? release=null;
            int actorPass=pending??p;
            if (pending.HasValue)
            {
                Require(!clock.LogicPending,"Repeated actor pass");
                var draw=match.AdvancePendingLocalAction(clock.PositionInterpolation,clock.CompletesLogicTick);
                if (clock.CompletesLogicTick) { release=draw;pending=null; } else draws.Add(new(p,actorPass,false,draw));
            }
            else
            {
                match.AdvanceWorldPresentation(clock);
                Require(clock.LogicPending,"Orphaned interpolation");
                int tick=match.IntroPending ? -1 : checked((int)match.NextFrame);
                var buttons=tape.GetValueOrDefault(tick);
                var controls=new TwoPlayerInputFrame(tick,buttons?[0]??default,buttons?[1]??default);
                if (match.ShouldSplitLocalAction(clock)) { draws.Add(new(p,p,false,match.BeginLocalAction(controls)));pending=p; }
                else release=match.IntroPending?match.StepIntro(controls):match.Step(controls);
            }
            if (release is { } frame)
            {
                draws.Add(new(p,actorPass,true,frame));
                frames.Add(new(actorPass,p,frame));
                var record=new { frame.Frame,frame.Tick,frame.ScriptGameTime,frame.RngState,
                    soundEventCount=frame.SoundEvents.Count,events=frame.SoundEvents,contactCount=frame.Contacts.Count };
                rows.Add(new(p,"frame",frame.Tick,JsonSerializer.Serialize(record,Json)));
            }
            speeds.Add(match.PresentationSpeedMultiplier);
            clock.EndPass(match.PresentationSpeedMultiplier);
            if (pending.HasValue) snapshots?.Add(new(p+1,pending,match.CaptureSnapshot()));
        }
        match.PhaseObserved-=OnPhase;
        Require(pending is null,"Pending collision left at exit");
        return new(rows,frames,speeds,draws);
    }

    private static string Trace(string scene,string output,string tag,List<Publication> frames)
    {
        var path=Path.Combine(output,tag+".json");
        var run=BehaviorAcceptanceRun.Open(scene,path);
        foreach (var record in frames.Where(f=>f.Frame.Frame>=0))
            run.ObserveBattle(record.Frame,null,"quickvs",record.ActorPass);
        Require(run.Passed,"Incomplete engine trace "+tag);
        return path;
    }

    private static void Same(List<Row> expected,List<Row> actual,string label)
    {
        for(int i=0;i<Math.Min(expected.Count,actual.Count);i++)
            if (expected[i]!=actual[i]) throw new Difference($"{label} row {i}: {expected[i]} vs {actual[i]}");
        Require(expected.Count==actual.Count,$"{label} count: {expected.Count} vs {actual.Count}");
    }

}
