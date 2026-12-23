using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ikemen.Core;

// KFM only. C# mode key, no Lua file or third-party module. No audio output.
if (args.Length != 5) throw new ArgumentException("content root, actor, scene, withdrawn directory, report");
var root = args[0];
var actor = args[1];
var kind = args[2];
if (actor is not ("kfm" or "kfm720" or "kfm_zaxis" or "kfm_zss") || kind is not ("intro" or "ending"))
    throw new ArgumentException("outside scope");
var fighter = $"chars/{actor}/{actor}.def";
var expected = $"chars/{actor}/{kind}.def";
var markerRel = $"chars/{actor}/{kind}.mp3";
var marker = Path.Combine(root, markerRel);
var parking = Path.Combine(args[3], actor + "-" + kind + ".txt");
if (File.Exists(marker) || File.Exists(parking)) throw new IOException("would overwrite");
var stub = Encoding.ASCII.GetBytes("T50 resolver-only; not audio: " + markerRel + "\n");
var modes = new DesktopGameModes<DesktopStartupPlan>();
modes.Register("external/script/main.lua", startup => startup);
var plan = modes.Open(root, ["-r", "data/ikemen1/system.def"], false, "en");
var arms = new List<object>();
foreach (var arm in new[] { "absent", "marker", "withdrawn" })
{
    if (arm == "marker")
    {
        using var isolated = new FileStream(marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        isolated.Write(stub);
        isolated.Flush(true);
    }
    if (arm == "withdrawn")
    {
        if (!File.ReadAllBytes(marker).SequenceEqual(stub)) throw new InvalidDataException("marker modified");
        File.Move(marker, parking, overwrite: false);
    }
    var endPath = kind == "ending" ? ScreenpackStoryboard.ArcadeEndingPath(plan, fighter) : null;
    var board = (kind == "intro" ? ScreenpackStoryboard.LoadArcadeIntro(plan, fighter)
        : endPath == null ? null : ScreenpackStoryboard.Load(plan, endPath))
        ?? throw new InvalidDataException("missing storyboard");
    var scenes = board.Scenes.Select((item, index) => new {
        index, item.Duration, item.Music, assetHash = item.Music?.Path is { } path ?
            Convert.ToHexString(SHA256.HashData(BackgroundMusic.ReadTrack(root, path))).ToLowerInvariant() : null,
        item.BackgroundError, artLayers = item.Layers.Count
    }).ToArray();
    var normal = Trace(board, -1);
    var first = Trace(board, 0);
    var later = Trace(board, board.Scenes[0].Duration + 3);
    arms.Add(new { arm, endPath, board.CanCancel, board.StartScene, board.StopMusic, board.SoundWarnings,
        board.SpriteWarning, hasSprites = board.Sprites is not null, exists = File.Exists(marker), scenes,
        normal, first, later });
}
using (var trace = new FileStream(args[4], FileMode.CreateNew, FileAccess.Write, FileShare.Read))
{
    JsonSerializer.Serialize(trace, new { actor, kind, fighter, expected, markerRel, arms });
    trace.Flush(true);
}
static object Trace(ScreenpackStoryboard board, int cancel)
{
    var play = new StoryboardPlayback(board);
    var steps = new List<object>();
    var time = 0;
    var byScene = new List<object>();
    var last = -1;
    while (play.Active && time < 4000)
    {
        int index = play.SceneIndex;
        var choice = cancel == time ? StoryboardCommand.Cancel : StoryboardCommand.None;
        if (last != index)
        {
            byScene.Add(new { at = time, index, start = play.Time, selected = play.Scene.Music });
            last = index;
        }
        int before = play.Time;
        play.Advance(choice);
        steps.Add(new[] { time, index, before, (int)choice, play.SceneIndex, play.Time, play.StartedSounds.Count });
        time++;
    }
    int finalScene = play.SceneIndex, finalTime = play.Time;
    bool terminal = !play.Active;
    play.Advance(StoryboardCommand.None);
    return new { cancel, steps = time, byScene, terminal, finalScene, finalTime, finalAgain = play.SceneIndex,
        endTime = play.Time, activeAgain = play.Active, traceSha256 =
            Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(steps))).ToLowerInvariant() };
}
