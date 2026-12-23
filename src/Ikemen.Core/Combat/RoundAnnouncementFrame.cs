namespace Ikemen.Core.Combat;

public enum RoundResultAnnouncementKind { None, Win, AiWin, AiLose, Draw }

/// <summary>
/// Announcement timer values from the last logic tick. Each timer starts at zero and holds its endpoint
/// when the cue completes. A negative value means its first tick is pending or the cue was skipped.
/// Use the visibility flags for drawing, since sounds and artwork can begin on different ticks.
/// </summary>
public readonly record struct RoundAnnouncementFrame(
    int RoundTick, int FightTick, int FinishTick, int ResultTick, bool SingleRound, bool FinalRound)
{
    internal static RoundAnnouncementFrame Inactive { get; } = new(-1, -1, -1, -1, false, false);

    public bool RoundVisible { get; init; }
    public bool FightVisible { get; init; }
    public bool FinishVisible { get; init; }
    public bool ResultVisible { get; init; }
    /// <summary>The finish code used to process the last finish timer tick.</summary>
    public RoundFinish FinishKind { get; init; }
    public RoundResultAnnouncementKind ResultKind { get; init; }
    /// <summary>The zero-based team side whose result style is active, or -1 for a draw or absent cue.</summary>
    public int ResultSide { get; init; } = -1;
    /// <summary>The number of simultaneous slots used to select the active result style.</summary>
    public int ResultTeamSize { get; init; } = 1;
}

internal readonly record struct FightScreenScriptInfo(int Width, int Height, string Name, string Author)
{
    internal static FightScreenScriptInfo Default { get; } = new(320, 240, "", "");
}
