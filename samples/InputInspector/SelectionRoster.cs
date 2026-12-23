using System.Collections.Generic;
using System.Linq;
using Ikemen.Core;

/// <summary>The roster and one shared grid used by Arcade and local Versus.</summary>
internal sealed class SelectionRoster
{
    public SelectRoster Content { get; }
    public ScreenpackSelectLayout Layout { get; }
    public RosterGrid Grid { get; }
    public SelectRosterCharacter?[] Cells { get; }
    public SelectRosterCharacter[] RandomChoices { get; }
    public IReadOnlySet<int> GroupedSlots { get; }

    public RosterSlotSelection Slots { get; }

    public SelectionRoster(DesktopStartupPlan startup, ScreenpackSelectLayout? layout = null,
        SynchronizedVersusSelection? shared = null, int seed = 1)
    {
        Content = SelectRoster.Load(startup);
        Layout = layout ?? ScreenpackSelectLayout.Load(startup);
        GroupedSlots = Content.Characters.Where(choice => choice.Kind == SelectRosterEntryKind.Character && !choice.Excluded)
            .GroupBy(choice => choice.Slot).Where(group => group.Skip(1).Any()).Select(group => group.Key).ToHashSet();
        RandomChoices = Content.RandomCandidates.ToArray();
        var settings = Layout.Grid;
        Cells = new SelectRosterCharacter?[checked(settings.Rows * settings.Columns)];
        foreach (var choice in Content.Characters)
        {
            // A grouped slot shows the first available member until its command changes the visible member.
            if (choice.Slot >= 0 && choice.Slot < Cells.Length && (Cells[choice.Slot] is null || Cells[choice.Slot]!.Hidden > 1))
                Cells[choice.Slot] = choice;
        }
        var gridCells = Cells.Select((choice, index) => Layout.SkipsCell(new(index / settings.Columns, index % settings.Columns))
            ? new RosterCell(Skip: true) : choice?.Kind switch
        {
            SelectRosterEntryKind.Character => new RosterCell(index, Hidden: choice.Hidden),
            SelectRosterEntryKind.Random when RandomChoices.Length > 0 => new RosterCell(Random: true),
            SelectRosterEntryKind.Skip => new RosterCell(Skip: true),
            _ => new RosterCell()
        });
        Grid = new(settings, gridCells);
        Slots = new(Content.Characters, Grid, Cells, shared, seed);
        Slots.Reset();
    }
}
