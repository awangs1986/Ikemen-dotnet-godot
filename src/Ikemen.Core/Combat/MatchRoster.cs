// Ikemen GO v1.0.0 char.go partner, isEnemyOf, numPartner, teamLeader and teamSize.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.States;

namespace Ikemen.Core.Combat;

public enum TeamMode { Single, Simul, Turns, Tag }

internal readonly record struct MatchTeam(TeamMode Mode, int Size, int Leader);

/// <summary>Root player slots and the live characters owned by each slot.</summary>
internal sealed class MatchRoster(MatchTeam first, MatchTeam second, bool shareTeamPower = false, bool shareTeamLife = false)
{
    private readonly SortedDictionary<int, FighterStateMachine> roots = new();
    private readonly Dictionary<int, FighterStateMachine> characters = new();
    private readonly List<FighterStateMachine> helpers = new();
    private readonly List<FighterStateMachine> creationOrder = new();
    private readonly Dictionary<int, List<FighterStateMachine>> proxyChildren = new();
    private readonly int[] teamComboHits = new int[2];
    private readonly int[] lastHitter = [-1, -1];
    private readonly MatchTeam[] teams = [first, second];
    private readonly Dictionary<int, int> tagPositions = new();
    // Immutable ranked target IDs. Push separation does not call native setPosX/Z.
    private readonly Dictionary<int, int[]> p2Candidates = new();

    internal void InvalidateP2(FighterStateMachine character)
    {
        if (character.IsPlayerType) p2Candidates.Clear();
        else p2Candidates.Remove(character.ScriptId);
    }

    internal MatchRoster Copy(Func<FighterStateMachine, FighterStateMachine> copyCharacter)
    {
        var copy = new MatchRoster(teams[0], teams[1], shareTeamPower, shareTeamLife);
        foreach (var (slot, character) in roots) copy.roots.Add(slot, copyCharacter(character));
        foreach (var (id, character) in characters) copy.characters.Add(id, copyCharacter(character));
        foreach (var helper in helpers) copy.helpers.Add(copyCharacter(helper));
        foreach (var fighter in creationOrder) copy.creationOrder.Add(copyCharacter(fighter));
        foreach (var (parentId, children) in proxyChildren)
            copy.proxyChildren.Add(parentId, children.Select(copyCharacter).ToList());
        teamComboHits.CopyTo(copy.teamComboHits, 0);
        lastHitter.CopyTo(copy.lastHitter, 0);
        foreach (var (id, position) in tagPositions) copy.tagPositions.Add(id, position);
        foreach (var (id, ids) in p2Candidates) copy.p2Candidates.Add(id, ids);
        return copy;
    }

    internal void Register(FighterStateMachine fighter)
    {
        roots.Add(fighter.PlayerNumber, fighter);
        creationOrder.Add(fighter);
        if (fighter.ScriptId >= 0) characters.Add(fighter.ScriptId, fighter);
        fighter.Roster = this;
        foreach (var subject in creationOrder) subject.ConfigureForeignCommandBanks(roots.Values);
    }

    internal MatchTeam Team(int side) => teams[side - 1];

    // char.go changeTagOrder swaps member numbers but never promotes a new leader.
    // tagPositions is the same table copied by rollback and carried across rounds.
    internal void SwapTagOrder(FighterStateMachine subject, int memberNumber)
    {
        int side = subject.TeamSide;
        if (side is not (1 or 2) || Team(side).Mode != TeamMode.Tag) return;
        var team = roots.Values.Where(f => f.SlotTeamSide == subject.SlotTeamSide && f.PlayerNumber <= Team(side).Size * 2)
            .OrderBy(TagPosition).ToArray();
        if (memberNumber < 1 || memberNumber > team.Length)
        {
            subject.Warn($"invalid member number for order swap: {memberNumber}");
            return;
        }
        int current = subject.IsRootCharacter ? TagPosition(subject) : subject.MemberIndex;
        if (current < 0 || current >= team.Length) current = team.Length - 1;
        int target = memberNumber - 1;
        tagPositions[team[current].PlayerNumber] = target;
        tagPositions[team[target].PlayerNumber] = current;
    }

    internal void ChangeTagLeader(int side, int playerNumber)
    {
        if (side is not (1 or 2) || Team(side).Mode != TeamMode.Tag ||
                Player(playerNumber) is not { } next || next.TeamSide != side) return;

        var order = roots.Values.Where(fighter => fighter.TeamSide == side)
            .OrderBy(fighter => tagPositions.GetValueOrDefault(fighter.PlayerNumber, (fighter.PlayerNumber - side) / 2))
            .ToList();
        int index = order.IndexOf(next);
        if (index > 0)
        {
            int lastAlive = order.FindLastIndex(fighter => fighter.Alive);
            order.RemoveAt(index);
            order.Insert(0, next);
            if (index < lastAlive && lastAlive > 1)
            {
                var previous = order[1];
                order.RemoveAt(1);
                order.Insert(lastAlive, previous);
            }
        }

        // char.go changeTagLeader scans at most one team length. Revisit
        // the vacated rank after a KO: two eliminated reserves can rotate
        // past each other. A stable sort would change MemberNo next tick.
        int rank = 1;
        for (int inspected = 0; rank < order.Count && inspected < order.Count; inspected++)
        {
            var fighter = order[rank];
            if (fighter.Alive)
            {
                rank++;
                continue;
            }
            order.RemoveAt(rank);
            order.Add(fighter);
        }

        teams[side - 1] = Team(side) with { Leader = next.PlayerNumber };
        for (int i = 0; i < order.Count; i++)
            tagPositions[order[i].PlayerNumber] = i;
    }

    internal int NeutralPlayerCount => roots.Values.Count(fighter => fighter.TeamSide == 0);

    internal IEnumerable<FighterStateMachine> TeamMapRecipients(int side)
    {
        // TeamMapSet/Add select a slot group by the redirected actor's live side.
        // ModifyPlayer can change a root's side without changing its assigned slot.
        foreach (var (slot, member) in roots)
        {
            bool receives = side switch
            {
                0 => slot is >= 9 and <= 12,
                1 or 2 => slot is >= 1 and <= 8 && (slot & 1) == (side & 1),
                _ => false
            };
            if (receives) yield return member;
        }
    }

    internal IEnumerable<FighterStateMachine> HitAddOpponents(int side) =>
        roots.Values.Where(fighter => (fighter.PlayerNumber & 1) != (side & 1));

    internal FighterStateMachine? Player(int number) => roots.GetValueOrDefault(number);

    // The allocator reserves even a parked ID; script lookup only sees live characters.
    internal bool ContainsCharacterId(int id) => characters.ContainsKey(id);

    internal FighterStateMachine? PlayerById(int id) =>
        characters.GetValueOrDefault(id) is { DestroyRequested: false, ExecutionDisabled: false } fighter ? fighter : null;

    // Ikemen GO System.playerIndex indexes the live creation list, not IDs or action order.
    // NumPlayer excludes destroyed characters but, unlike PlayerIndex, includes disabled ones.
    internal FighterStateMachine? PlayerAtIndex(int index)
    {
        if (index < 0 || index >= creationOrder.Count) return null;
        foreach (var fighter in creationOrder)
            if (!fighter.DestroyRequested && !fighter.ExecutionDisabled && index-- == 0)
                return fighter;
        return null;
    }

    // Char.indexTrigger counts parked characters too, unlike the PlayerIndex redirection.
    internal int CreationIndex(FighterStateMachine subject)
    {
        int index = 0;
        foreach (var fighter in creationOrder)
        {
            if (fighter.DestroyRequested) continue;
            if (ReferenceEquals(fighter, subject)) return index;
            index++;
        }
        return -1;
    }

    internal int PlayerCount => creationOrder.Count(fighter => !fighter.DestroyRequested);

    internal void RegisterHelper(FighterStateMachine helper)
    {
        helpers.Add(helper);
        characters.Add(helper.ScriptId, helper);
        creationOrder.Add(helper);
        helper.Roster = this;
        InvalidateP2(helper);
        helper.ConfigureForeignCommandBanks(roots.Values);
    }

    internal void UnregisterHelper(FighterStateMachine helper)
    {
        if (helper.Parent is { } parent && proxyChildren.TryGetValue(parent.ScriptId, out var siblings))
        {
            siblings.Remove(helper);
            if (siblings.Count == 0) proxyChildren.Remove(parent.ScriptId);
        }
        proxyChildren.Remove(helper.ScriptId);
        helper.UnlinkHelper();
        helpers.Remove(helper);
        creationOrder.Remove(helper);
        characters.Remove(helper.ScriptId);
        InvalidateP2(helper);
    }

    internal IEnumerable<FighterStateMachine> Helpers(FighterStateMachine subject, int id, bool matchZeroId) =>
        helpers.Where(helper => helper.PlayerNumber == subject.PlayerNumber && !helper.DestroyRequested &&
            (id < 0 || !matchZeroId && id == 0 || helper.HelperId == id));

    // Char.getHelperChainIndex walks creation order until CharList.update
    // unlinks a helper. Unlike Helper(id) and PlayerID, the chain remains
    // observable in the rest of the tick that requested DestroySelf.
    internal FighterStateMachine? HelperInChain(FighterStateMachine subject, int index)
    {
        foreach (var candidate in creationOrder)
        {
            if (!candidate.IsHelper || candidate == subject || candidate.PlayerNumber != subject.PlayerNumber) continue;
            if (IsDescendant(candidate) && --index == 0) return candidate;
        }
        return null;

        bool IsDescendant(FighterStateMachine candidate)
        {
            if (!subject.IsHelper) return candidate.RootCharacter == subject;
            for (var ancestor = candidate.Parent; ancestor is not null; ancestor = ancestor.Parent)
                if (ancestor == subject) return true;
            return false;
        }
    }

    internal IEnumerable<FighterStateMachine> DirectHelpers(FighterStateMachine parent) =>
        helpers.Where(helper => ReferenceEquals(helper.Parent, parent));

    internal void RegisterCollisionProxy(FighterStateMachine helper)
    {
        if (!helper.IsCollisionProxy || helper.Parent is not { } parent) return;
        if (!proxyChildren.TryGetValue(parent.ScriptId, out var children))
            proxyChildren.Add(parent.ScriptId, children = []);
        children.Add(helper);
    }

    // Only consecutive proxy links contribute, in breadth-first creation order.
    internal List<FighterStateMachine>? ExpandCollisionProxies(FighterStateMachine owner)
    {
        if (!proxyChildren.ContainsKey(owner.ScriptId)) return null;
        List<FighterStateMachine> branch = [owner];
        for (int i = 0; i < branch.Count; i++)
        {
            if (!proxyChildren.TryGetValue(branch[i].ScriptId, out var children)) continue;
            foreach (var child in children)
                if (!child.DestroyRequested) branch.Add(child);
        }
        return branch;
    }

    internal FighterStateMachine? Partner(FighterStateMachine subject, int index)
    {
        // Partner indexes the original same-parity slots, skipping the caller's slot.
        int playerIndex = subject.PlayerNumber - 1;
        long memberIndex = Math.Max(index, 0);
        if (memberIndex >= playerIndex / 2) memberIndex++;
        long number = (playerIndex % 2) + memberIndex * 2 + 1;
        return number <= int.MaxValue && Player((int)number) is { TeamSide: > 0 } partner ? partner : null;
    }

    private static bool IsEnemy(FighterStateMachine subject, FighterStateMachine fighter) =>
        fighter.TeamSide != 0 && fighter.TeamSide != subject.TeamSide && !fighter.Standby &&
        !fighter.ExecutionDisabled && !fighter.DestroyRequested;

    internal IEnumerable<FighterStateMachine> Enemies(FighterStateMachine subject) =>
        roots.Values.Where(fighter => IsEnemy(subject, fighter));

    internal IEnumerable<FighterStateMachine> CharactersOnOtherTeams(FighterStateMachine subject) =>
        characters.Values.Where(fighter => fighter.TeamSide != subject.TeamSide);

    // EnemyNear includes KO roots. P2 also considers player-type helpers, and excludes OverKO characters.
    internal FighterStateMachine? EnemyNear(FighterStateMachine subject, int index) => index < 0 ? null :
        Enemies(subject).OrderBy(enemy => subject.EnemyDistance(enemy, forP2: false))
            .ThenBy(enemy => enemy.ScriptId).ElementAtOrDefault(index);

    internal int TagPosition(FighterStateMachine member) => tagPositions.GetValueOrDefault(member.PlayerNumber, member.MemberIndex);

    internal void RestoreTagOrder(MatchRoster previous)
    {
        for (int i = 0; i < teams.Length; i++)
            if (teams[i].Mode == TeamMode.Tag) teams[i] = previous.teams[i];
        foreach (var (slot, position) in previous.tagPositions) tagPositions.Add(slot, position);
    }

    internal FighterStateMachine PowerOwner(FighterStateMachine subject)
    {
        if (shareTeamPower && subject.TeamSide is 1 or 2 && Player(subject.TeamSide) is { } leader)
            return leader;
        return subject.RootCharacter;
    }

    internal void ShareLife(FighterStateMachine subject, int? life = null, int? redLife = null)
    {
        // Char.lifeSet/redLifeSet copy the one field to every loaded root on the
        // receiver's live side (including neutral), independently of team mode.
        if (!shareTeamLife || !subject.IsRootCharacter) return;
        foreach (var partner in roots.Values)
            if (partner != subject && partner.TeamSide == subject.TeamSide) partner.ReceiveSharedLife(life, redLife);
    }

    internal FighterStateMachine? NearestOpponent(FighterStateMachine subject, int index = 0)
    {
        if (index < 0) return null;
        if (!p2Candidates.TryGetValue(subject.ScriptId, out var ordered) || index >= ordered.Length)
        {
            ordered = characters.Values.Where(enemy => enemy.IsPlayerType && !enemy.OverKo && IsEnemy(subject, enemy))
                .OrderBy(enemy => subject.EnemyDistance(enemy, forP2: true))
                .ThenBy(enemy => enemy.ScriptId).Select(enemy => enemy.ScriptId).ToArray();
            p2Candidates[subject.ScriptId] = ordered;
        }
        return index < ordered.Length && characters.TryGetValue(ordered[index], out var opponent) ? opponent : null;
    }

    // Char.lifeSet records the opposing source slot for the current round's victory presentation.
    internal void RecordLastHitter(FighterStateMachine victim)
    {
        int sourceSlot = victim.HitSourcePlayerNumber;
        if (victim.TeamSide is not (1 or 2) || sourceSlot > 8) return;
        // Go compares the low bit of (one-based playerno - 1), including signed authored slots.
        int sourceSide = (sourceSlot & 1) == 1 ? 1 : 2;
        if (sourceSide != victim.TeamSide) lastHitter[sourceSide - 1] = sourceSlot;
    }

    internal int LastHitter(int side) => lastHitter[side - 1];

    // FightScreen.addComboHits tracks each attacking side independently of the victims.
    internal int ComboCount(int side) => side is 1 or 2 ? teamComboHits[side - 1] : 0;

    internal void AddComboHits(int side, int hits)
    {
        if (side is 1 or 2) teamComboHits[side - 1] = unchecked(teamComboHits[side - 1] + hits);
    }

    internal (ComboTally First, ComboTally Second) EndCharacterActions()
    {
        // FightScreen.step resets between character actions and new contacts.
        Span<ComboTally> samples = stackalloc ComboTally[2];
        samples.Clear();
        foreach (var fighter in roots.Values) AddVictim(fighter, samples);
        foreach (var fighter in helpers) AddVictim(fighter, samples);
        for (int side = 0; side < teamComboHits.Length; side++)
            if (samples[side].ReceivedHits == 0) teamComboHits[side] = 0;
        return (samples[0], samples[1]);

        static void AddVictim(FighterStateMachine fighter, Span<ComboTally> samples)
        {
            if (fighter.TeamSide is not (1 or 2) || fighter.ReceivedHits <= 0 || !fighter.Alive && fighter.OverKo) return;
            ref var sample = ref samples[2 - fighter.TeamSide];
            sample = sample.Add(fighter.ReceivedHits, fighter.ReceivedDamage, fighter.LifeMax);
        }
    }
}
