using Ikemen.Core;
using static Ikemen.Core.RosterPaletteCommands;
using static Ikemen.Core.RosterPalettePhase;

internal static class RosterPaletteChecks
{
    public static void Run()
    {
        Equal(0, RosterPaletteSelection.ButtonNumber(InputBits.None, false), "Neutral input has no button");
        Equal(0, RosterPaletteSelection.ButtonNumber(InputBits.S, true), "Start alone has no palette button");
        Equal(9, RosterPaletteSelection.ButtonNumber(InputBits.C | InputBits.Z, true), "Start held and command priority");
        Equal(2, RosterPaletteSelection.ButtonNumber(InputBits.B | InputBits.X, false), "The first configured action wins");

        var immediate = Begin(0, pressed: 2);
        Equal(7, immediate.InitialPalette, "Mode zero validates the mapped button against sparse slots");
        Equal(CharacterSelected, immediate.Phase, "Initial button locks the character");
        Equal(RosterPaletteEffects.None, immediate.Step(Cancel | Next), "Mode zero passes through without opening a preview");
        Equal(Confirmed, immediate.Phase, "Immediate selection synchronizes with the original confirmation tick");
        Equal(7, immediate.ConfirmedPalette!.Value, "Pending immediate result");
        immediate.Step(None);
        Equal(Committed, immediate.Phase, "The next UI tick commits the immediate result");
        Equal(7, immediate.PreviewPalette, "Committed portrait receives the final slot");

        Equal(2, Begin(1, pressed: 7).InitialPalette, "Mode one validates requested slot one");
        Equal(4, Begin(2, pressed: 3).InitialPalette, "Mode two uses the unmodified button number");
        Equal(7, Begin(3, pressed: 2).InitialPalette, "Mode three uses the character key map");
        Equal(2, Begin(3, pressed: 12).InitialPalette, "An absent request above the last slot wraps");
        Equal(4, Begin(3, pressed: 0).InitialPalette, "A neutral confirmation uses mapped button one");
        Console.WriteLine("PASS character palette command priority, initial modes, sparse validation and immediate commit timing");

        var menu = Begin(3, pressed: 3);
        Equal(RosterPaletteEffects.None, menu.Step(None), "A neutral frame opens the palette menu without moving");
        Equal(Preview, menu.Phase, "Menu becomes active on the first tick after the character choice");
        Equal(4, menu.DisplayedPalette!.Value, "Palette number displays the slot value");
        Equal(4, menu.PreviewPalette, "Initial preview");
        Equal(RosterPaletteEffects.MoveCue, menu.Step(Next | Previous | Cancel), "Next outranks Previous and Cancel");
        Equal(7, menu.DisplayedPalette!.Value, "Next switches to the next available slot");
        Equal(RosterPaletteEffects.MoveCue | RosterPaletteEffects.RandomCue, menu.Step(Next), "Random follows the last slot");
        Equal(true, menu.IsRandom, "Random position is part of the cycle");
        Equal<int?>(null, menu.DisplayedPalette, "Random has a separate text label");
        menu.Step(Next);
        Equal(2, menu.PreviewPalette, "Forward wraps from Random to the smallest numbered slot");
        menu.Step(Previous);
        Equal(true, menu.IsRandom, "Backward wraps from the smallest slot to Random");
        menu.Step(Previous);
        Equal(7, menu.PreviewPalette, "Backward goes from Random to the highest slot");
        Equal(RosterPaletteEffects.CharacterCue | RosterPaletteEffects.ConfirmCue,
            menu.Step(Confirm | Next | Cancel), "Confirm outranks movement and cancel");
        Equal(Confirmed, menu.Phase, "Confirm defers commit one tick");
        Equal(7, menu.ConfirmedPalette!.Value, "Confirm locks the previewed slot");
        menu.Step(Previous);
        Equal(Committed, menu.Phase, "The commit tick consumes no further navigation");
        Equal(7, menu.ConfirmedPalette!.Value, "The result stays fixed after confirmation");
        Console.WriteLine("PASS palette preview wraps through Random with original command priority and commit delay");

        var cancelled = new RosterPaletteSelection(3, [2, 4, 7], 3, Map, _ => 0,
            applyInitialPalette: false, originalPortraitPalette: 5);
        Equal(5, cancelled.PreviewPalette, "Theme can suppress applying the starting palette to the portrait");
        cancelled.Step(None);
        cancelled.Step(Next);
        Equal(7, cancelled.PreviewPalette, "Palette movement applies the chosen slot");
        Equal(RosterPaletteEffects.CancelCue, cancelled.Step(Cancel), "Cancel has its own cue");
        Equal(Cancelled, cancelled.Phase, "Cancel returns control to the selection host");
        Equal(5, cancelled.PreviewPalette, "Cancel restores the roster portrait without its preview palette");
        Equal(7, cancelled.DisplayedPalette!.Value, "The cancel frame still draws the last palette number");
        Equal<int?>(null, cancelled.ConfirmedPalette, "Cancel does not return a character result");
        Equal(RosterPaletteEffects.None, cancelled.Step(Confirm), "A cancelled request no longer consumes commands");

        var cancelRandom = Begin(3, pressed: 3);
        cancelRandom.Step(ChooseRandom);
        Equal(RosterPaletteEffects.CancelCue, cancelRandom.Step(Cancel), "Cancelling Random does not draw another palette");
        Equal(true, cancelRandom.IsRandom, "The cancel frame still draws its Random label");

        var sole = new RosterPaletteSelection(3, [0, 7, 7], 2, Map, _ => 0);
        Equal(RosterPaletteEffects.CharacterCue, sole.Step(None), "A single valid palette auto-confirms without the menu done cue");
        Equal(Confirmed, sole.Phase, "Auto-confirm on first preview tick");
        Equal(7, sole.ConfirmedPalette!.Value, "The only valid palette is used");
        var empty = new RosterPaletteSelection(2, [], 0, Map, _ => 0);
        empty.Step(None);
        Equal(1, empty.ConfirmedPalette!.Value, "Absent usable palette metadata falls back to slot one");
        var timeout = Begin(3, pressed: 3);
        Equal(RosterPaletteEffects.CharacterCue | RosterPaletteEffects.ConfirmCue, timeout.Step(TimerExpired | Cancel),
            "The select timer accepts a multi-palette selection before Cancel");
        Equal(4, timeout.ConfirmedPalette!.Value, "Timeout uses the current slot");
        Console.WriteLine("PASS neutral, cancelled, single-slot, empty and timer-driven palette transitions");

        var random = new RosterPaletteSelection(3, [2, 4, 7], 3, Map, _ => 0, randomSwitchTime: 1);
        Equal(RosterPaletteEffects.RandomCue, random.Step(ChooseRandom), "Random hotkey draws a preview immediately");
        int first = random.PreviewPalette;
        Equal(RosterPaletteEffects.None, random.Step(None), "The next random tick decrements the countdown");
        Equal(first, random.PreviewPalette, "The current preview stays until the countdown runs out");
        Equal(RosterPaletteEffects.RandomCue, random.Step(None), "The following tick draws the next preview");
        int second = random.PreviewPalette;
        random.Step(None);
        random.Step(None);
        int third = random.PreviewPalette;
        Equal(3, new[] { first, second, third }.Distinct().Count(), "Random samples without replacement");
        random.Step(None);
        random.Step(None);
        Equal(true, random.PreviewPalette != third, "The next bag does not repeat the last preview");
        int displayed = random.PreviewPalette;
        random.Step(Confirm);
        Equal(displayed, random.ConfirmedPalette!.Value, "Random confirms the visible preview");

        var hiddenRandom = new RosterPaletteSelection(3, [2, 4, 7], 3, Map, _ => 0, applyRandomPalette: false);
        hiddenRandom.Step(ChooseRandom);
        Equal(1, hiddenRandom.PreviewPalette, "The theme can hide the random palette preview");
        hiddenRandom.Step(Confirm);
        Equal(first, hiddenRandom.ConfirmedPalette!.Value, "The hidden preview still picks from the same bag");
        var simultaneous = Begin(3, pressed: 3);
        Equal(RosterPaletteEffects.CharacterCue | RosterPaletteEffects.ConfirmCue | RosterPaletteEffects.RandomCue,
            simultaneous.Step(Confirm | ChooseRandom), "Random is queried independently after the confirm branch");
        Equal(4, simultaneous.ConfirmedPalette!.Value, "Same-tick random hotkey leaves the already accepted result intact");
        Console.WriteLine("PASS random palette cadence, shuffled bag, hidden preview and same-tick confirmation");
    }

    private static RosterPaletteSelection Begin(int mode, int pressed) => new(mode, [2, 4, 7], pressed, Map, _ => 0);

    private static int Map(int button) => button switch { 1 => 3, 2 => 5, 12 => 12, _ => 4 };

    private static void Equal<T>(T expected, T actual, string label)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception($"{label}: expected '{expected}', got '{actual}'");
    }
}
