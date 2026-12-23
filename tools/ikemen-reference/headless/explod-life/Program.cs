using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

// Actual character script/controller path, independent of the locked Go CPU adapter.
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
    .Replace("st4 = round.cns", "st4 = round.cns\nst5 = life.zss"));
File.AppendAllText(Path.Combine(prefix, "robot.air"), """

[Begin Action 4730]
0,0,0,0,3
0,1,0,0,5

[Begin Action 4731]
0,0,0,0,2
0,1,0,0,1

[Begin Action 4732]
0,0,0,0,1
Clsn1: 1
Clsn1[0] = -7,-6,7,6
0,1,0,0,2
0,0,0,0,5

""");
string fight = Path.Combine(game, "reference/fight.def");
File.WriteAllText(fight, File.ReadAllText(fight).Replace("[Files]", "[Files]\nfightfx.air = fx.air\nfightfx.sff = fx.sff"));
File.WriteAllText(Path.Combine(game, "reference/fx.air"), "[Begin Action 120]\n0,0,0,0,2\n0,1,0,0,1\n");
File.Copy(Path.Combine(prefix, "robot.sff"), Path.Combine(game, "reference/fx.sff"));
var cases = JsonSerializer.Deserialize<Case[]>(File.ReadAllText(Path.Combine(output, "../cases.json")))!;
foreach (var sc in cases)
{
    string file = Path.Combine(output, sc.Name);
    Directory.CreateDirectory(file);
    File.WriteAllText(Path.Combine(prefix, "life.zss"), sc.Script);
    File.WriteAllText(Path.Combine(file, "life.zss"), sc.Script);
    var def = MatchDefinition.Load(game, hero, hero, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini", matchWins: 2);
    var match = def.Start(783);
    string one(IReadOnlyList<string>? values) => (values ?? []).SingleOrDefault() ?? "";
    object take(FightingMatch current)
    {
        var block = sc.Impact == "guard" && current.NextFrame is >= 3 and < 7 ? InputBits.Right : InputBits.None;
        var f = current.Step(new(current.NextFrame, InputBits.None, block));
        return new
        {
            T = f.ScriptGameTime, f.Tick, Input = (int)block,
            X = f.Player1.Position.X, Y = f.Player1.Position.Y,
            P1 = one(f.Player1.DebugClipboard), P2 = one(f.Player2.DebugClipboard),
            H = one(f.Helpers?.SingleOrDefault()?.Fighter.DebugClipboard),
            Contact = f.Contacts.Count == 0 ? 0 : f.Contacts.Single().Guarded ? 2 : 1,
            Sounds = f.SoundEvents, Hp = f.Player2.Life, Warnings = current.ConsoleHistory.ToArray(),
            f.Round.Number, f.RoundRestarted, f.RoundState, f.RngState,
            Items = f.Explods.Select(e => new double[]{e.OwnerSlot,e.Instance,e.Id,e.Action,e.Age,
                    e.Presented.ElementIndex,e.Position.X,e.Position.Y,e.Priority,e.Layer}).ToArray(),
            Sheet = f.Explods.Select(e => e.FightEffects).ToArray()
        };
    }
    var rows = new List<object>();
    var cuts = new List<(int cut, FightingMatchSnapshot snap)>();
    int limit = sc.Name == "round" ? 145 : 14;
    for (int n = 0; n < limit; n++)
    {
        rows.Add(take(match));
        if (n is 1 or 3 or 5 || n == 22 && sc.Name == "round")
            cuts.Add((n + 1, match.CaptureSnapshot()));
    }
    File.WriteAllText(Path.Combine(file, "frames.json"), JsonSerializer.Serialize(rows));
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
record Case(string Name, string Impact, string Script);
