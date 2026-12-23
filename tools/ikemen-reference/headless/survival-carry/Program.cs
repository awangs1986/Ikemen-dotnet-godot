using Ikemen.Core;
using Ikemen.Core.Combat;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
var actual = Hash(typeof(SurvivalCampaign).Assembly.Location);
if (actual != args[3] || Directory.Exists(args[1]) || File.Exists(args[2])) throw new IOException("Identity or isolation");
var cases = new List<object>();
int failures = 0;
foreach (string mode in new[] { "tag", "simul", "fixed", "order", "recovery" })
foreach (bool shareLife in new[] {false, true})
foreach (bool sharePower in new[] {false, true})
{
    if (mode is not ("tag" or "simul") && (shareLife || sharePower)) continue;
    string name = $"{mode}-l{Convert.ToInt32(shareLife)}-p{Convert.ToInt32(sharePower)}";
    string root = Path.Combine(args[1], name);
    var evidence = new Dictionary<string,object>();
    var issues = new List<string>();
    var checks = new List<string>();
    void Check(bool value, string item) { checks.Add(item); if (!value) issues.Add(item); }
    try
    {
        ZipFile.ExtractToDirectory(args[0], root);
        var team = mode == "simul" ? TeamMode.Simul : TeamMode.Tag;
        string config = Path.Combine(root, "reference/config.ini");
        File.WriteAllText(config, File.ReadAllText(config).Replace("Time = 99",
            $"Time = 1\nTag.LoseOnKO = 0\nSimul.LoseOnKO = 0\nTurns.Recovery.Base = 12.5\nTeam.LifeShare = {(shareLife?1:0)}\nTeam.PowerShare = {(sharePower?1:0)}")
            .Replace("States =", "States = reference/carry.zss"));
        File.AppendAllText(Path.Combine(root, "reference/system.def"), "\n[Files]\nselect = select.def\n");
        File.WriteAllText(Path.Combine(root, "reference/select.def"), """
            [Characters]
            hit-confirm/robot.def, order = 0, ordersurvival = 0, maxmatches = crew
            hit-confirm/wing.def, order = 0, ordersurvival = 0
            hit-confirm/first.def, order = 0, ordersurvival = 1, ai = 0, time = 1
            hit-confirm/second.def, order = 0, ordersurvival = 2, ai = 0, time = 1
            [ExtraStages]
            stages/robot-duel.def
            [Options]
            crew.survivalcoop.maxmatches = 1,1
            """);
        string folder = Path.Combine(root, "chars/hit-confirm");
        foreach (string other in new[] { "wing", "first", "second" })
            File.Copy(Path.Combine(folder,"robot.def"), Path.Combine(folder,other+".def"));
        var swap = mode switch {
            "tag" => "if PlayerNo = 1 { TagOut{} } else if PlayerNo = 3 { TagIn{leader:3; ctrl:1} }",
            "order" or "recovery" => "if PlayerNo = 3 { TagIn{self:0; memberno:1} }",
            _ => ""
        };
        string script = Path.Combine(root,"reference/carry.zss");
        File.WriteAllText(script, $$"""
            [Statedef -3]
            if MatchNo = 1 {
                if GameTime = 10 && PlayerNo = 1 {
                    LifeSet{value:77}
                    PowerSet{value:121}
                }
                if GameTime = 11 && PlayerNo = 3 {
                    LifeSet{value:{{(mode == "recovery" ? 0 : 43)}}}
                    PowerSet{value:237}
                }
                {{(swap.Length==0 ? "" : "if GameTime = 12 { " + swap + " }")}}
                if GameTime = 13 && PlayerNo = 2 {
                    LifeSet{value:1}
                    PowerSet{value:53}
                }
            }
            if MatchNo = 2 && PlayerNo = 2 && RoundState = 2 {
                LifeSet{value:2}
            }
            """);
        evidence["files"] = Directory.EnumerateFiles(root,"*",SearchOption.AllDirectories)
            .ToDictionary(p=>Path.GetRelativePath(root,p), Hash);
        var plan = DesktopStartup.Load(root, ["-config","reference/config.ini"], persist:false);
        MatchFighterSource[] picks = [new("chars/hit-confirm/robot.def",2), new("chars/hit-confirm/wing.def",1)];
        SurvivalCampaign NewRun() => new(plan,picks,team,TeamMode.Single,1,"stages/robot-duel.def",783,cooperative:true);
        var run = NewRun();
        var first = run.LoadBattle(1);
        var match = first.Definition.WithDebugRoundReset().StartLive(783,first.Player1.AiLevel,first.Player2.AiLevel);
        static FighterFrame Wing(CombatFrame f) => f.FindPlayer(3) ?? throw new Exception("Missing slot 3");
        static object Slot(FighterFrame p) => new {p.Slot,p.Life,p.MaximumLife,p.PowerMeter.Points,p.Control,p.Tag,p.Team,p.State};
        static object Read(CombatFrame f) => new {f.Frame,f.Tick,f.RoundState,f.ScriptGameTime,f.RoundRestarted,
            p1=Slot(f.Player1),p2=Slot(f.Player2),p3=Slot(Wing(f))};
        static CombatFrame Step(FightingMatch m) => m.IntroPending ? m.StepIntro() : m.Step(new(m.NextFrame,InputBits.None,InputBits.None));
        static CombatFrame Finish(FightingMatch m)
        {
            for (int i=0;i<1000;i++) { var f=Step(m); if(m.Complete) return f; }
            throw new Exception("No settlement");
        }
        static bool Rejected(Func<bool> action)
        {
            try { action(); return false; } catch(InvalidOperationException) { return true; }
        }
        static (int,int,int,int) Values(CombatFrame f) => (f.Player1.Life,Wing(f).Life,f.Player1.PowerMeter.Points,Wing(f).PowerMeter.Points);
        bool Original(CombatFrame f) => team == TeamMode.Simul ? f.Player1.Tag == null && Wing(f).Tag == null :
            f.Player1.Tag is {LeaderSlot:1,Order:0} && Wing(f).Tag is {LeaderSlot:1,Order:1};
        Check(Rejected(()=>run.RecordResult(match)) && run.MatchNumber==1 && run.MatchesWon==0,"unsettled");
        Check(Rejected(()=>run.RecordResult(1,100,default)),"missing-member-result");
        var frames = Enumerable.Range(0,24).Select(_=>Step(match)).ToArray();
        evidence["origin"]=frames.Select(Read).ToArray();
        Check(Original(frames[0]) && Values(frames[0])==(130,130,0,0),"initial");
        Check(Values(frames[10])==(77,shareLife?77:130,121,sharePower?121:0),"first-write");
        int a=shareLife?43:77, b=mode=="recovery"?0:43, meter=sharePower?237:121;
        Check(Values(frames[11])==(a,b,meter,237),"reserve-write");
        bool reversed = mode is "tag" or "order" or "recovery";
        bool Swapped(CombatFrame f) => !reversed ? Original(f) :
            f.Player1.Tag?.LeaderSlot==(mode=="tag"?3:1) && Wing(f).Tag?.LeaderSlot==(mode=="tag"?3:1) &&
            f.Player1.Tag?.Order==1 && Wing(f).Tag?.Order==0;
        Check(Swapped(frames[12]),"leader-order");
        if(mode=="tag") Check(frames[12].Player1.Tag?.Standby==true && Wing(frames[12]).Tag?.Standby==false,"standby");
        for (int i=0;match.IntroPending && i<500;i++) match.StepIntro();
        var fork=match.Fork();
        Check(fork.RequestDebugRoundReset(),"reset-accepted");
        var request=Step(fork);
        var reset=Step(fork);
        evidence["reset"]=new[]{Read(request),Read(reset)};
        Check(request.RoundRestarted && Swapped(request) && !reset.RoundRestarted && Original(reset) &&
              Values(reset)==Values(frames[0]) && reset.ScriptGameTime==request.ScriptGameTime+1,"reset-state");
        var last=Finish(match);
        evidence["firstFinal"]=Read(last);
        Check(!match.RequestDebugRoundReset() && match.WinnerTeam==1 && Swapped(last) && Values(last)==(a,b,meter,237) &&
            last.Player2.PowerMeter.Points==53,"first-complete");
        Check(run.RecordResult(match) && run.MatchNumber==2 && run.MatchesWon==1,"advance");
        int seed=run.RngState;
        Check(Rejected(()=>run.RecordResult(match)) && run.MatchNumber==2 && run.MatchesWon==1 && run.RngState==seed,"duplicate");
        var next=run.LoadBattle(1,match.WinCounts);
        var context=next.Definition.Setup.ModeContext!.Value;
        var stored=context.StartingPowerBySlot!;
        evidence["carry"]=new {context.Player1TeamStartingLife,stored,seed,first=first.Definition.GetFighterSource(2),second=next.Definition.GetFighterSource(2)};
        Check(first.Definition.GetFighterSource(2).DefinitionPath.EndsWith("/first.def") &&
             next.Definition.GetFighterSource(2).DefinitionPath.EndsWith("/second.def") &&
             next.Definition.GetFighterSource(1)==picks[0] && next.Definition.GetFighterSource(3)==picks[1],"slot-identity");
        Check(stored[1]==meter && stored[2]==53 && stored[3]==(sharePower?0:237),"stored-power");
        var second=next.Definition.StartLive(seed,next.Player1.AiLevel,next.Player2.AiLevel);
        var opening=second.StepIntro();
        evidence["nextOpening"]=Read(opening);
        int life1 = reversed ? (mode=="recovery"?16:b) : a, life3 = reversed?a:b;
        Check(Original(opening) && Values(opening)==(life1,life3,meter,237) && opening.Player2.PowerMeter.Points==53 &&
              opening.Player2.Life>1,"opening");
        var end=Finish(second);
        evidence["secondFinal"]=Read(end);
        Check(second.WinnerTeam==1 && !run.RecordResult(second) && run.Current==null && run.MatchesWon==2,"second-complete");
        Check(Rejected(()=>run.RecordResult(second)) && run.MatchesWon==2,"closed");
        var clean=NewRun().LoadBattle(1).Definition.StartLive(783).StepIntro();
        evidence["newRun"]=Read(clean);
        Check(Original(clean) && Values(clean)==Values(frames[0]) && clean.Player2.PowerMeter.Points==0,"new-run");
    }
    catch(Exception e) {issues.Add(e.ToString());}
    if(issues.Count>0) failures++;
    cases.Add(new {name,checks,issues,evidence});
    Console.WriteLine($"{name} {checks.Count} checks {string.Join(", ",issues)}");
}
File.WriteAllText(args[2],JsonSerializer.Serialize(new {actual,fixture=Hash(args[0]),failures,cases}));
return failures==0 && cases.Count==11 ? 0 : 1;
