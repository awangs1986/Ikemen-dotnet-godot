using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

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
    .Replace("st4 = round.cns", "st4 = round.cns\nst5 = contact.zss"));
File.AppendAllText(Path.Combine(prefix, "robot.air"), """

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

[Begin Action 4735]
0,0,0,0,1
Clsn1: 1
Clsn1[0] = -30,-6,30,6
0,1,0,0,5
0,0,0,0,4

[Begin Action 4736]
0,0,0,0,1
Clsn1: 1
Clsn1[0] = -7,-6,7,6
0,1,0,0,5
0,0,0,0,4

""");
const string simul = "stages/simul-contact.def";
File.WriteAllText(Path.Combine(game, simul), """
    [StageInfo]
    localcoord = 320,240
    [PlayerInfo]
    p1startx = -80
    p2startx = 0
    p4startx = 40
    """);
var cases = JsonSerializer.Deserialize<Case[]>(File.ReadAllText(Path.Combine(output, "../cases.json")))!;
foreach (var sc in cases)
{
    string file = Path.Combine(output, sc.Name);
    Directory.CreateDirectory(file);
    File.WriteAllText(Path.Combine(prefix, "contact.zss"), sc.Script);
    File.WriteAllText(Path.Combine(file, "contact.zss"), sc.Script);
    var def = new MatchSetup(hero, hero, sc.Simul ? simul : "stages/robot-duel.def", "reference/fight.def", "reference/config.ini", 90);
    if (sc.Simul) def = def with { Player2SimulPartners = [new(hero, 2)] };
    var match = def.Load(game).Start(783);
    string one(IReadOnlyList<string>? values) => (values ?? []).SingleOrDefault() ?? "";
    object take(FightingMatch current, bool observe = true)
    {
        var block = sc.Guard && current.NextFrame is >= 3 and < 7 ? InputBits.Right : InputBits.None;
        var input = new TwoPlayerInputFrame(current.NextFrame, InputBits.None, block);
        var phases = new List<object>();
        var f = observe ? current.StepWithCollisionObservation(input, null, MatchRoundClockOrder.Direct, sample =>
        {
            var shots = current.CaptureProjectileCollisions();
            phases.Add(new
            {
                Step = sample.Boundary.ToString(), T = sample.GameTime, sample.EngineTick, sample.ContactCount,
                Objects = shots.Select(v => new double[]{v.OwnerSlot,v.OwnerId,v.Id,(int)v.Status,v.Hits,
                    v.PriorityPoints,v.Position.X,v.Position.Y,v.Velocity.X,v.Velocity.Y}).ToArray(),
                Attack = shots.Select(v => v.Attack.WorldBounds).ToArray(),
                Hurt = shots.Select(v => v.Hurt.WorldBounds).ToArray(),
                Keys = shots.Select(v => v.Instance).ToArray()
            });
        }) : current.Step(input);
        return new
        {
            T = f.ScriptGameTime, f.Tick, Phases = phases, Input = (int)block,
            X = f.Player1.Position.X, Q = f.Player2.Position.X, R = f.Partners?.SingleOrDefault()?.Position.X,
            P1 = one(f.Player1.DebugClipboard), P2 = one(f.Player2.DebugClipboard),
            H = one(f.Helpers?.SingleOrDefault()?.Fighter.DebugClipboard),
            Contacts = f.Contacts.Select(c => new int[]{c.Attacker,c.Target,c.ProjectileId??-1,c.Guarded?2:1}).ToArray(),
            Boxes = f.Contacts.Select(c => new { c.Attack,c.Hurt }).ToArray(),
            Sounds = f.SoundEvents, Hp = f.Player2.Life, Partner = f.Partners?.SingleOrDefault()?.Life,
            Warnings = current.ConsoleHistory.ToArray(), f.RngState,
            Instances = f.Projectiles.Select(p => p.Instance).ToArray(),
            Shots = f.Projectiles.Select(p => new double[]{p.OwnerSlot,p.Id,(int)p.Status,p.Age,p.Hits,
                    p.Action,p.Presented?.ElementIndex??-1,p.Position.X,p.Position.Y}).ToArray()
        };
    }
    var rows = new List<object>();
    var cuts = new List<(int cut, FightingMatchSnapshot snap)>();
    for (int n = 0; n < 14; n++)
    {
        rows.Add(take(match));
        if (n is 2 or 3 or 5) cuts.Add((n + 1, match.CaptureSnapshot()));
    }
    File.WriteAllText(Path.Combine(file, "frames.json"), JsonSerializer.Serialize(rows));
    var plain = def.Load(game).Start(783);
    var control = Enumerable.Range(0, rows.Count).Select(_ => take(plain, false)).ToArray();
    File.WriteAllText(Path.Combine(file, "plain.json"), JsonSerializer.Serialize(control));
    foreach (var (cut, snap) in cuts)
    {
        var branch = snap.Restore();
        var replay = Enumerable.Range(cut, rows.Count - cut).Select(_ => take(branch)).ToArray();
        var raw = JsonSerializer.Serialize(replay);
        File.WriteAllText(Path.Combine(file, $"restore-{cut}.json"), raw);
        if (raw != JsonSerializer.Serialize(rows.Skip(cut))) throw new InvalidDataException(sc.Name + " restore " + cut);
    }
    Console.WriteLine(sc.Name);
}
record Case(string Name, string Script, bool Simul, bool Guard);
