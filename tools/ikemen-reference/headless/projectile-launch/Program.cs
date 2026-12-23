using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

// Probe the actual script layer. A successful skip must not consume an instance ID.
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
string stage = Path.Combine(game, "stages/robot-duel.def");
string open = File.ReadAllText(stage);
string wall = open.Replace("boundleft = -160", "boundleft = 0").Replace("boundright = 160", "boundright = 0")
    .Replace("p1startx = -52", "p1startx = 0").Replace("p2startx = 52", "p2startx = 160")
    .Replace("screenleft = 15", "screenleft = 0").Replace("screenright = 15", "screenright = 0");
var scenarios = JsonSerializer.Deserialize<Case[]>(File.ReadAllText(Path.Combine(output, "../cases.json")))!;
foreach (var sc in scenarios)
{
    string file = Path.Combine(output, sc.Name);
    Directory.CreateDirectory(file);
    File.WriteAllText(Path.Combine(prefix, "expire.zss"), sc.Script);
    File.WriteAllText(Path.Combine(file, "launch.zss"), sc.Script);
    var cfg = config.Replace("[Config]", $"[Config]\nProjectileMax = {sc.Limit}") + $"\n[Debug]\nConsoleRows = {sc.Rows}\n";
    File.WriteAllText(ini, cfg);
    File.WriteAllText(stage, sc.Corner ? wall : open);
    var def = MatchDefinition.Load(game, hero, hero, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini", matchWins: 2);
    var match = def.Start(783);
    string one(IReadOnlyList<string>? values) => (values ?? []).SingleOrDefault() ?? "";
    object take(FightingMatch current)
    {
        bool guarding = sc.Strike == "guard";
        var block = guarding && current.NextFrame is >= 3 and < 7 ? InputBits.Right : InputBits.None;
        var f = current.Step(new(current.NextFrame, InputBits.None, block));
        var expectedHit = f.Tick == 7 && sc.Strike != null;
        var life = f.Tick <= 7 || sc.Strike == null ? 130 : guarding ? 123 : 106;
        if (f.Tick != f.ScriptGameTime || f.Contacts.Count != (expectedHit ? 1 : 0) || f.Player2.Life != life ||
            (expectedHit && f.Contacts[0].Guarded != guarding))
            throw new InvalidDataException("unexpected clock or fighter contact " + sc.Name + "/" + f.Tick);
        if (sc.Corner && (f.Player1.Position.X != 0 || (f.Tick == 7 && f.Player2.Position.X != 160)))
            throw new InvalidDataException($"unexpected corner positions: {sc.Name} tick {f.Tick} {f.Player1.Position.X} {f.Player2.Position.X}");
        return new
        {
            X1 = f.Player1.Position.X,
            X2 = f.Player2.Position.X,
            ProjectileId = f.Contacts.Select(c => c.ProjectileId).ToArray(),
            T = f.Tick,
            P1 = one(f.Player1.DebugClipboard),
            P2 = one(f.Player2.DebugClipboard),
            H = one(f.Helpers?.SingleOrDefault()?.Fighter.DebugClipboard),
            Shots = f.Projectiles.Select(p => new double[]{p.OwnerSlot,p.Instance,p.Id,(int)p.Status,p.Age,p.Hits,p.Action,p.Presented?.ElementIndex??-1,
                    p.Position.X,p.Position.Y,p.Velocity.X,p.Velocity.Y,p.Facing}).ToArray(),
            History = current.ConsoleHistory.ToArray(),
            Rng = f.RngState,
            Hp = f.Player2.Life,
            Contacts = f.Contacts.Select(c => c.Guarded).ToArray()
        };
    }
    var rows = new List<object>();
    var cuts = new List<(int cut, FightingMatchSnapshot snap)>();
    using var capture = new StringWriter();
    try
    {
        Console.SetOut(capture);
        for (int n = 0; n < 14; n++)
        {
            rows.Add(take(match));
            if (n is 1 or 2 or 3 or 4 or 8) cuts.Add((n + 1, match.CaptureSnapshot()));
        }
        File.WriteAllText(Path.Combine(file, "frames.json"), JsonSerializer.Serialize(rows));
        File.WriteAllText(Path.Combine(file, "stdout"), capture.ToString());
        foreach (var (cut, snap) in cuts)
        {
            var branch = snap.Restore();
            var replay = Enumerable.Range(cut, rows.Count - cut).Select(_ => take(branch)).ToArray();
            var raw = JsonSerializer.Serialize(replay);
            File.WriteAllText(Path.Combine(file, $"restore-{cut}.json"), raw);
            if (raw != JsonSerializer.Serialize(rows.Skip(cut))) throw new InvalidDataException(sc.Name + " restore " + cut);
        }
    }
    finally { Console.SetOut(mode); }
    Console.WriteLine(sc.Name);
}

record Case(string Name, int Limit, int Rows, string Script, string? Strike, bool Corner);
