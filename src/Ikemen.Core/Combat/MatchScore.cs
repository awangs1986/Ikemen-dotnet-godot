namespace Ikemen.Core.Combat;

/// <summary>One set of single-precision score counters per team, shared by its roots and helpers.</summary>
public readonly record struct MatchScoreTotals(float Player1, float Player2);

internal sealed class MatchScore(MatchScoreTotals starting)
{
    private readonly float[] roundPoints = new float[2];
    private readonly float[] previousRounds = [starting.Player1, starting.Player2];
    private readonly int[] recordedRounds = [(int)starting.Player1, (int)starting.Player2];

    internal MatchScore Copy()
    {
        var copy = new MatchScore(default);
        roundPoints.CopyTo(copy.roundPoints, 0);
        previousRounds.CopyTo(copy.previousRounds, 0);
        recordedRounds.CopyTo(copy.recordedRounds, 0);
        return copy;
    }

    internal float Current(int team) => team is 1 or 2 ? roundPoints[team - 1] : 0;

    internal float Total(int team) => team is 1 or 2 ? previousRounds[team - 1] + roundPoints[team - 1] : 0;

    // The public game stats truncate each round separately. Arcade uses those stats for the next HUD.
    internal MatchScoreTotals RecordedTotals => new(recordedRounds[0] + (int)roundPoints[0],
        recordedRounds[1] + (int)roundPoints[1]);

    internal void Add(int team, float points)
    {
        if (team is 1 or 2 && points != 0) roundPoints[team - 1] += points;
    }

    internal void RestartRound() => System.Array.Clear(roundPoints);

    internal void BeginNextRound()
    {
        for (int team = 0; team < roundPoints.Length; team++)
        {
            previousRounds[team] += roundPoints[team];
            recordedRounds[team] += (int)roundPoints[team];
            roundPoints[team] = 0;
        }
    }
}
