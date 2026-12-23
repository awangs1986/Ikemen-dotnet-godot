using Ikemen.Core;
using static Ikemen.Core.RosterPaletteCommands;

internal static class CooperativeRandomChecks
{
    public static void Run()
    {
        var style = ScreenpackSelectLayout.Parse("""
            [Select Info]
            paletteselect = 3
            palmenu.random.switchtime = 2
            palmenu.random.applypal = 1
            """).Player1;
        var one = Character("one", 1);
        var two = Character("two", 2);
        var session = new SynchronizedVersusSelection();
        session.Reseed(1);
        var p1 = session.OpenPalette(1, one, style, [1, 2, 3], 1, button => button, player: 1);
        var p2 = session.OpenPalette(1, one, style, [1, 2, 3], 1, button => button, player: 2);
        if (session.RandomState != 1) throw new Exception("Opening co-op menus must not draw a palette.");
        foreach (var menu in new[] { p1, p2 })
            if (menu.Step(ChooseRandom) != RosterPaletteEffects.RandomCue)
                throw new Exception("Each player must see an independent first random preview.");
        if (p1.PreviewPalette != 1 || p2.PreviewPalette != 3 || session.RandomState != 282475249)
            throw new Exception($"Expected two draws from one shuffle, got {p1.PreviewPalette}:{p2.PreviewPalette}:{session.RandomState}.");
        foreach (var menu in new[] { p1, p2 })
        {
            menu.Step(None);
            menu.Step(Confirm);
            menu.Step(None);
            if (menu.Phase != RosterPalettePhase.Committed || menu.ConfirmedPalette != menu.PreviewPalette)
                throw new Exception("Co-op must commit each player's own preview.");
        }
        if (p1.ConfirmedPalette != 1 || p2.ConfirmedPalette != 3 || session.RandomState != 282475249)
            throw new Exception("Confirmation must not redraw the other player's preview or reset the seed.");
        Console.WriteLine($"PASS co-op shared character palette bag, per-player previews: {p1.ConfirmedPalette}:{p2.ConfirmedPalette}:{session.RandomState}");

        // Two cursors on the same side consume one two-character bag. Committing
        // P1 must not reset P2's countdown, nor affect a later synchronization.
        session.Reseed(1);
        SelectRosterCharacter[] candidates = [one, two];
        var first = session.AdvanceCharacterPreview(1, candidates, null, 2, player: 1);
        var second = session.AdvanceCharacterPreview(1, candidates, null, 2, player: 2);
        if (!first.Refreshed || !second.Refreshed || first.Fighter != one || second.Fighter != two ||
            session.RandomState != 16807)
            throw new Exception("Cooperative character cursors must draw independently from the side's single bag.");
        session.CompleteRandomCharacterPick(1, player: 1);
        session.Reseed(783);
        var held = session.AdvanceCharacterPreview(1, candidates, null, 2, player: 2);
        if (held.Refreshed || held.Fighter != two || session.RandomState != 783)
            throw new Exception("Completing the first cursor must preserve the second player's preview.");
        Console.WriteLine("PASS cooperative same-side character shuffle and independent cursor reset across synchronization");
    }

    private static SelectRosterCharacter Character(string name, int line) =>
        new(SelectRosterEntryKind.Character, name, name + ".def", name, line - 1, line, [], new Dictionary<string, string>());
}
