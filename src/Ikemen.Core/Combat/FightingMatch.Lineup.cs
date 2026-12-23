// Ikemen GO v1.0.0 system.go initPlayerID and char.go commandUpdate.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core.Combat;

public sealed partial class FightingMatch
{
    private Actor[] roots = [];
    private Actor[] rootRunOrder = [];
    private Actor[] stageActors = [];
    private CpuCommandInput?[] partnerCpus = [];

    private void SetRoots(bool firstRound = false)
    {
        var lineup = new List<Actor> { first, second };
        AddPartners(definition.FirstSide, first.State.ScriptId);
        AddPartners(definition.SecondSide, second.State.ScriptId);
        roots = lineup.OrderBy(actor => actor.Slot).ToArray();
        rootRunOrder = new Actor[roots.Length];
        if (definition.ActiveStageSlots.Count != 0)
        {
            int nextIdentifier = roots.Max(actor => actor.State.ScriptId);
            stageActors = definition.ActiveStageSlots.Select(slot =>
            {
                var previous = FindRoot(slot);
                var member = definition.GetActiveMember(slot);
                var actor = new Actor(member.Fighter, new(default, 1), Stage, slot, definition.FightWidth, random, camera, sounds,
                    definition.OpposingDirections, definition.FightVisuals, definition.ExplodLimit, definition.ProjectileLimit,
                    0, previous, teamSide: 0);
                actor.State.MemberIndex = slot - 9;
                actor.State.CharacterId = previous?.State.ScriptId ?? ++nextIdentifier;
                return actor;
            }).ToArray();
        }
        if (firstRound)
            partnerCpus = roots.Skip(2).Select(actor => CpuCommandInput.ForLevel(actor.State.AiLevel)).ToArray();

        void AddPartners(MatchDefinition.Side side, int leaderId)
        {
            if (!side.HasPartnerSlots) return;
            for (int index = 1; index < side.Team.Size; index++)
            {
                int slot = side.Team.Leader + index * 2;
                var previous = firstRound ? null : FindRoot(slot);
                var actor = CreateRoot(side, index, side[index].AiLevel, previous);
                actor.State.CharacterId = previous?.State.ScriptId ?? leaderId + index;
                lineup.Add(actor);
            }
        }
    }

    private Actor? FindRoot(int slot) => Array.Find(slot < 9 ? roots : stageActors, actor => actor.Slot == slot);

    private IEnumerable<Actor> AllRootActors() => stageActors.Length == 0 ? roots : roots.Concat(stageActors);

    private Actor OpposingLeader(Actor actor) => actor.State.TeamSide == 1 ? second : first;

    private void SortRoots()
    {
        roots.CopyTo(rootRunOrder, 0);
        Array.Sort(rootRunOrder, Actor.CompareRunOrder);
    }

    private void ValidatePartnerInputs(IReadOnlyList<PlayerSlotInput> partners)
    {
        int submitted = 0;
        foreach (var input in partners)
        {
            if (input.Slot is < 3 or > 8 || FindRoot(input.Slot) is null)
                throw new ArgumentException($"Player slot {input.Slot} is not a registered partner.", nameof(partners));
            int bit = 1 << input.Slot;
            if ((submitted & bit) != 0)
                throw new ArgumentException($"Player slot {input.Slot} has multiple input samples.", nameof(partners));
            submitted |= bit;
        }
    }

    private PlayerSlotInput[]? SamplePartners(TwoPlayerInputFrame primary, IReadOnlyList<PlayerSlotInput>? input,
        bool inputWait)
    {
        if (roots.Length == 2) return null;
        Span<PlayerSlotInput> physical = stackalloc PlayerSlotInput[9];
        physical.Clear();
        if (input is not null)
            foreach (var sample in input) physical[sample.Slot] = sample;

        var sampled = new PlayerSlotInput[partnerCpus.Length];
        for (int index = 0; index < sampled.Length; index++)
        {
            var actor = roots[index + 2];
            var sample = physical[actor.Slot];
            if (sample.Slot == 0 && actor.State.TeamMode == TeamMode.Tag)
                sample = actor.State.TeamSide == 1 ? new(actor.Slot, primary.Player1, primary.Analog1)
                    : new(actor.Slot, primary.Player2, primary.Analog2);
            else
                sample = sample with { Slot = actor.Slot };
            if (!actor.ExecutionDisabled && actor.State.SelectInputCpu(partnerCpus[index]) is { } cpu)
                sample = new(actor.Slot, cpu.Sample(actor.State, random, intro, RoundState, actor.CanUpdateCommands(inputWait)));
            actor.UpdateCommands(sample, RoundState, inputWait);
            sampled[index] = sample;
        }
        return sampled;
    }
}
