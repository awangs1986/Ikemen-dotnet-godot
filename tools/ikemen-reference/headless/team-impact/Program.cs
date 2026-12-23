using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
string core = Hash(typeof(FightingMatch).Assembly.Location);
if (core != args[3] || Directory.Exists(args[1]) || File.Exists(args[2])) throw new Exception("Wrong Core or output path");
const string hero = "chars/hit-confirm/robot.def", fighter = "chars/hit-confirm/impact.def";
const string stage = "stages/robot-duel.def", config = "reference/config.ini", fight = "reference/fight.def";
var issues = new List<string>();
var records = new Dictionary<string,object>();
foreach (string mode in new[]{"throw","single","multi","override","projectile","outro","team-outro","outro-off"})
{
    var evidence = new Dictionary<string,object>();
    records[mode] = evidence;
    var errors = new List<string>();
    evidence["errors"] = errors;
    void Check(bool condition,string reason) { if(!condition) errors.Add(reason); }
    try
    {
        string root = Path.Combine(args[1],mode);
        ZipFile.ExtractToDirectory(args[0],root);
        string folder = Path.Combine(root,"chars/hit-confirm");
        File.WriteAllText(Path.Combine(root,fighter),File.ReadAllText(Path.Combine(root,hero))
            .Replace("st4 = round.cns","st4 = impact.cns")
            .Replace("anim = robot.air","anim = impact.air"));
        File.WriteAllText(Path.Combine(folder,"impact.air"),File.ReadAllText(Path.Combine(folder,"robot.air")) + """


            [Begin Action 1870]
            Clsn1Default: 1
            Clsn1[0] = -240,-72,240,0
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        bool outro = mode.Contains("outro");
        bool team = !outro || mode=="team-outro";
        bool drop = mode is "throw" or "single";
        string attr = mode=="throw" ? "NT" : mode=="projectile" ? "NP" : "NA";
        string once = mode=="throw" ? "" : "hitonce = " + (mode=="multi" ? "0" : "1");
        string trigger = outro ? "RoundState = 4" : "GameTime = 10";
        string hit = mode=="projectile" ? "Projectile\nprojid = 7\nprojanim = 1870\nprojremovetime = 6" : "HitDef";
        string script = $"""
            [Statedef -3]
            [State -3, award timeout to side one]
            type = LifeSet
            trigger1 = TeamSide = 2 && GameTime = 6
            value = 50

            [State -3, hold the earlier target in a hit state]
            type = ChangeState
            trigger1 = PlayerNo = 4 && GameTime = 7
            value = 1871

            [State -3, one override]
            type = HitOverride
            trigger1 = PlayerNo = 1 && {(mode=="override"?1:0)}
            attr = S, NA
            time = -1
            stateno = 5000

            [State -3, attack]
            type = ChangeState
            trigger1 = PlayerNo = 2 && {trigger} && StateNo != 1870
            value = 1870

            [Statedef 1871]
            type = S
            movetype = H
            physics = N
            anim = 0
            ctrl = 0

            [Statedef 1870]
            type = S
            movetype = A
            physics = N
            anim = 1870
            ctrl = 0

            [State 1870, register an old target]
            type = TargetAdd
            trigger1 = Time = 0 && {(outro?0:1)}
            playerid = (Player(4),ID)

            [State 1870, bind the earlier target]
            type = TargetBind
            trigger1 = Time = 0 && {(outro?0:1)}
            pos = -40,0
            time = 12

            [State 1870, fresh contact]
            type = {hit}
            trigger1 = Time = 1 && {(mode=="outro-off"?0:1)}
            attr = S, {attr}
            {once}
            hitflag = MAF
            damage = 11,0
            pausetime = 0,0
            ground.velocity = 0,0
            ground.hittime = 12
            sparkno = -1
            hitsound = -1
            """;
        File.WriteAllText(Path.Combine(folder,"impact.cns"),script);
        var setup = new MatchSetup(fighter,fighter,stage,fight,config,RoundTimeTicks:30) {
            Player2SimulPartners = team ? [new(fighter,2)] : null, MatchWins = 1, MaxDraws = 0 };
        var match = setup.Load(root).Start(783);
        static CombatFrame Step(FightingMatch m) => m.Step(new(m.NextFrame,InputBits.None,InputBits.None));
        static object View(CombatFrame f) => new { f.ScriptGameTime,f.RoundState,f.RngState,f.Round.Winner,
            f.Player1.Life, f.Player2.TargetIds, oldBinding=f.FindPlayer(4)?.TargetBinding,
            oldPosition=f.FindPlayer(4)?.Position,oldState=f.FindPlayer(4)?.State,
            contacts=f.Contacts.Select(x=>new{x.Attacker,x.Target,x.ProjectileId}).ToArray() };
        CombatFrame pre=Step(match);
        for(int i=0;i<150 && !match.Complete && pre.Player2.State!=1870;i++) pre=Step(match);
        evidence["before"]=View(pre);
        Check(pre.Player2.State==1870 && pre.Contacts.Count==0,"arming");
        if (!outro) Check(pre.Player2.TargetIds is [58] && pre.FindPlayer(4)?.TargetBinding?.BinderId==57,"prior binding");
        var fork=match.CaptureSnapshot().Restore();
        var impact=Step(match);
        var after=Step(match);
        evidence["impact"]=View(impact);
        evidence["after"]=View(after);
        Check(JsonSerializer.Serialize(new[]{View(impact),View(after)})==
              JsonSerializer.Serialize(new[]{View(Step(fork)),View(Step(fork))}),"branch");
        Check(impact.RngState==pre.RngState && after.RngState==pre.RngState,"unexpected random draw");
        if (mode=="outro-off") Check(impact.Contacts.Count==0 && after.Player1.Life==pre.Player1.Life,"muted");
        else Check(impact.Contacts is [{Attacker:2,Target:1}],"contact");
        if (outro)
        {
            Check(impact.RoundState==4 && after.RoundState==4,"outro timing");
            if(mode!="outro-off") Check(after.Player1.Life==pre.Player1.Life-11,"late damage");
            for (int i=0;i<600 && !match.Complete;i++) Step(match);
            Check(match.Complete && match.WinnerTeam==1,"settled winner");
        }
        else
        {
            Check(drop ? impact.Player2.TargetIds is [56] : mode=="override" ?
                  impact.Player2.TargetIds is [58] : impact.Player2.TargetIds is [58,56],"target identity");
            Check((impact.FindPlayer(4)?.TargetBinding is null)==drop,"old binding");
        }
    }
    catch(Exception error) { errors.Add(error.ToString()); }
    if(errors.Count>0) issues.Add(mode);
    Console.WriteLine(mode+" "+string.Join(", ",errors));
}
File.WriteAllText(args[2],JsonSerializer.Serialize(new {core,fixture=Hash(args[0]),issues,records}));
return issues.Count==0?0:1;
