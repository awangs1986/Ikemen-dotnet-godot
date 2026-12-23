using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Combat;

namespace Ikemen.Core.States;

public sealed partial class FighterStateMachine
{
    internal MatchRoster? Roster { private get; set; }
    internal int PlayerNumber => playerSlot;
    internal Func<int, bool>? ReadDecisiveRound { private get; set; }
    // The original uses slot parity, including when an attached stage actor reads it directly.
    internal bool DecisiveRound => ReadDecisiveRound?.Invoke(1 + ((PlayerNumber - 1) & 1)) ?? false;
    internal bool IsRootCharacter => !IsHelper;
    internal int TeamSide { get; private set; }
    internal int SlotTeamSide => 1 + ((PlayerNumber - 1) & 1);
    // Char.win, lose and roundsWon use slot parity unless the actor is currently neutral.
    internal int RoundResultSide => TeamSide == 0 ? 0 : SlotTeamSide;
    internal int MemberIndex { get; set; }
    private MatchTeam Team => TeamSide == 0 ? default : Roster?.Team(SlotTeamSide) ?? new(TeamMode.Single, 1, PlayerNumber);
    internal TeamMode TeamMode => Team.Mode;
    internal int TeamSize => TeamSide == 0 ? Roster?.NeutralPlayerCount ?? 0 : Team.Size;
    internal int TagOrder => Roster?.TagPosition(this) ?? MemberIndex;
    internal int TeamLeader => TeamMode is TeamMode.Simul or TeamMode.Tag ? Team.Leader : PlayerNumber;
    internal int PartnerCount => TeamMode is TeamMode.Simul or TeamMode.Tag ? Team.Size - 1 : 0;
    private FighterStateMachine? SingleEnemy => Opponent is { Standby: false } other ? other : null;
    internal int EnemyCount => Roster?.Enemies(this).Count() ?? (SingleEnemy is null ? 0 : 1);
    internal FighterStateMachine? Partner(int index) => Roster?.Partner(this, index);
    internal FighterStateMachine? Enemy(int index) => index < 0 ? null : Roster is null
        ? (index == 0 ? SingleEnemy : null) : Roster.Enemies(this).ElementAtOrDefault(index);
    internal FighterStateMachine? EnemyNear(int index) =>
        Roster is { } roster ? roster.EnemyNear(this, index) : index == 0 ? SingleEnemy : null;
    internal FighterStateMachine? P2ListOpponent(int index) => index == 0
        ? ActiveOpponent : Roster?.NearestOpponent(this, index);

    internal FighterStateMachine? Player(int number) => Roster is null
        ? (number == PlayerNumber ? this : null) : Roster.Player(number);
    internal FighterStateMachine? PlayerAtIndex(int index) =>
        Roster is { } roster ? roster.PlayerAtIndex(index) :
            index == 0 && !DestroyRequested && !ExecutionDisabled ? this : null;

    internal int CreationIndex => Roster?.CreationIndex(this) ?? (DestroyRequested ? -1 : 0);

    internal int PlayerCount => Roster?.PlayerCount ?? (DestroyRequested ? 0 : 1);

    internal FighterStateMachine? PlayerById(int id) => Roster is null
        ? (id >= 0 && id == ScriptId && !DestroyRequested && !ExecutionDisabled ? this : null) : Roster.PlayerById(id);

    // char.go partnerTag walks forward from the executing slot with a single wrap.
    // Ordinary Partner instead indexes the side from its first slot, skipping self.
    private FighterStateMachine? TagPartnerAt(int index)
    {
        const int playerSlots = 12;
        if (index < 0 || index > playerSlots / 2 - 2) return null;
        int slot = PlayerNumber - 1 + 2 * (index + 1);
        if (slot / 2 > PartnerCount) slot -= 2 * (PartnerCount + 1);
        return Player(slot + 1) is { TeamSide: > 0 } partner ? partner : null;
    }

    // compiler_functions.go emits these operands in a fixed order. A negative
    // selector stops evaluation, not the final application of earlier choices.
    private void ApplyTagParticipation(bool tagOut, Dictionary<string, CnsExpression> parameters)
    {
        if (ResolveControllerTarget(parameters, tagOut ? "TagOut" : "TagIn") is not { } target) return;
        bool? applySelf = null, partnerControl = null;
        int partnerIndex = -1, partnerState = -1;
        ReadParameters();
        if (applySelf ?? (partnerIndex < 0 && (!tagOut || partnerState < 0))) target.Standby = tagOut;
        if (target.TagPartnerAt(partnerIndex) is not { } partner) return;
        partner.Standby = tagOut;
        if (partnerState >= 0) partner.RequestState(partnerState, partner.StateOwner);
        if (partnerControl is { } control) partner.Control = control;

        void ReadParameters()
        {
            if (parameters.TryGetValue("self", out var self)) applySelf = self(this).Boolean;
            if (parameters.TryGetValue("partner", out var selector))
            {
                int index = selector(this).Integer;
                if (index < 0) return;
                partnerIndex = index;
            }
            if (parameters.TryGetValue("stateno", out var stateNumber))
            {
                int state = stateNumber(this).Integer;
                if (state < 0) return;
                target.RequestState(state, target.StateOwner);
                applySelf ??= true;
            }
            if (parameters.TryGetValue("memberno", out var member))
            {
                int number = member(this).Integer;
                target.Roster?.SwapTagOrder(target, number);
            }
            if (parameters.TryGetValue("partnerstateno", out var partnerNumber))
            {
                int state = partnerNumber(this).Integer;
                if (state < 0) return;
                partnerState = state;
            }
            if (tagOut) return;
            if (parameters.TryGetValue("ctrl", out var ctrl))
            {
                target.Control = ctrl(this).Boolean;
                applySelf ??= true;
            }
            if (parameters.TryGetValue("partnerctrl", out var partnerCtrl)) partnerControl = partnerCtrl(this).Boolean;
            if (parameters.TryGetValue("leader", out var leader))
            {
                int number = leader(this).Integer;
                target.Roster?.ChangeTagLeader(target.TeamSide, number);
            }
        }
    }
}
