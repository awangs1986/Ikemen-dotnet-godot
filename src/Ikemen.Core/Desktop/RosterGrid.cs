// Ikemen GO v1.0.0 start.lua: f_cellMovement, f_searchEmptyBoxes and select-grid setup.
// See THIRD-PARTY-NOTICES.txt for the upstream copyright and MIT license.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Ikemen.Core;

public readonly record struct RosterPosition(int Row, int Column);

public sealed record RosterCell(int? CharacterId = null, bool Skip = false, int Hidden = 0, bool Random = false)
{
    // CharacterId addresses the visible grid cell. The roster row is the
    // selection identity (char_ref), which may change without moving the cell.
    internal int? MemberReference { get; init; }
    public bool IsEmpty => CharacterId is null && !Random;
    public bool IsRandom => Random || Hidden == 3;
}

public sealed record RosterGridSettings(int Rows, int Columns)
{
    public bool Wrapping { get; init; }
    public bool ShowEmptyBoxes { get; init; }
    public bool MoveOverEmptyBoxes { get; init; }
    public bool SearchEmptyBoxesUp { get; init; }
    public bool SearchEmptyBoxesDown { get; init; }
    public RosterPosition Player1Start { get; init; }
    public RosterPosition Player2Start { get; init; } = new(0, 4);

    public static RosterGridSettings Parse(string motifDefinition, string? defaultDefinition = null)
        => Load(DesktopConfiguration.Parse(motifDefinition, firstWins: true),
            defaultDefinition is null ? null : DesktopConfiguration.Parse(defaultDefinition, firstWins: true));

    public static RosterGridSettings Load(DesktopConfiguration motif, DesktopConfiguration? defaults = null)
    {
        ArgumentNullException.ThrowIfNull(motif);
        const string section = "Select Info";
        return Load(key => motif.GetValue(section, key), key => defaults?.GetValue(section, key));
    }

    internal static RosterGridSettings Load(Func<string, string?> motif, Func<string, string?> defaults)
    {
        int rows = Integer("rows", 2), columns = Integer("columns", 5);
        return new RosterGridSettings(rows, columns)
        {
            Wrapping = Flag("wrapping"),
            ShowEmptyBoxes = Flag("showemptyboxes"),
            MoveOverEmptyBoxes = Flag("moveoveremptyboxes"),
            SearchEmptyBoxesUp = Flag("searchemptyboxesup"),
            SearchEmptyBoxesDown = Flag("searchemptyboxesdown"),
            Player1Start = FindStart("p1.cursor.startcell", new(0, 0)),
            Player2Start = FindStart("p2.cursor.startcell", new(0, 4)),
        };

        int Integer(string key, int fallback)
            => ReadInteger(motif(key)) ?? ReadInteger(defaults(key)) ?? fallback;

        bool Flag(string key) => (ReadFlag(motif(key)) ?? ReadFlag(defaults(key))) == true;

        RosterPosition FindStart(string key, RosterPosition fallback)
        {
            var start = ReadPosition(defaults(key), fallback);
            return NormalizeStart(ReadPosition(motif(key), start), rows, columns);
        }
    }

    internal static RosterPosition NormalizeStart(RosterPosition position, int rows, int columns) =>
        new((uint)position.Row < (uint)rows ? position.Row : 0,
            (uint)position.Column < (uint)columns ? position.Column : 0);

    private static RosterPosition ReadPosition(string? value, RosterPosition fallback)
    {
        var parts = value?.Split(',');
        if (parts is not { Length: > 0 }) return fallback;
        return new(ReadInteger(parts[0]) ?? fallback.Row,
            parts.Length > 1 ? ReadInteger(parts[1]) ?? fallback.Column : fallback.Column);
    }

    private static int? ReadInteger(string? value) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result) ? result : null;

    private static bool? ReadFlag(string? value) => value?.ToLowerInvariant() switch
    {
        "1" or "true" or "t" => true,
        "0" or "false" or "f" => false,
        _ => null
    };
}

/// <summary>A read-only, row-major view of character select slots. Each selection has its own cursor.</summary>
public sealed class RosterGrid
{
    private readonly RosterCell[] cells;

    public RosterGridSettings Settings { get; }

    public RosterGrid(RosterGridSettings settings, IEnumerable<RosterCell> cells)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(cells);
        if (settings.Rows <= 0 || settings.Columns <= 0)
            throw new ArgumentOutOfRangeException(nameof(settings), "Roster rows and columns must be positive.");
        Settings = settings;
        this.cells = new RosterCell[checked(settings.Rows * settings.Columns)];
        Array.Fill(this.cells, new RosterCell());
        int index = 0;
        foreach (var cell in cells.Take(this.cells.Length))
            this.cells[index++] = cell;
    }

    public bool Contains(RosterPosition position) =>
        (uint)position.Row < (uint)Settings.Rows && (uint)position.Column < (uint)Settings.Columns;

    public RosterCell this[RosterPosition position] => Contains(position)
        ? cells[position.Row * Settings.Columns + position.Column]
        : throw new ArgumentOutOfRangeException(nameof(position));

    internal void RevealMember(int slot, SelectRosterCharacter member)
    {
        cells[slot] = cells[slot] with { Hidden = member.Hidden, MemberReference = member.SourceLine };
    }

    public bool ShowsCellBackground(RosterPosition position)
    {
        var cell = this[position];
        return Settings.ShowEmptyBoxes || (!cell.IsEmpty && cell.Hidden is 0 or 3);
    }

    public RosterCursor CreateCursor(RosterPosition start, bool allowDuplicates = true,
        IReadOnlySet<int>? reservedCharacters = null, RosterPosition? remembered = null)
        => new(this, start, allowDuplicates, reservedCharacters, remembered);
}

[Flags]
public enum RosterDirections { None = 0, Up = 1, Down = 2, Left = 4, Right = 8 }

/// <summary>State for one cursor. The host supplies recognized commands for the current UI tick.</summary>
public sealed class RosterCursor
{
    private readonly RosterGrid grid;
    private readonly bool allowDuplicates;
    private readonly IReadOnlySet<int>? reservedCharacters;

    public RosterPosition Position { get; private set; }
    public RosterPosition? RememberedPosition { get; private set; }
    public RosterCell Cell => grid[Position];
    public bool CanConfirm => CanConfirmSelection(false);

    // start.f_slotSelected returns a direct "select" target before testing
    // reservations. Both routes still apply the common hidden/preload checks.
    public bool CanConfirmSelection(bool directSlot) => !Cell.IsEmpty && !Cell.Skip && Cell.Hidden != 2
        && (directSlot || allowDuplicates || Cell.Random || !IsReserved(Cell));

    internal RosterCursor(RosterGrid grid, RosterPosition start, bool allowDuplicates,
        IReadOnlySet<int>? reservedCharacters, RosterPosition? remembered)
    {
        this.grid = grid;
        this.allowDuplicates = allowDuplicates;
        this.reservedCharacters = reservedCharacters;
        Position = RosterGridSettings.NormalizeStart(start, grid.Settings.Rows, grid.Settings.Columns);
        if (remembered is { } saved && grid.Contains(saved) && (allowDuplicates || !IsReserved(grid[saved])))
            Position = saved;
    }

    public bool CanFocus(RosterPosition position)
    {
        if (!grid.Contains(position)) return false;
        var cell = grid[position];
        return (grid.Settings.MoveOverEmptyBoxes || !cell.IsEmpty) && !cell.Skip && cell.Hidden != 2
            && (allowDuplicates || cell.Random || !IsReserved(cell));
    }

    public bool TryFocus(RosterPosition position)
    {
        if (!CanFocus(position)) return false;
        Position = position;
        return true;
    }

    public bool TryConfirm(out RosterCell selection, bool directSlot = false)
    {
        selection = Cell;
        if (!CanConfirmSelection(directSlot)) return false;
        RememberedPosition = Position;
        return true;
    }

    /// <summary>Performs at most one direction command, in the original up/down/left/right query order.</summary>
    public bool Step(RosterDirections directions)
    {
        var before = Position;
        if ((directions & RosterDirections.Up) != 0)
            Position = MoveByRow(-1, grid.Settings.SearchEmptyBoxesUp);
        else if ((directions & RosterDirections.Down) != 0)
            Position = MoveByRow(1, grid.Settings.SearchEmptyBoxesDown);
        else if ((directions & RosterDirections.Left) != 0)
            Position = MoveByColumn(-1);
        else if ((directions & RosterDirections.Right) != 0)
            Position = MoveByColumn(1);
        return before != Position;
    }

    /// <summary>After a nonfinal pick, search from its reserved cell in the original select order.</summary>
    public bool AdvancePastPickedCell()
    {
        if (allowDuplicates || Cell.IsRandom || !IsReserved(Cell)) return false;
        var original = Position;
        // The original passes an explicit F/B/D/U direction after a pick. Unlike
        // manual movement it skips blank cells and always wraps on the vertical axis.
        int firstVertical = original.Row + 1 == grid.Settings.Rows ? -1 : 1;
        foreach (int horizontal in new[] { 1, -1 })
        {
            var (found, column) = FindForcedInRow(original.Row, original.Column, horizontal);
            if (!found) continue;
            Position = new(original.Row, column);
            return true;
        }

        foreach (int vertical in new[] { firstVertical, -firstVertical })
        {
            int row = original.Row;
            int column = original.Column;
            for (int count = 0; count < grid.Settings.Rows; count++)
            {
                row = (row + vertical + grid.Settings.Rows) % grid.Settings.Rows;
                var (found, nextColumn) = FindForcedInRow(row, column, vertical);
                column = nextColumn;
                if (!found) continue;
                Position = new(row, column);
                return true;
            }
        }
        return false;
    }

    private (bool Found, int Column) FindForcedInRow(int row, int afterColumn, int direction)
    {
        for (int column = afterColumn + direction; (uint)column < (uint)grid.Settings.Columns; column += direction)
        {
            var position = new RosterPosition(row, column);
            if (!grid[position].IsEmpty && CanFocus(position)) return (true, column);
        }
        return (false, direction > 0 ? 0 : grid.Settings.Columns - 1);
    }

    private RosterPosition MoveByRow(int step, bool search)
    {
        int row = Position.Row, column = Position.Column;
        for (int count = 0; count < grid.Settings.Rows; count++)
        {
            row = NextCoordinate(row, step, grid.Settings.Rows, Position.Row);
            if (CanFocus(new(row, column))) break;
            if (!search) continue;
            // Manual vertical searches always look right. When that row has no valid
            // slot, the next row starts from column zero, as in f_searchEmptyBoxes.
            var (found, nextColumn) = FindInRow(row, column);
            column = nextColumn;
            if (found) break;
        }
        return new(row, column);
    }

    private RosterPosition MoveByColumn(int step)
    {
        int row = Position.Row, column = Position.Column;
        for (int count = 0; count < grid.Settings.Columns; count++)
        {
            column = NextCoordinate(column, step, grid.Settings.Columns, Position.Column);
            if (CanFocus(new(row, column))) break;
        }
        return new(row, column);
    }

    private int NextCoordinate(int coordinate, int step, int size, int start)
    {
        int candidate = coordinate + step;
        if ((uint)candidate < (uint)size) return candidate;
        return grid.Settings.Wrapping ? (candidate < 0 ? size - 1 : 0) : start;
    }

    private (bool Found, int Column) FindInRow(int row, int afterColumn)
    {
        for (int column = afterColumn + 1; column < grid.Settings.Columns; column++)
        {
            var cell = grid[new(row, column)];
            if (!cell.IsEmpty && !cell.Skip && cell.Hidden != 2 && (cell.Random || !IsReserved(cell)))
                return (true, column);
        }
        return (false, 0);
    }

    private bool IsReserved(RosterCell cell) =>
        (cell.MemberReference ?? cell.CharacterId) is int id && reservedCharacters?.Contains(id) == true;
}
