using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

static void Need(bool ok, string reason)
{
    if (!ok) throw new InvalidDataException(reason);
}

static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

string core = Digest(File.ReadAllBytes(typeof(FightingMatch).Assembly.Location));
Need(args.Length == 3 && args[2] == core && !File.Exists(args[1]), "Core identity or output");
var reports = new List<object>();
int differences = 0;
foreach (string game in Directory.GetDirectories(args[0]).Order())
{
    string name = Path.GetFileName(game);
    var parts = name.Split('-');
    bool dialogue = parts[0] == "dialog", enabled = parts[1] is "enabled" or "open";
    bool active = parts[2] == "active";
    string prefix = $"[{parts[0]}]";
    Need(parts.Length == 3 && (dialogue || parts[0] == "volume") &&
         parts[2] is "active" or "false" or "deleted", "Unknown case");
    string hero = "chars/reference-walker/reference-walker.def", other = "chars/receiver/reference-walker.def";
    var setup = MatchDefinition.Load(game, hero, other, "stages/reference-flat.def", "reference/fight.def",
        "reference/config.ini", matchWins: 1, motifDefinition: "reference/system.def").Setup;
    var mode = new MatchModeContext(1, 1)
    {
        Name = "quickvs", DirectMotifLoaded = true, SuppressDialogue = !dialogue || !enabled
    };
    var match = (setup with { ModeContext = mode }).Load(game).StartLive(783);
    match.ObserveMusicScriptState(new(null, 0, 0, 0, null), 100);
    var edits = new List<(int Time, int? Volume)>();
    var sequence = new List<object>();
    for (int index = 0; index < 20; index++)
    {
        if (!dialogue && enabled && match.GameTime == 6) match.ObserveMusicControllerOpened();
        var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
        foreach (var command in frame.MusicCommands.OfType<CombatMusicCommand.Modify>())
            edits.Add((frame.ScriptGameTime, command.Volume));
        sequence.Add(new { frame.Tick, frame.ScriptGameTime, frame.RngState, volume = frame.MusicCommands
            .OfType<CombatMusicCommand.Modify>().Select(edit => edit.Volume).ToArray(), layout = frame.Dialogue != null });
    }
    var observed = match.ConsoleHistory.Where(x => x.Contains(prefix, StringComparison.Ordinal))
        .Select(x => x[x.IndexOf(prefix, StringComparison.Ordinal)..].Trim()).ToArray();
    string[] original = File.ReadLines(Path.Combine(game, "ref.log"))
        .Where(x => x.Contains(prefix, StringComparison.Ordinal))
        .Select(x => x[x.IndexOf(prefix, StringComparison.Ordinal)..].Trim()).ToArray();
    int size = dialogue ? 11 : 12;
    var mismatch = Enumerable.Range(0, Math.Max(original.Length, observed.Length))
        .Where(i => original.ElementAtOrDefault(i) != observed.ElementAtOrDefault(i))
        .Select(i => new { index=i, original=original.ElementAtOrDefault(i), actual=observed.ElementAtOrDefault(i) }).ToArray();
    bool packet = !dialogue && active && enabled
        ? edits.Count == 2 && edits[0] == (7, 41) && edits[1] == (9, 133) : edits.Count == 0;
    bool values = true;
    if (dialogue)
        values = original.Any(x => x == $"[dialog] Dialogue after 7 1 56 {(enabled && active ? 1 : 0)} 0 2 -18 0 1000 7 7");
    else
        foreach (string line in original)
        {
            string[] fields = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            int time = int.Parse(fields[3]);
            bool after = fields[2] == "after";
            int writes = enabled && active ? (time > 9 || time == 9 && after ? 2 : time > 7 || time == 7 && after ? 1 : 0) : 0;
            int volume = writes == 2 ? 100 : writes == 1 ? 41 : 27;
            values &= fields[6] == volume.ToString() && fields[7] == writes.ToString() && fields[8] == fields[6];
        }
    bool pass = packet && values && original.Length == size && mismatch.Length == 0;
    if (!pass) differences++;
    reports.Add(new { name, pass, enabled, active, original, observed, mismatch, packet, values, sequence,
        script = Digest(File.ReadAllBytes(Path.Combine(game, "chars/reference-walker/subjects.zss"))) });
}
Need(reports.Count == 15, "Incomplete cases");
File.WriteAllText(args[1],JsonSerializer.Serialize(new { core, differences, cases=reports }));
return differences == 0 ? 0 : 1;
