using System.IO.Compression;
using System.Numerics;
using Ikemen.Core;

internal static class StoryboardVideoChecks
{
    public static void Run()
    {
        var root = Directory.CreateTempSubdirectory("ikemen-storyboard-video-");
        try
        {
            root.CreateSubdirectory("data/theme/video");
            root.CreateSubdirectory("video");
            File.WriteAllText(Path.Combine(root.FullName, "data/theme/system.def"), """
                [Info]
                name = Dock
                [Files]
                logo.storyboard = logo.def
                intro.storyboard = intro.def
                [fr.Files]
                intro.storyboard =
                """);
            File.WriteAllText(Path.Combine(root.FullName, "data/theme/logo.def"), """
                [Info]
                localcoord = 1280,720
                [Scene 0]
                bg.name = LogoBG
                end.time = 200
                [LogoBG Upper]
                type = video
                path = logo.webm
                id = 17
                start = -10,20
                layerno = 2
                scalemode = fit
                scalefilter = LaNcZoS
                loop = 1
                volume = 42
                [LogoBG Lower]
                type = video
                path = packed.zip/clips/loop.webm
                [OtherBG Hidden]
                type = video
                path = logo.webm
                [LogoBGCtrlDef]
                ctrlid = 17, 99
                looptime = 12
                [LogoBGCtrl Hide]
                type = Visible
                time = 0
                value = 0
                [LogoBGCtrl Wrong target]
                type = Visible
                ctrlid = 42
                time = 1
                value = 1
                [LogoBGCtrl Reveal]
                type = Visible
                time = 2
                value = 1
                [LogoBGCtrl Pause]
                type = Enable
                time = 3
                value = 0
                [LogoBGCtrl Resume]
                type = Enable
                time = 5
                value = 1
                """);
            File.WriteAllText(Path.Combine(root.FullName, "data/theme/intro.def"), "[Scene 0]\nend.time=10\n");
            File.WriteAllBytes(Path.Combine(root.FullName, "data/theme/video/logo.webm"), [17]);
            File.WriteAllBytes(Path.Combine(root.FullName, "video/logo.webm"), [99]);
            using (var archive = ZipFile.Open(Path.Combine(root.FullName, "packed.zip"), ZipArchiveMode.Create))
            using (var member = archive.CreateEntry("clips/loop.webm").Open())
                member.WriteByte(51);

            var startup = new DesktopGameModes<DesktopStartupPlan>();
            startup.Register("external/script/main.lua", plan => plan);
            var english = startup.Open(root.FullName, ["-r", "data/theme/system.def"], false, "en");
            var opening = ScreenpackStoryboard.OpeningPaths(english).ToArray();
            Require(opening.Length == 2 && opening[0].EndsWith("logo.def") && opening[1].EndsWith("intro.def"),
                "The logo precedes the intro");
            var storyboard = ScreenpackStoryboard.Load(english, opening[0])!;
            var scene = storyboard.Scenes.Single();
            Require(storyboard.LocalSize == new Vector2(1280, 720) && scene.Duration == 200, "Authored timing and coordinates");
            Require(scene.Videos.Count == 2, "Only videos in the selected background are visible");
            var video = scene.Videos[0];
            Require(video.ReadMedia().SequenceEqual(new byte[] { 17 }), "The definition's video directory takes precedence");
            Require(video.Start == new Vector2(-10, 20) && video.Layer == 2 && video.Scale == StoryboardVideoScale.Fit &&
                video.ScaleFilter == StoryboardVideoScaleFilter.Lanczos && video.Loop && video.Volume == 42,
                "The authored video location, layer, scale, filter, loop and volume are retained");
            Require(scene.Videos[1].Volume == 100 && scene.Videos[1].ScaleFilter == StoryboardVideoScaleFilter.FastBilinear &&
                scene.Videos[1].ReadMedia().SequenceEqual(new byte[] { 51 }), "ZIP video keeps the default volume and scale filter");
            var gated = scene.Background!.StartStoryboardLayer(video.Id);
            var untargeted = scene.Background.StartStoryboardLayer(scene.Videos[1].Id);
            var expected = new (bool Visible, bool Enabled, long Tick)[]
            {
                (false, true, 0), (false, true, 1), (true, true, 2), (true, false, 3),
                (true, false, 3), (true, true, 3), (true, true, 4),
                (true, true, 5), (true, true, 6), (true, true, 7), (true, true, 8),
                (true, true, 9), (false, true, 10),
            };
            for (int tick = 0; tick < expected.Length; tick++)
            {
                Require((gated.Visible, gated.Enabled, gated.MediaTicks) == expected[tick],
                    $"Storyboard visibility and enabled time at tick {tick}");
                Require((untargeted.Visible, untargeted.Enabled, untargeted.MediaTicks) == (true, true, tick),
                    $"The controller targets only its declared layer at tick {tick}");
                gated.Advance();
                untargeted.Advance();
            }
            CheckInvalidVideoSettings(english, "scalemode");
            CheckInvalidVideoSettings(english, "scalefilter");
            var french = english with { Language = "fr" };
            Require(ScreenpackStoryboard.OpeningPaths(french).SequenceEqual(opening.Take(1)), "A localized blank disables the intro");
        }
        finally
        {
            root.Delete(recursive: true);
        }
        Console.WriteLine("PASS storyboard startup order, named video backgrounds, authored layer fields and ZIP asset lookup");
    }

    private static void CheckInvalidVideoSettings(DesktopStartupPlan startup, string key)
    {
        // The media path must resolve for scale validation. The parser never needs to decode it.
        string path = $"data/theme/{key}.def";
        File.WriteAllText(Path.Combine(startup.ContentRoot, path), $$"""
            [Scene 0]
            bg.name = Movie
            bgm = cue.ogg
            end.time = 4
            [Scene 1]
            bg.name = Movie
            end.time = 2
            [Scene 2]
            bg.name = Credits
            end.time = 5
            [Movie First]
            type = video
            path = logo.webm
            [Movie Invalid]
            type = video
            path = logo.webm
            {{key}} = broken
            [Credits Next]
            type = video
            path = logo.webm
            """);
        var story = ScreenpackStoryboard.Load(startup, path)!;
        Require(story.Scenes.Count == 3 && story.Scenes[0].Music?.FileName == "cue.ogg" &&
            story.Scenes[0].Duration == 4, $"{key}: keep the first scene and its music cue");
        foreach (var scene in story.Scenes.Take(2))
            Require(scene.Background is null && scene.Videos.Count == 0 &&
                scene.BackgroundError?.Contains(key + " 'broken'") == true,
                $"{key}: reject the entire named background, including its valid sibling, on both references");
        var playback = new StoryboardPlayback(story);
        for (int i = 0; i < 20 && playback.Active && playback.SceneIndex != 2; i++)
            playback.Advance(StoryboardCommand.None);
        Require(playback.Active && playback.SceneIndex == 2 && playback.Scene.BackgroundError is null &&
            playback.Scene.Videos.Count == 1, $"{key}: the next independent background still plays");

        File.WriteAllText(Path.Combine(startup.ContentRoot, path), $$"""
            [BG Movie]
            type = video
            path = logo.webm
            {{key}} = broken
            """);
        try { ScreenpackBackground.LoadStage(startup.ContentRoot, path, "en"); }
        catch (InvalidDataException error) when (error.Message.Contains(key + " 'broken'")) { return; }
        throw new InvalidOperationException($"{key}: a battle stage must still reject malformed video settings.");
    }

    private static void Require(bool condition, string description)
    {
        if (!condition) throw new InvalidOperationException(description);
    }
}
