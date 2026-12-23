using System.Reflection;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Content;
using Ikemen.Core.Commands;
using Ikemen.Core.Combat;

var root = args[0];
const string fighter = "chars/hit-confirm/fighter.def";
const string rival = "chars/hit-confirm/robot.def";
const string setting = "save/config.ini";
var cfg = Path.Combine(root, setting);
var source = File.ReadAllText(cfg);
if (!File.Exists(Path.Combine(root, ".input-fixture"))) throw new Exception("isolated fixture required");
// Read the loaded configuration, not the expected setting or a guessed default.
var readMode = typeof(MatchDefinition).GetProperty("OpposingDirections",
    BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMemberException();
var modes = new DesktopGameModes<DesktopStartupPlan>();
modes.Register("external/script/main.lua", plan => plan);
var variant = File.ReadAllText(Path.Combine(root, fighter)).Replace("[Info]", "[Info]\nikemenversion = 1.0")
    .Replace("fighter.cmd", "matrix.cmd");
File.WriteAllText(Path.Combine(root, "chars/hit-confirm/matrix.def"), variant);
var cases = JsonSerializer.Deserialize<Case[]>(File.ReadAllBytes(args[1]))!;
using var writer = new StreamWriter(new FileStream(args[2], FileMode.CreateNew));
int frames = 0;
foreach (var c in cases)
{
    File.WriteAllText(cfg, source + $"\n[Input]\nSOCDResolution = {c.Mode}\nButtonAssist = {c.Assist}\n");
    var plan = modes.Open(root, ["-nojoy"], persist:false);
    var definition = MatchDefinition.Load(root, fighter, rival, "stages/robot-duel.def", "reference/fight.def", setting);
    var mode = (OpposingDirectionResolution)readMode.GetValue(definition)!;
    File.WriteAllText(Path.Combine(root, "chars/hit-confirm/matrix.cmd"), c.Cmd);
    var pkg = new CharacterPackageImporter(root, "chars/hit-confirm/matrix.def", setting).Reload();
    FighterCommandSet names;
    try
    {
        names = FighterCommandSet.Load(root,pkg);
    }
    catch (FormatException ex)
    {
        writer.WriteLine(JsonSerializer.Serialize(new { c.Name, Error=ex.Message }));
        continue;
    }
    var buffer = names.CreatePlayer(mode);
    LocalButtonAssist assist = new();
    int tick = 0;
    foreach (var f in c.Frames)
    {
        var bits = assist.Filter((InputBits)f.Input, plan.Configuration.ButtonAssist && f.Active);
        buffer.Step(bits, f.Facing, f.HitPause, f.PauseEnd);
        writer.WriteLine(JsonSerializer.Serialize(new {
            c.Name, Tick=tick++, Mode=(int)mode, Assist=plan.Configuration.ButtonAssist, Filtered=(int)bits,
            Active=names.Names.Where(name=>buffer.IsActive(name)).Distinct().Order(StringComparer.Ordinal),
            Memory=FighterCommandBuffer.CounterNames.Select(name=>buffer.InputTime(name)),
            Previous=FighterCommandBuffer.CounterNames.Select(name=>buffer.PreviousInputTime(name))
        }));
        frames++;
    }
}
Console.WriteLine($"observed {cases.Length} scenarios, {frames} sampled command states");
record Sample(int Input, int Facing, bool Active, bool HitPause, bool PauseEnd);
record Case(string Name, int Mode, int Assist, string Cmd, Sample[] Frames);
