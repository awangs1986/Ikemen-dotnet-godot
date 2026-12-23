using System.IO.Compression;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

// Deliberately use the public content importer, authored ZSS and live capture.
// No reflection, test-only power setter, display or audio backend is involved.
string root = Path.GetFullPath(args[1]);
string game = Path.Combine(root, "game");
ZipFile.ExtractToDirectory(args[0], game);
const string hero = "chars/hit-confirm/robot.def", modified = "chars/hit-confirm/temporary-side.def";
const string options = "reference/config.ini", local = "reference/temporary-side.ini";
string zss = Path.Combine(game, "chars/hit-confirm/temporary-side.zss");
var setup = MatchDefinition.Load(game, hero, hero, "stages/robot-duel.def", "reference/fight.def", options).Setup;
var config = File.ReadAllText(Path.Combine(game, options));
File.WriteAllText(Path.Combine(game, modified), File.ReadAllText(Path.Combine(game, hero))
    .Replace("[Info]", "[Info]\nikemenversion = 1.0")
    .Replace("st4 = round.cns", "st4 = round.cns\nst5 = temporary-side.zss"));
var cases = JsonSerializer.Deserialize<Scene[]>(File.ReadAllText(Path.Combine(root, "scenes.json")))!;
foreach (var scene in cases)
{
    string here = Path.Combine(root, scene.Name);
    Directory.CreateDirectory(here);
    string chosen = scene.Default ? config : config.Replace("[Options]",
        $"[Options]\nTeam.PowerShare = {(scene.Share ? 1 : 0)}");
    File.WriteAllText(Path.Combine(game, local), chosen + $"\n[Debug]\nConsoleRows = {scene.Rows}\n");
    File.WriteAllText(zss, scene.Script);
    File.Copy(zss, Path.Combine(here, "probe.zss"));
    var start = setup with { Player1 = scene.Slot == 1 ? modified : hero, Config = local };
    if (scene.Simul) start = start with { Player1SimulPartners = [new(scene.Slot == 3 ? modified : hero, 1)] };
    var match = start.Load(game).Start(783);
    object Take(FightingMatch run)
    {
        var f = run.Step(new(run.NextFrame, InputBits.None, InputBits.None));
        var h = f.Helpers!.Single();
        var partner = f.Partners?.Single();
        if (scene.Simul != (partner != null) || f.Contacts.Count != 0 || f.RoundRestarted)
            throw new Exception(scene.Name + ": wrong roster or unexpected contact");
        return new
        {
            T = f.ScriptGameTime, f.Tick, f.RoundState, f.Player1.State,
            Power = new [] { f.Player1.PowerMeter.Points, f.Player2.PowerMeter.Points,
                partner?.PowerMeter.Points ?? -1, h.Fighter.PowerMeter.Points },
            h.ParentId, h.HelperId, h.Id, f.RngState,
            Log = (scene.Slot == 1 ? f.Player1 : partner!).DebugClipboard?.SingleOrDefault() ?? "",
            Warnings = run.ConsoleHistory.ToArray()
        };
    }
    for (int t = 4; t < 6; ++t)
    {
        var intro = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
        if (intro.ScriptGameTime != t || intro.Helpers?.Count > 0)
            throw new InvalidDataException(scene.Name + ": unexpected intro " + intro.ScriptGameTime);
    }
    var rows = new List<object>();
    var cuts = new List<(int n,FightingMatchSnapshot snap)>();
    for (int i = 0; i < 11; i++)
    {
        rows.Add(Take(match));
        if (i is 1 or 2 or 3 or 8) cuts.Add((i + 1, match.CaptureSnapshot()));
    }
    File.WriteAllText(Path.Combine(here,"frames.json"), JsonSerializer.Serialize(rows));
    foreach (var (cut, snap) in cuts)
    {
        var copy = snap.Restore();
        var replay = JsonSerializer.Serialize(Enumerable.Range(cut, rows.Count - cut).Select(_ => Take(copy)).ToArray());
        File.WriteAllText(Path.Combine(here,$"restore-{cut}.json"),replay);
        if (replay != JsonSerializer.Serialize(rows.Skip(cut)))
            throw new Exception(scene.Name + ": unexpected replay at " + cut);
    }
}
record Scene(string Name, bool Share, bool Simul, int Slot, int Rows, bool Default, string Script);
