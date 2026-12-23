// Ikemen GO v1.0.0 char.go: Char.lifeSet and hitResultCheck.
// See ../THIRD-PARTY-NOTICES.txt.
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal bool ReceivedGuardKnockout { get; private set; }
    internal RoundWinMethod DefeatMethod { get; private set; }
    internal bool HideWinIcons => assertions.HasFlag(MovementAssertion.NoWinIconDisplay);

    private void RecordDefeatMethod()
    {
        if (MoveType != 'H')
        {
            if (StateOwner.PlayerNumber == PlayerNumber) DefeatMethod = RoundWinMethod.Suicide;
            // A borrowed state retains its author's physical side across ModifyPlayer team changes.
            else if (StateOwner.SlotTeamSide == SlotTeamSide) DefeatMethod = RoundWinMethod.Teammate;
            return;
        }

        if (HitSourcePlayerNumber == PlayerNumber) DefeatMethod = RoundWinMethod.Suicide;
        // The original compares the source's player slot, not the script-writable HitDef team.
        else if (HitSourcePlayerNumber > 0 && ((HitSourcePlayerNumber ^ PlayerNumber) & 1) == 0)
            DefeatMethod = RoundWinMethod.Teammate;
        else if (ReceivedGuardKnockout) DefeatMethod = RoundWinMethod.Cheese;
        else if ((ReceivedHitAttributes & HitFilterDefinition.HyperHitMask) != 0) DefeatMethod = RoundWinMethod.Hyper;
        else if ((ReceivedHitAttributes & HitFilterDefinition.SpecialHitMask) != 0) DefeatMethod = RoundWinMethod.Special;
        else if ((ReceivedHitAttributes & HitFilterDefinition.Throws) != 0) DefeatMethod = RoundWinMethod.Throw;
        else DefeatMethod = RoundWinMethod.Normal;
    }
}
