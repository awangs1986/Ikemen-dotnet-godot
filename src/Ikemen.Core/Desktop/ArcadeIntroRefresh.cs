namespace Ikemen.Core;

/// <summary>The command consumed by one campaign intro step and the outgoing refresh owner.</summary>
public readonly record struct ArcadeIntroRefresh(StoryboardCommand Command, bool NaturalEnd, bool Interrupted)
{
    public static ArcadeIntroRefresh Take(ref StoryboardCommand pending, bool localSingle, StoryboardPlayback playback)
    {
        var command = pending;
        pending = StoryboardCommand.None;
        if (localSingle && command != StoryboardCommand.None)
            playback.BeginDueIntroFade();
        return new(command,
            localSingle && command == StoryboardCommand.None && playback.FinishesOnNextAdvance,
            localSingle && command is (StoryboardCommand.Cancel or StoryboardCommand.SkipScene));
    }
}
