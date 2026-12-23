// Ikemen GO v1.0.0 stats.go nextRound and external/script/start.lua f_matchPersistence.
// See ../THIRD-PARTY-NOTICES.txt.
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    internal readonly record struct SurvivalFighterLife(int MemberIndex, int Life, int MaximumLife, bool KnockedOut);
    private SurvivalFighterLife[] previousSurvivalTurns = [];

    internal MatchModeContext? ModeContext => definition.Setup.ModeContext;
    internal (int Remaining, int Elapsed) SurvivalRoundTimer => ReadRoundTimer();

    internal IReadOnlyDictionary<int, int> CaptureSlotPower() =>
        AllRootActors().ToDictionary(actor => actor.Slot, actor => actor.State.StoredPower);

    internal IEnumerable<SurvivalFighterLife> SurvivalPlayerLife()
    {
        foreach (var fighter in previousSurvivalTurns) yield return fighter;
        foreach (var actor in roots)
            if (actor.State.TeamSide == 1) yield return ReadSurvivalLife(actor);
    }

    private static SurvivalFighterLife ReadSurvivalLife(Actor actor) =>
        // start.f_matchPersistence indexes the original selection by the MemberNo
        // recorded in StatsLog. A Tag handoff may have changed it since selection.
        new(actor.State.TeamMode == TeamMode.Tag ? actor.State.TagOrder : actor.State.MemberIndex,
            actor.State.Life, actor.State.LifeMax, !actor.State.Alive);
}
