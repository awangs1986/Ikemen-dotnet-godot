// T52-A04: join line-level diagnostics to the shipped Core's actual resolver results.
// This validates authored, simple one-value DEF entries only; it does not interpret language fallbacks.
using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;

if (args.Length != 1) throw new ArgumentException("Usage: MediaLinks CONTENT");
string Hash(byte[] raw) => Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
var root = Path.GetFullPath(args[0]);
var modes = new DesktopGameModes<DesktopStartupPlan>();
modes.Register("external/script/main.lua", new DesktopNativeModules().Bind);
var startup = modes.Open(root, [], false);
var music = BackgroundMusic.ForMotif(startup);
const string stage = "stages/kfm.def", intro = "chars/kfm_zss/intro.def", logo = "data/ikemen1/logo.def";
var start = ScreenpackStoryboard.Load(startup, intro)!.Scenes[0];
var splash = ScreenpackStoryboard.Load(startup, logo)!.Scenes[0];

object Locate(string file, string group, string key, string? selected, string? resolved)
{
    var raw = File.ReadAllBytes(Path.Combine(root, file));
    int line = 0, found = 0;
    string active = "", authored = "";
    foreach (string text in File.ReadLines(Path.Combine(root, file)))
    {
        line++;
        string content = text.Split(';', 2)[0].Trim();
        if (content.StartsWith('[') && content.EndsWith(']')) { active = content[1..^1].Trim(); continue; }
        if (!active.Equals(group, StringComparison.OrdinalIgnoreCase)) continue;
        string[] item = content.Split('=', 2);
        if (item.Length != 2 || !item[0].Trim().Equals(key, StringComparison.OrdinalIgnoreCase)) continue;
        if (found != 0) throw new InvalidDataException($"Duplicate {file}/{group}/{key}");
        found = line;
        authored = item[1].Trim();
    }
    if (found == 0 || authored.Length == 0 || (selected != null && selected != authored))
        throw new InvalidDataException($"No exact declaration: {file}/{group}/{key}");
    return new { file, digest = Hash(raw), line = found, group, key, authored, selected, resolved };
}
object Song(string file, string group, string key, BackgroundMusicTrack? track)
{
    if (track == null) throw new InvalidDataException($"Empty candidate pool: {file}/{key}");
    return Locate(file, group, key, track.FileName, track.Path);
}
var video = splash.Videos.SingleOrDefault();
var result = new List<object> { Locate(logo, "BG0 Ikemen Logo", "path", null, video?.Path) };
foreach (string scope in new[] { "title", "select", "vs" })
    result.Add(Song(startup.MotifPath, "Music", scope + ".bgm", music.Select(scope)));
result.Add(Song(intro, "Scene 0", "bgm", start.Music));
result.Add(Song(stage, "Music", "bgmusic", BackgroundMusic.ForStage(root, stage).Select("")));
Console.WriteLine(JsonSerializer.Serialize(new
{
    core = Hash(File.ReadAllBytes(typeof(DesktopStartup).Assembly.Location)), entries = result,
    logoError = splash.BackgroundError, videoLine = video?.SourceLine, videos = splash.Videos.Count
}));
