using System.Security.Cryptography;
using System.Text.Json;
using Ikemen.Core;

internal static class RosterNavigationChecks
{
    public static void Run()
    {
        using var fixture = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "roster-navigation.json")));
        var data = fixture.RootElement;
        int rows = data.GetProperty("rows").GetInt32(), columns = data.GetProperty("columns").GetInt32();
        var cells = data.GetProperty("cells").Deserialize<RosterCell[]>(
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var reserved = data.GetProperty("reserved").Deserialize<HashSet<int>>()!;

        using var original = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "upstream-roster-navigation.json")));
        var groups = original.RootElement.GetProperty("groups");
        if (groups.GetArrayLength() != 32)
            throw new Exception("The original matrix must capture all 32 settings.");

        for (int options = 0; options < 32; options++)
        {
            string switches = Flags(options);
            string opposite = Flags(options ^ 15);
            string size = $"[Select Info]\nrows = {rows}\ncolumns = {columns}\n";
            var settings = RosterGridSettings.Parse(size + switches, size + opposite);
            var inherited = RosterGridSettings.Parse(size, size + switches);
            if (settings != inherited)
                throw new Exception($"Explicit and inherited Select Info settings differ for flags {options}.");
            var grid = new RosterGrid(settings, cells);
            var group = new byte[rows * columns * 16];
            int index = 0;
            for (int row = 0; row < rows; row++)
            for (int column = 0; column < columns; column++)
            for (int directions = 0; directions < 16; directions++)
            {
                var cursor = grid.CreateCursor(new(row, column), (options & 16) != 0, reserved);
                bool moved = cursor.Step((RosterDirections)directions);
                group[index++] = checked((byte)((cursor.Position.Row * columns + cursor.Position.Column) * 2 + (moved ? 1 : 0)));
            }
            string actual = Convert.ToHexString(SHA256.HashData(group)).ToLowerInvariant();
            if (actual != groups[options].GetString())
                throw new Exception($"Cursor movement differs from the original engine for settings mask {options}: {actual}");
        }
        CheckSettingsAndSelection(cells, reserved);
        CheckForcedAdvance();
        Console.WriteLine($"PASS roster cursor agrees with original movement and sound flags in {32 * rows * columns * 16:N0} synthetic grid cases");
    }

    private static string Flags(int options) =>
        $"wrapping = {(options & 1) != 0}\n" +
        $"moveoveremptyboxes = {(options & 2) != 0}\n" +
        $"searchemptyboxesup = {(options & 4) != 0}\n" +
        $"searchemptyboxesdown = {(options & 8) != 0}\n";

    private static void CheckForcedAdvance()
    {
        var settings = new RosterGridSettings(2, 3);
        var selected = new RosterCell(CharacterId: 1);
        var alternate = new RosterCell(CharacterId: 2);
        var blank = new RosterCell();
        var reserved = new HashSet<int> { 1 };

        // With all manual navigation search flags off, the forced post-pick search
        // still scans left on the adjacent row when its right scan finds nothing.
        var left = new RosterGrid(settings, [blank, selected, blank, alternate, blank, blank]);
        var cursor = left.CreateCursor(new(0, 1), allowDuplicates: false, reserved);
        if (!cursor.AdvancePastPickedCell() || cursor.Position != new RosterPosition(1, 0))
            throw new Exception("Forced post-pick navigation must find the alternate left of the adjacent cell.");
        var duplicate = left.CreateCursor(new(0, 1), allowDuplicates: true, reserved);
        if (duplicate.AdvancePastPickedCell() || duplicate.Position != new RosterPosition(0, 1))
            throw new Exception("Allowing duplicates must keep the cursor on the picked cell.");

        var right = new RosterGrid(settings, [blank, blank, alternate, blank, selected, blank]);
        cursor = right.CreateCursor(new(1, 1), allowDuplicates: false, reserved);
        if (!cursor.AdvancePastPickedCell() || cursor.Position != new RosterPosition(0, 2))
            throw new Exception("Forced vertical navigation must wrap independently of manual wrapping.");
        var none = new RosterGrid(settings, [blank, selected, blank, blank, blank, blank]);
        cursor = none.CreateCursor(new(0, 1), allowDuplicates: false, reserved);
        if (cursor.AdvancePastPickedCell() || cursor.Position != new RosterPosition(0, 1))
            throw new Exception("Without a legal second pick, retain the original cell.");
    }

    private static void CheckSettingsAndSelection(RosterCell[] cells, HashSet<int> reserved)
    {
        const string defaults = """
            [Select Info]
            rows = 3
            columns = 4
            wrapping = 1
            showemptyboxes = true
            searchemptyboxesdown = 1
            p2.cursor.startcell = 1, 3
            """;
        const string motif = """
            [Select Info]
            rows = 4
            columns = 5
            wrapping = 0
            moveoveremptyboxes = 1
            p1.cursor.startcell = 2, 4
            p2.cursor.startcell = 6, 2
            """;
        var settings = RosterGridSettings.Parse(motif, defaults);
        if (settings.Rows != 4 || settings.Columns != 5 || settings.Player1Start != new RosterPosition(2, 4)
            || settings.Player2Start != new RosterPosition(0, 2) || settings.Wrapping || !settings.MoveOverEmptyBoxes
            || !settings.ShowEmptyBoxes || !settings.SearchEmptyBoxesDown)
            throw new Exception("Screenpack roster overrides, inherited values or start cell coordinates differ.");

        var grid = new RosterGrid(settings, cells);
        var cursor = grid.CreateCursor(settings.Player1Start, allowDuplicates: false, reserved);
        var other = grid.CreateCursor(settings.Player2Start, remembered: new(1, 1));
        if (cursor.Position != settings.Player1Start || !cursor.Cell.IsEmpty || cursor.TryConfirm(out _)
            || other.Position != new RosterPosition(1, 1))
            throw new Exception("Initial cells, blank selection and remembered position must stay independent.");
        if (cursor.TryFocus(new(0, 2)) || cursor.TryFocus(new(0, 3)) || cursor.TryFocus(new(2, 0))
            || cursor.TryFocus(new(-1, 1)) || !cursor.TryFocus(new(0, 1)) || cursor.CanConfirm)
            throw new Exception("Pointer focus must skip hidden, skipped and reserved cells and respect blank traversal.");
        if (!cursor.TryFocus(new(0, 0)) || !cursor.TryConfirm(out var chosen) || chosen.CharacterId != 0
            || cursor.RememberedPosition != new RosterPosition(0, 0) || other.Position != new RosterPosition(1, 1))
            throw new Exception("Confirmation must retain the character identifier and remembered grid cell.");
        if (grid.CreateCursor(settings.Player1Start, allowDuplicates: false, reserved, remembered: new(2, 0)).Position
            != settings.Player1Start)
            throw new Exception("A saved cell on a reserved fighter must fall back to the cursor's initial position.");
        if (!cursor.TryFocus(new(1, 4)) || !cursor.TryConfirm(out var random) || random.IsEmpty || !random.IsRandom)
            throw new Exception("A random cell must remain selectable for game-owned random resolution.");
        if (!grid.ShowsCellBackground(new(1, 0))
            || new RosterGrid(settings with { ShowEmptyBoxes = false }, cells).ShowsCellBackground(new(1, 1)))
            throw new Exception("Background visibility must depend on the display option and the cell's hidden state.");
    }
}
