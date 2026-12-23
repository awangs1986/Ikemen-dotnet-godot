// Ikemen GO v1.0.0 main.lua f_addChar, start.lua f_slotSelected and f_selectReset.
// See ../THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Ikemen.Core.Combat;
using Ikemen.Core.Commands;

namespace Ikemen.Core;

public readonly record struct RosterSlotResult(bool Handled, bool Confirm, bool Changed, bool SwapCue);

/// <summary>Selection-wide active members, with a separate command history per controller.</summary>
public sealed class RosterSlotSelection
{
    private sealed record Binding(string Action, string Command, int[] Targets);
    private sealed record Group(SelectRosterCharacter[] Members, Binding[] Bindings);
    private readonly Dictionary<int, Group> groups = new();
    private readonly FighterCommandSet commands;
    private readonly RosterGrid grid;
    private readonly SelectRosterCharacter?[] cells;
    private readonly CombatRandom random;

    public RosterSlotSelection(IEnumerable<SelectRosterCharacter> roster, RosterGrid grid,
        SelectRosterCharacter?[] cells, SynchronizedVersusSelection? synchronized = null, int seed = 1)
    {
        this.grid = grid;
        this.cells = cells;
        random = synchronized?.SharedRandom ?? new CombatRandom(seed);
        foreach (var group in roster.Where(c => c.Kind == SelectRosterEntryKind.Character && !c.Excluded)
                     .GroupBy(c => c.Slot))
        {
            int index = group.Key;
            if (index >= cells.Length || cells[index]?.Kind != SelectRosterEntryKind.Character) continue;
            grid.RevealMember(index, cells[index]!);
            var members = group.ToArray();
            var bindings = new List<Binding>();
            foreach (string action in new[] { "select", "next", "previous" })
            {
                var byCommand = Enumerable.Range(0, members.Length)
                    .GroupBy(i => members[i].Parameters.GetValueOrDefault(action));
                foreach (var candidates in byCommand)
                    if (!string.IsNullOrWhiteSpace(candidates.Key))
                        bindings.Add(new(action, candidates.Key, candidates.ToArray()));
            }
            if (bindings.Count > 0) groups.Add(index, new(members, bindings.ToArray()));
        }
        commands = FighterCommandSet.ForRoster(groups.Values.SelectMany(g => g.Bindings).Select(b => b.Command));
    }

    public Controller CreateController() => new(this, groups.Count == 0 ? null : commands.CreatePlayer());

    public void Reset()
    {
        foreach (var (index, group) in groups)
            SetMember(index, group.Members[0]);
    }

    private void SetMember(int index, SelectRosterCharacter member)
    {
        cells[index] = member;
        grid.RevealMember(index, member);
    }

    public sealed class Controller
    {
        private readonly RosterSlotSelection owner;
        private FighterCommandBuffer? buffer;

        internal Controller(RosterSlotSelection owner, FighterCommandBuffer? buffer)
        {
            this.owner = owner;
            this.buffer = buffer;
        }

        public void Reset()
        {
            if (buffer is not null) buffer = owner.commands.CreatePlayer();
        }

        // Feed all samples, including releases while the palette is active.
        public RosterSlotResult Step(InputBits held, RosterPosition position, bool allowChange = true)
        {
            if (buffer is null) return default;
            buffer.Step(held, 1);
            var cell = owner.grid[position];
            if (cell.Skip || cell.CharacterId is not int index || !owner.groups.TryGetValue(index, out var group))
                return default;
            foreach (var binding in group.Bindings)
            {
                if (!buffer.IsActive(binding.Command)) continue;
                if (!allowChange) return new(true, false, false, false);
                int active = Array.FindIndex(group.Members, c => ReferenceEquals(c, owner.cells[index]));
                bool select = binding.Action == "select";
                // Lua consumes a random draw even for one explicit select target.
                int target = select ? binding.Targets[owner.random.Range(0, binding.Targets.Length - 1)]
                    : FindVisible(group, binding, active);
                if (target < 0) return new(true, false, false, false);
                var member = group.Members[target];
                owner.SetMember(index, member);
                return new(true, select && member.Hidden != 2, active != target, !select);
            }
            return default;
        }

        private static int FindVisible(Group group, Binding binding, int active)
        {
            // The original indexes the list for this command by the active slot
            // ordinal, not by the member's index in a filtered list of visible rows.
            int direction = binding.Action == "next" ? 1 : -1;
            int count = binding.Targets.Length;
            for (int n = 1; n < group.Members.Length; n++)
            {
                int i = (active + direction * n + group.Members.Length) % group.Members.Length;
                if (i < count && group.Members[binding.Targets[i]].Hidden < 2)
                    return binding.Targets[i];
            }
            return -1;
        }
    }
}
