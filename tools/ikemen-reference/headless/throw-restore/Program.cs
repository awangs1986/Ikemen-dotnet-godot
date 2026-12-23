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
            foreach (var name in Directory.GetDirectories(args[0]).Select(path => Path.GetFileName(path)).OrderBy(n=>n))
                results.Add(Check(name, Path.Combine(args[0], name), args[1]));
            Write(Path.Combine(args[1], "restore.json"), new
            {
                scope = "Export07 Core snapshot branches compared with host samples. No GGPO session.",
                pid = Environment.ProcessId, assembly = core.Location, coreSha256 = Hash(core.Location),
                mvid = core.ManifestModule.ModuleVersionId, results
            });
            Console.WriteLine("PASS R19 Core restore suffixes");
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
            input["entry"]!.GetValue<string>() != "engine" || input["seed"]!.GetValue<int>() != 1729 ||
            input["limits"]!["battle"]!.GetValue<int>() is not (12 or 18 or 25))
            throw new InvalidDataException("Wrong engine fixture");
        var options = new Dictionary<string,string>
        {
            ["-p1"]="hit-confirm/robot.def", ["-p2"]="hit-confirm/robot.def", ["-s"]="stages/robot-duel.def",
            ["-time"]="99", ["-rounds"]="2"
        };
        foreach (var option in startup.CommandLine) options[option.Key] = option.Value;
        var selection = QuickVersusMatch.Load(startup,options);
        var match = selection.Definition.WithLogicTicksPerSecond(60).StartLive(1729,selection.Player1.AiLevel,selection.Player2.AiLevel);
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
        var published=live.Frames.Select(f=>f.Frame).Where(f=>f.Frame>=0).ToArray();
        var bindings=published.Where(f=>f.Player2.TargetBinding!=null)
            .Select(f=>new { f.Frame, binding=f.Player2.TargetBinding!, f.Player2.Position, f.Player2.Control,
                f.Player2.State, f.Player2.Action, f.Player2.ForeignAnimationSlot }).ToArray();
        var wanted=name switch
        {
            "whiff" or "keep" or "replace" or "siblings"=>Array.Empty<int>(),
            "interrupt" or "recovery"=>new[]{4,3},
            "pause" or "super"=>new[]{4,3,3,3,3,2,1,0},
            _=>new[]{4,3,2,1,0}
        };
        int first=name=="initial-pause"?4:1;
        Require(bindings.Select(b=>b.binding.Remaining).SequenceEqual(wanted) &&
            bindings.Select(b=>b.Frame).SequenceEqual(Enumerable.Range(first,wanted.Length).Select(i=>(long)i)) &&
            bindings.All(b=>b.binding.BinderId==58 && !b.Control && b.State==880 && b.Action==881 && b.ForeignAnimationSlot==1),
            "Unexpected target binding in "+name);
        if (bindings.Length!=0)
        {
            var changed=live.Frames.ToArray();
            int at=Array.FindIndex(changed, x=>x.Frame.Player2.TargetBinding!=null);
            var sample=changed[at];
            var player=sample.Frame.Player2 with {TargetBinding=new TargetBindingFrame(59,sample.Frame.Player2.TargetBinding!.Remaining)};
            changed[at]=sample with {Frame=sample.Frame with {Player2=player}};
            Require(!full.SequenceEqual(changed.Select(f=>JsonSerializer.Serialize(f,Json))),"Undetected binder replacement");
        }
        var siblingChecks=new List<object>();
        if (name is "siblings" or "keep" or "replace")
        {
            HelperFrame Child(int t,int id)=>published[t].Helpers!.Single(h=>h.Id==id);
            Require(Child(0,59).HelperId==81 && Child(0,60).HelperId==81 &&
                    Child(0,59).ParentId==57 && Child(0,60).ParentId==57, "Sibling family");
            var changed=published[0].Helpers!.Select(x=>x.Id==60?x with {ParentId=56}:x).ToArray();
            Require(JsonSerializer.Serialize(published[0],Json)!=JsonSerializer.Serialize(published[0] with {Helpers=changed},Json),
                    "Missed parent-id mutation");
            if (name=="replace")
                Require(!published[2].Helpers!.Any(h=>h.Id==59) && Child(2,61).HelperId==81 &&
                        Child(2,61).ParentId==57 && Child(2,61).Fighter.TargetBinding is null &&
                        (Child(2,58).Fighter.TargetIds?.Count??0)==0 && Child(3,58).Fighter.TargetIds!.SequenceEqual(new[]{60}),
                        "Stale helper identity");
            if (name is "keep" or "replace")
            {
                Require(Child(1,59).Fighter.TargetBinding?.BinderId==58,"Not actively bound");
                var edge=captures.Single(c=>c.PendingActor is null && c.NextPass==live.Frames.Single(f=>f.Frame.Frame==2).ActorPass);
                foreach (var alternate in new[]{true,false,false})
                {
                    var target=alternate?(name=="keep"?"replace":"keep"):name;
                    var alternateTape=new Dictionary<int,InputBits[]>();
                    if (target=="replace") alternateTape[2]=new[]{InputBits.None,InputBits.X};
                    var restored=Play(edge.Snapshot.Restore(),passes,live.Speeds.Take(edge.NextPass).ToList(),null,null,alternateTape);
                    var joined=live.Frames.Where(f=>f.CommitPass<edge.NextPass).Concat(restored.Frames).ToList();
                    var otherScene=Path.Combine(Directory.GetParent(folder)!.FullName,target,"scenario.json");
                    var file=Trace(otherScene,output,name+"-cross-"+siblingChecks.Count,joined);
                    var verified=Path.Combine(Directory.GetParent(folder)!.FullName,target,"trace.json");
                    Require(File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(verified)), "Cross-input trace drift");
                    siblingChecks.Add(new {target,edge.NextPass,trace=Hash(file),suffix=restored.Frames.Count});
                }
            }
        }
        foreach (var cut in captures)
        {
            // The public snapshot contains the pending action. The desktop clock is external;
            // reconstruct only its prefix from the multipliers actually emitted by this run.
            Run branch = Play(cut.Snapshot.Restore(),passes,live.Speeds.Take(cut.NextPass).ToList(),cut.PendingActor,null,tape);
            var suffix=live.Rows.Where(r=>r.Pass>=cut.NextPass).ToList();
            Same(suffix,branch.Rows,"restored phases from "+cut.NextPass);
            var frames=live.Frames.Where(f=>f.CommitPass<cut.NextPass).Concat(branch.Frames).ToList();
            string replay=Trace(scene,output,name+"-cut-"+cut.NextPass,frames);
            Require(File.ReadAllBytes(trace).SequenceEqual(File.ReadAllBytes(replay)),"Restored trace drift from "+cut.NextPass);
            if (cut.PendingActor is null) boundaries++; else pending++;
            Require(full.SequenceEqual(frames.Select(f=>JsonSerializer.Serialize(f,Json))),"Published frame drift at "+cut.NextPass);
            suffixes.Add(new { cut.NextPass, cut.PendingActor, rows=branch.Rows.Count,
                first=branch.Frames.FirstOrDefault()?.Frame.Frame, commits=branch.Rows.Count(r=>r.Site=="commit"),
                contacts=branch.Frames.Sum(f=>f.Frame.Contacts.Count), trace=Hash(replay) });
        }
        Require(boundaries==limit && (name!="round-bound" || pending>0),"Missing snapshot coverage");
        return new { name, passes, trace=Hash(trace), phaseRows=expected.Count, boundaries, pending, bindings, siblingChecks, suffixes };
    }

    private static Run Play(FightingMatch match,int passes,List<float> speeds,int? pending,List<Cut>? snapshots, Dictionary<int,InputBits[]> tape)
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
            if (!match.IntroPending && pending is null)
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
                int tick=match.IntroPending ? -1 : checked((int)match.NextFrame);
                var buttons=tape.GetValueOrDefault(tick);
                var controls=new TwoPlayerInputFrame(tick,buttons?[0]??default,buttons?[1]??default);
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
