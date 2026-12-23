using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

// ConsoleHistory is deliberate: invalid animation notices are never stdout.
string source = Path.GetFullPath(args[0]);
string output = Path.GetFullPath(args[1]);
Directory.CreateDirectory(output);
string game = Path.Combine(output, "game");
ZipFile.ExtractToDirectory(source, game);
const string hero = "chars/hit-confirm/robot.def";
string prefix = Path.GetDirectoryName(Path.Combine(game, hero))!;
string actor = Path.Combine(game, hero);
File.WriteAllText(actor, File.ReadAllText(actor)
    .Replace("[Info]", "[Info]\nikemenversion = 1.0")
    .Replace("st4 = round.cns", "st4 = round.cns\nst5 = expire.zss"));
File.AppendAllText(Path.Combine(prefix, "robot.air"), """

[Begin Action 4730]
0,0,0,0,3
0,1,0,0,5

[Begin Action 4732]
0,0,0,0,1
Clsn1: 1
Clsn1[0] = -7,-6,7,6
0,1,0,0,2
0,0,0,0,5

[Begin Action 4733]
0,0,0,0,1
Clsn2: 1
Clsn2[0] = -3,-4,3,4
0,1,0,0,2
0,0,0,0,5

[Begin Action 4734]
Clsn2Default: 1
Clsn2[0] = -3,-4,3,4
0,0,0,0,30

[Begin Action 4731]
0,0,0,0,2
0,1,0,0,1

""");
string ini = Path.Combine(game, "reference/config.ini");
string config = File.ReadAllText(ini);
var mode = Console.Out;
var fields = new JsonSerializerOptions { WriteIndented = true };
foreach (string path in new[] { "timeout", "hit", "guard", "cancel" })
    foreach (var owner in new[] { "root", "helper", "orphan", "borrow" })
        foreach (int last in new[] { 4731, -1, 4799 })
            foreach (int cap in new[] { 15, 2, 0 })
            {
                string id = $"{path}-{owner}-{last}-{cap}";
                string file = Path.Combine(output, id);
                Directory.CreateDirectory(file);
                string shoot = $"Projectile {{ projid: 72; projanim: 4730; projremanim: {last}; offset: 14,-50; velocity: 1,0; remvelocity: 2,0; projremovetime: 2; }}";
                if (path is "hit" or "guard")
                {
                    shoot = $"Projectile {{ projid: 72; projanim: 4732; projhitanim: {last}; projremanim: -1; projcancelanim: -1; " +
                        "offset: 100,-10; velocity: 2,0; remvelocity: 2,0; projremovetime: 5; attr: S, NP; damage: 24,7; " +
                        "hitflag: MAF; guardflag: MA; pausetime: 0,0; guard.pausetime: 0,0; ground.type: High; ground.hittime: 8; " +
                        "ground.velocity: 0,0; sparkno: -1; guard.sparkno: -1; hitsound: -1; guardsound: -1; }";
                }
                else if (path == "cancel")
                {
                    shoot = $"Projectile {{ projid: 72; projanim: 4733; projcancelanim: {last}; projhitanim: -1; projremanim: -1; " +
                        "offset: 50,-50; velocity: 1,0; remvelocity: 2,0; projremovetime: 5; projpriority: 1; projhits: 1; }";
                }
                string opposing = path == "cancel" ? "if !IsHelper && TeamSide = 2 && GameTime = 6 { Projectile { projid: 73; " +
                    "projanim: 4734; projcancelanim: -1; offset: 52,-50; projremovetime: 6; projpriority: 1; projhits: 1; } }" : "";
                string launch = owner == "root" ? "if GameTime = 6 { " + shoot + " }" :
                    "if GameTime = 5 { Helper { name: \"ShotMaker\"; helpertype: player; id: 93; stateno: 4738; ownprojectile: " + (owner == "borrow" ? "0" : "1") + "; } }";
                string script = $$"""
        [Statedef -4]
        if !IsHelper && TeamSide = 1 {
            {{launch}}
            if GameTime >= 6 {
                PrintToConsole { text: "R45:%d:%d:%d:%d:%d:%d:%d:%d"; params: GameTime,RoundTime,NumProjID(72),ProjContactTime(72),ProjHitTime(72),ProjGuardedTime(72),ProjCancelTime(72),ProjContactTime(77); }
            }
        }
        {{opposing}}
        [Statedef 4738; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
        if GameTime = 6 { {{shoot}} }
        if GameTime >= 6 {
            DisplayToClipboard { text: "H45:%d:%d:%d:%d:%d:%d:%d:%d"; params: GameTime,ID,NumProjID(72),ProjContactTime(72),ProjHitTime(72),ProjGuardedTime(72),ProjCancelTime(72),ProjContactTime(77); }
        }
        {{(owner == "orphan" ? "if GameTime = 7 { DestroySelf {} }" : "")}}
        """;
                File.WriteAllText(Path.Combine(prefix, "expire.zss"), script);
                File.WriteAllText(Path.Combine(file, "expire.zss"), script);
                File.WriteAllText(ini, config + $"\n[Debug]\nConsoleRows = {cap}\n");
                var definition = MatchDefinition.Load(game, hero, hero, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini", matchWins: 2);
                var match = definition.Start(783);
                using var console = new StringWriter();
                Console.SetOut(console);
                object Await(FightingMatch current)
                {
                    var block = path == "guard" && current.NextFrame is >= 3 and < 7 ? InputBits.Right : InputBits.None;
                    var f = current.Step(new(current.NextFrame, InputBits.None, block));
                    return new
                    {
                        t = f.Tick,
                        gt = f.ScriptGameTime,
                        state = f.Player1.State,
                        rng = f.RngState,
                        hp = f.Player2.Life,
                        contacts = f.Contacts.Select(c => c.Guarded).ToArray(),
                        helpers = f.Helpers?.Select(h => new { id = h.Id, s = h.Fighter.State, q = h.Fighter.DebugClipboard }).ToArray(),
                        shots = f.Projectiles.Select(p => new
                        {
                            slot = p.OwnerSlot,
                            id = p.Id,
                            n = p.Instance,
                            age = p.Age,
                            st = (int)p.Status,
                            a = p.Action,
                            elem = p.Presented?.ElementIndex,
                            h = p.Hits,
                            x = p.Position.X,
                            y = p.Position.Y
                        }).ToArray(),
                        history = current.ConsoleHistory.ToArray()
                    };
                }
                try
                {
                    var frames = new List<object>();
                    var captures = new List<(int offset, FightingMatchSnapshot s)>();
                    for (int n = 0; n < 13; n++)
                    {
                        frames.Add(Await(match));
                        if (n is 2 or 3 or 4 or 9) captures.Add((n + 1, match.CaptureSnapshot()));
                    }
                    File.WriteAllText(Path.Combine(file, "frames.json"), JsonSerializer.Serialize(frames, fields));
                    File.WriteAllText(Path.Combine(file, "stdout"), console.ToString());
                    foreach (var (cut, s) in captures)
                    {
                        var branch = s.Restore();
                        var replay = Enumerable.Range(cut, frames.Count - cut).Select(_ => Await(branch)).ToArray();
                        if (JsonSerializer.Serialize(replay) != JsonSerializer.Serialize(frames.Skip(cut)))
                            throw new InvalidOperationException(id + " restore mismatch " + cut);
                        File.WriteAllText(Path.Combine(file, $"restored-{cut}.json"), JsonSerializer.Serialize(replay, fields));
                    }
                }
                finally { Console.SetOut(mode); }
                if (cap == 15 && last == 4799) Console.WriteLine(id + " ok");
            }
