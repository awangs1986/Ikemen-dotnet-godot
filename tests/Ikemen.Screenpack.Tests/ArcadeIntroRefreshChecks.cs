using Ikemen.Core;

internal static class ArcadeIntroRefreshChecks
{
    internal static void Run()
    {
        // Only timing is needed. The roster handoff at 541 already steps the first scene.
        // The original first labels intro at 542 and hands the natural terminal step to VS.
        var intro = Story(Scene(300, 15), Scene(300, 15), Scene(300, 15), Scene(300, 15), Scene(600, 90));
        var failures = new List<string>();
        Check("no-confirm", intro, 541, -1, StoryboardCommand.None, 2345, true);
        Check("early-confirm", intro, 541, 2230, StoryboardCommand.SkipScene, 2230, false);
        Check("confirm-2254", intro, 541, 2254, StoryboardCommand.SkipScene, 2254, false);
        Check("confirm-2255", intro, 541, 2255, StoryboardCommand.SkipScene, 2345, true);
        Check("confirm-2256", intro, 541, 2256, StoryboardCommand.SkipScene, 2345, true);
        Check("cancel-fading", intro, 541, 2255, StoryboardCommand.Cancel, 2345, true);
        Check("early-cancel", intro, 541, 2230, StoryboardCommand.Cancel, 2230, false);
        // The virtual keyboard sends one press edge for the continuous 2343–2347 hold.
        // The VS screen must inherit no pending intro command.
        Check("held-transition", intro, 541, 2343, StoryboardCommand.SkipScene, 2345, true);

        var shortStory = Story(Scene(12, 4));
        Check("short-before", shortStory, 0, 7, StoryboardCommand.SkipScene, 7, false);
        Check("short-at", shortStory, 0, 8, StoryboardCommand.SkipScene, 12, true);
        Check("short-after", shortStory, 0, 9, StoryboardCommand.SkipScene, 12, true);
        Check("cancel-ends-file", Story(Scene(12, 4), Scene(20, 2)), 0, 8, StoryboardCommand.Cancel, 12, true);
        Check("skip-reaches-next-scene", Story(Scene(12, 4), Scene(20, 2)), 0, 8, StoryboardCommand.SkipScene, 33, true);
        CheckTextAndOtherModes(failures);
        // A command already available before the engine step is still a valid interruption.
        var ordinary = new StoryboardPlayback(shortStory);
        for (int i = 0; i < 8; i++) ordinary.Advance(StoryboardCommand.None);
        ordinary.Advance(StoryboardCommand.SkipScene);
        if (ordinary.Active) failures.Add("Ordinary pre-step skip at the fade boundary was suppressed");
        if (failures.Count != 0) throw new InvalidOperationException(string.Join(Environment.NewLine, failures));
        Console.WriteLine("PASS Arcade intro refresh timing, pending commands and ordinary storyboard skip");

        void Check(string name, ScreenpackStoryboard story, int first, int press,
            StoryboardCommand command, int terminalStep, bool natural)
        {
            var playback = new StoryboardPlayback(story);
            var pending = StoryboardCommand.None;
            for (int tick = first; tick <= terminalStep; tick++)
            {
                if (tick == press) pending = command;
                int sceneTime = playback.Time;
                var refresh = ArcadeIntroRefresh.Take(ref pending, true, playback);
                playback.Advance(refresh.Command);
                if (pending != StoryboardCommand.None)
                    throw new InvalidOperationException($"{name} left a consumed command pending at {tick}");
                if (playback.Active) continue;
                if (tick != terminalStep || refresh.NaturalEnd != natural || refresh.Interrupted == natural)
                    failures.Add($"{name} finished at UI {tick} (scene time {sceneTime}, natural {refresh.NaturalEnd}), expected UI {terminalStep} (natural {natural})");
                return;
            }
            failures.Add($"{name} still active after UI {terminalStep}");
        }
    }

    private static void CheckTextAndOtherModes(List<string> failures)
    {
        var layer = new StoryboardLayer(1, 12, new(new(-1, -1, -1, default, default), default, 0, null))
        {
            Text = new("ABC", new(new(false, -1, null, 0, 0, 255, 255, 255, 255, 0), default,
                default, default, 0, null), 20, default, default, default)
        };
        var dialogue = new StoryboardPlayback(Story(Scene(12, 4) with { Layers = [layer] }));
        var other = new StoryboardPlayback(Story(Scene(12, 4)));
        for (int tick = 0; tick < 8; tick++)
        {
            dialogue.Advance(StoryboardCommand.None);
            other.Advance(StoryboardCommand.None);
        }
        var pending = StoryboardCommand.SkipScene;
        dialogue.Advance(ArcadeIntroRefresh.Take(ref pending, true, dialogue).Command);
        if (!dialogue.Active || dialogue.TextAt(layer).Content != "ABC" || dialogue.Fade().Alpha != 63)
            failures.Add("The first fade refresh must still process text reveal");
        pending = StoryboardCommand.SkipScene;
        other.Advance(ArcadeIntroRefresh.Take(ref pending, false, other).Command);
        if (other.Active) failures.Add("Other campaign modes must retain their pre-step command");
    }

    private static StoryboardScene Scene(int duration, int fade) =>
        new(duration, null, default, new(default, new(fade, 0, 0, 0, -1, default)), [], null);

    private static ScreenpackStoryboard Story(params StoryboardScene[] scenes) =>
        new(new(320, 240), null, new(), scenes, 0, "a", "m", true, true, true);
}
