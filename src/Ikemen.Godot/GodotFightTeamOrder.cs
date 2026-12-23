// Ikemen GO v1.0.0 fightscreen.go: FightScreen.syncTeamOrder.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using Ikemen.Core.Combat;

namespace Ikemen.Godot;

internal static class GodotFightTeamOrder
{
    public static FighterFrame? FighterAt(CombatFrame frame, int position)
    {
        var fighter = frame.FindPlayer(position);
        int member = (position - 1) / 2;
        if (fighter?.Tag is not { } tag || tag.Order == member) return fighter;

        var initial = position % 2 == 1 ? frame.Player1 : frame.Player2;
        if (initial.Tag?.Order == member) return initial;
        if (frame.Partners is not null)
            foreach (var partner in frame.Partners)
                if (partner.Slot % 2 == position % 2 && partner.Tag?.Order == member) return partner;
        return fighter;
    }
}
