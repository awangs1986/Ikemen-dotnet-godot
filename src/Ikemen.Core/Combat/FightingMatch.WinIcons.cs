// Ikemen GO v1.0.0 system.go: stepRoundState and roundEndDecision, and fightscreen.go: FightScreenWinIcon.
// See ../THIRD-PARTY-NOTICES.txt.
using System.Collections.Immutable;

namespace Ikemen.Core.Combat;

public enum RoundWinMethod { Normal, Special, Hyper, Cheese, Time, Throw, Suicide, Teammate }

/// <summary>A win awarded for display when the round's win pose begins.</summary>
public readonly record struct RoundWinIcon(RoundWinMethod Method, RoundWinQuality Quality, int Round, int Tick);

public readonly record struct RoundWinIconSide(int RequiredWins, ImmutableArray<RoundWinIcon> Wins, bool Hidden);

public readonly record struct RoundWinIconsFrame(RoundWinIconSide Player1, RoundWinIconSide Player2);

public sealed partial class FightingMatch
{
    private ImmutableArray<RoundWinIcon> firstWinIcons = [], secondWinIcons = [];

    private void RegisterWinIcons()
    {
        bool awardDraw = winner < 0 && AwardDraw;
        if ((winner == 0 || awardDraw) && firstWinIcons.Length < firstWins)
            firstWinIcons = firstWinIcons.Add(new(time == 0 ? RoundWinMethod.Time : second.State.DefeatMethod,
                firstWinQuality, roundNumber, tick));
        if ((winner == 1 || awardDraw) && secondWinIcons.Length < secondWins)
            secondWinIcons = secondWinIcons.Add(new(time == 0 ? RoundWinMethod.Time : first.State.DefeatMethod,
                secondWinQuality, roundNumber, tick));
    }

    private RoundWinIconsFrame CaptureWinIcons() => new(
        new(trainingDummy is null || definition.SecondSide.IsTurns ? firstWinsRequired : 0, firstWinIcons, first.State.HideWinIcons),
        new(trainingDummy is null || definition.FirstSide.IsTurns ? secondWinsRequired : 0, secondWinIcons, second.State.HideWinIcons));
}
