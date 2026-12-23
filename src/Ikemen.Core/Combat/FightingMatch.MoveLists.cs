// Ikemen GO v1.0.0 menu.lua: choose the movelists of active human-controlled fighters.
// See ../THIRD-PARTY-NOTICES.txt.
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core.Combat;

public sealed record FighterMoveList(int Slot, string Name, string Text);

public sealed partial class FightingMatch
{
    public IReadOnlyList<FighterMoveList> CommandLists() => roots
        .Where(actor => actor.State.AiLevel == 0)
        .OrderBy(actor => actor.State.TeamSide)
        .Select(actor => new FighterMoveList(actor.Slot, actor.Fighter.DisplayName, actor.State.MoveList))
        .ToArray();
}
