using Ikemen.Core;

internal static class RosterSlotChecks
{
    public static void Run()
    {
        var first = Character("one", 0, 1, new() { ["next"] = "x", ["previous"] = "y" });
        var hidden = Character("locked", 0, 2, new() { ["next"] = "x", ["previous"] = "y", ["hidden"] = "2" });
        var third = Character("three", 0, 3, new() { ["next"] = "x", ["previous"] = "y", ["select"] = "z" });
        var plain = Character("plain", 1, 4, new());
        var grid = new RosterGrid(new(1, 2), [new(0), new(1)]);
        var shared = new SynchronizedVersusSelection();
        SelectRosterCharacter?[] cells = [first, plain];
        var slots = new RosterSlotSelection([first, hidden, third, plain], grid, cells, shared);
        var p1 = slots.CreateController();
        var p2 = slots.CreateController();
        var home = new RosterPosition(0, 0);
        p1.Step(InputBits.None, home, false);
        p2.Step(InputBits.None, home, false);
        var swap = new RosterSlotResult(true, false, true, true);
        Expect(p1.Step(InputBits.X, home) == swap && cells[0] == third, "next skips hidden=2");
        Expect(!p1.Step(InputBits.X, home).Handled && cells[0] == third, "held x is not a second press");
        p1.Step(InputBits.None, home);
        Expect(p1.Step(InputBits.X, home) == swap && cells[0] == first, "next wraps");
        p1.Step(InputBits.None, home);
        Expect(p1.Step(InputBits.Y, home) == swap && cells[0] == third, "previous wraps");
        Expect(p2.Step(InputBits.Y, home) == swap && cells[0] == first, "second input history, same shared cell");
        p1.Step(InputBits.None, home);
        Expect(shared.RandomState == 1, "no random draw for navigation");
        var selected = p1.Step(InputBits.Z | InputBits.X, home);
        Expect(selected == new RosterSlotResult(true, true, true, false) && cells[0] == third
            && shared.RandomState == 16807, "select beats next and draws even for one target");
        p1.Step(InputBits.None, home);
        Expect(!p1.Step(InputBits.X, new(0, 1)).Handled && cells[1] == plain, "unrelated cell keeps palette button");
        slots.Reset();
        p1.Reset();
        Expect(cells[0] == first && !p1.Step(InputBits.A, home).Handled, "reset and ordinary confirmation");

        var reserved = new HashSet<int> { first.SourceLine };
        var cursor = grid.CreateCursor(home, allowDuplicates: false, reservedCharacters: reserved);
        Expect(!cursor.CanConfirm && cursor.CanFocus(new(0, 1)), "reserved member does not block an unrelated cell");
        Expect(p1.Step(InputBits.X, home) == swap && cursor.CanConfirm && cursor.TryConfirm(out var live)
            && live.CharacterId == 0, "the next member has an independent reference in the same cell");
        p1.Step(InputBits.None, home);
        Expect(p1.Step(InputBits.X, home) == swap && !cursor.TryConfirm(out _), "returning to a reserved member");
        reserved.Add(third.SourceLine);
        p1.Step(InputBits.None, home);
        var direct = p1.Step(InputBits.Z, home);
        Expect(direct.Confirm && !cursor.CanConfirm && cursor.TryConfirm(out _, direct.Confirm),
            "authored select bypasses the ordinary duplicate guard");
        reserved.Remove(third.SourceLine);
        var preview = new RosterCharacterPreview(1);
        Expect(preview.Advance([first, third], reserved, 0) && preview.Fighter == third,
            "random refill excludes only the selected row");
        slots.Reset();

        var other = Character("other", 0, 5, new() { ["next"] = "x", ["select"] = "a+b", ["hidden"] = "1" });
        var blocked = new RosterSlotSelection([first, hidden], grid, cells, shared).CreateController();
        blocked.Step(InputBits.None, home);
        Expect(blocked.Step(InputBits.X, home) == new RosterSlotResult(true, false, false, false)
            && cells[0] == first, "a failed switch still consumes its command without a swap cue");
        var chord = new RosterSlotSelection([first, other], grid, cells, shared).CreateController();
        chord.Step(InputBits.None, home);
        Expect(!chord.Step(InputBits.A, home).Handled, "partial chord");
        chord.Step(InputBits.None, home);
        Expect(chord.Step(InputBits.A | InputBits.B, home).Confirm && cells[0] == other
            && !grid.ShowsCellBackground(home) && grid.CreateCursor(home).CanConfirm, "CMD chord selects hidden=1");
        Console.WriteLine("PASS grouped roster slot commands, priorities, hidden members, input histories and RNG");
    }

    private static SelectRosterCharacter Character(string name, int slot, int line, Dictionary<string, string> parameters)
        => new(SelectRosterEntryKind.Character, name, name + ".def", name, slot, line, [], parameters);

    private static void Expect(bool condition, string detail)
    {
        if (!condition) throw new Exception("Roster slot command mismatch: " + detail);
    }
}
