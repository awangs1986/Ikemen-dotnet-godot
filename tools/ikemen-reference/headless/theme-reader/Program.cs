// T52.5: consume the package's actual Core, not a second parser or a simulated HUD.
using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

if (args.Length != 1)
    throw new ArgumentException("Usage: ThemeReader CONTENT");

string Hash(ReadOnlySpan<byte> raw) => Convert.ToHexString(SHA256.HashData(raw)).ToLowerInvariant();
var root = Path.GetFullPath(args[0]);
// DesktopStartup.Load requires a legacy script file. Use the same registered native entry
// as DesktopGame; an unregistered System must still fail instead of silently falling back.
var modes = new DesktopGameModes<DesktopStartupPlan>();
modes.Register("external/script/main.lua", new DesktopNativeModules().Bind);
var startup = modes.Open(root, [], false);
var assets = new ScreenpackAssets(startup);
string fight = assets.ReadStartupFightDefinition();
const string player = "chars/kfm_zss/kfm_zss.def";
var game = MatchDefinition.Load(root, player, player, "stages/kfm.def", fight, motifDefinition: startup.MotifPath);
var layout = new FightScreenContent(startup, game);
var bars = FightScreenLifeBars.Load(layout) ?? throw new InvalidDataException("No authored lifebars");
var faces = FightScreenIdentity.Load(layout) ?? throw new InvalidDataException("No authored HUD");
object Face(int number, FightScreenFace? face)
{
    var key = face?.Portrait?.Sprite ?? throw new InvalidDataException($"Missing real portrait: {number}");
    var archive = game.GetHudFighter(number).Sprites ?? throw new InvalidDataException("Character sprites");
    var image = archive.Find(key.Group, key.Number);
    return new
    {
        key.Group, key.Number, Archive = archive.Source, Found = image != null,
        Size = image == null ? null : new[] { image.Width, image.Height },
        Indices = image == null ? null : Hash(image.Indices.Span),
        Position = new[] { face!.Position.X, face.Position.Y }
    };
}
object? Story()
{
    const string storyPath = "data/a04/story.def";
    if (!File.Exists(Path.Combine(root, storyPath))) return null;
    var story = ScreenpackStoryboard.Load(startup, storyPath) ?? throw new InvalidDataException("Storyboard");
    var live = new StoryboardPlayback(story);
    var scene = live.Scene;
    var text = scene.Layers.Single(l => l.Text != null).Text!;
    var reference = text.Style.Font;
    string file = reference.File ?? throw new InvalidDataException("Missing inline font name");
    var font = ScreenpackFont.LoadResolved(startup, file, reference.Height);
    var sounds = new List<object>();
    var clocks = new List<int>();
    for (int n = 0; n != 3; n++)
    {
        int due = live.Time;
        live.Advance(StoryboardCommand.None);
        clocks.Add(live.Time);
        foreach (var cue in live.StartedSounds)
            sounds.Add(new { Tick = due, After = live.Time, cue.Sample.Group, cue.Sample.Number, cue.Sample.Samples, cue.Sample.SampleRate });
    }
    return new
    {
        scene.Duration, text.Content, Font = new { font.DefinitionPath, font.FilePath,
            Size = new[] { font.Size.X, font.Size.Y }, Advance = font.MeasureBitmap(text.Content) },
        Archive = story.Sprites?.Source, Count = story.Sprites?.Sprites.Count ?? 0,
        story.SpriteWarning, story.SoundWarnings, Clocks = clocks, Sounds = sounds
    };
}

Console.WriteLine(JsonSerializer.Serialize(new
{
    Core = Hash(File.ReadAllBytes(typeof(DesktopStartup).Assembly.Location)),
    startup.Language, startup.MotifPath, Fight = game.Setup.Fight,
    Hud = new { bars.Sprites.Source, bars.Sprites.Sprites.Count, bars.HasLifeBarArtwork,
        P1 = new[] { bars.Player1.Position.X, bars.Player1.Position.Y },
        P2 = new[] { bars.Player2.Position.X, bars.Player2.Position.Y } },
    Left = Face(1, faces.Player1Face), Right = Face(2, faces.Player2Face),
    Story = Story()
}));
