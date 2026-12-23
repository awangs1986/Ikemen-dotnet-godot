// Ikemen GO v1.0.0: start.lua f_selectMenu, f_palMenu and f_randomPal,
// main.lua f_btnPalNo and system.go Select.ValidatePalette. See ../THIRD-PARTY-NOTICES.txt.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Ikemen.Core;

public enum RosterPalettePhase { CharacterSelected, Preview, Confirmed, Committed, Cancelled }

[Flags]
public enum RosterPaletteCommands
{
    None = 0, Confirm = 1, Next = 2, Previous = 4, Cancel = 8, ChooseRandom = 16, TimerExpired = 32,
}

[Flags]
public enum RosterPaletteEffects
{
    None = 0, MoveCue = 1, RandomCue = 2, ConfirmCue = 4, CancelCue = 8, CharacterCue = 16,
}

/// <summary>State for one occupied roster slot after the character-confirmation tick.</summary>
public sealed class RosterPaletteSelection
{
    private static readonly InputBits[] Buttons = [InputBits.A, InputBits.B, InputBits.C, InputBits.X, InputBits.Y, InputBits.Z];
    private readonly int[] available;
    private readonly int mode;
    private readonly Func<int, int> mapButton;
    private readonly Func<IEnumerable<int>, int?> drawRandom;
    private readonly RosterRandomPreview randomPreview;
    private readonly int randomSwitchTime;
    private readonly bool applyRandomPalette;
    private readonly int originalPortraitPalette;
    private int index;

    public RosterPalettePhase Phase { get; private set; } = RosterPalettePhase.CharacterSelected;
    public int InitialPalette { get; }
    public int PreviewPalette { get; private set; }
    public int? ConfirmedPalette { get; private set; }
    public int? DisplayedPalette => IsRandom ? null : available[index];
    public bool IsRandom => index == available.Length;

    /// <param name="availablePalettes">Numbered slots containing a usable color palette.</param>
    /// <param name="mapButton">Maps the configured character palette key to its requested slot.</param>
    /// <param name="randomIndex">Draws an index in [0, count) from the caller's random source.</param>
    public RosterPaletteSelection(int mode, IEnumerable<int> availablePalettes, int pressedButton, Func<int, int> mapButton,
        Func<int, int> randomIndex, int randomSwitchTime = 4, bool applyRandomPalette = true,
        bool applyInitialPalette = true, int originalPortraitPalette = 1)
        : this(mode, availablePalettes, pressedButton, mapButton, new(), LocalDraw(randomIndex), randomSwitchTime,
            applyRandomPalette, applyInitialPalette, originalPortraitPalette)
    {
    }

    internal RosterPaletteSelection(int mode, IEnumerable<int> availablePalettes, int pressedButton, Func<int, int> mapButton,
        RosterRandomPreview randomPreview, Func<IEnumerable<int>, int?> drawRandom, int randomSwitchTime,
        bool applyRandomPalette, bool applyInitialPalette, int originalPortraitPalette = 1)
    {
        ArgumentNullException.ThrowIfNull(availablePalettes);
        ArgumentNullException.ThrowIfNull(mapButton);
        this.mode = mode;
        this.mapButton = mapButton;
        this.drawRandom = drawRandom;
        this.randomPreview = randomPreview;
        this.randomSwitchTime = randomSwitchTime;
        this.applyRandomPalette = applyRandomPalette;
        this.originalPortraitPalette = originalPortraitPalette;

        available = availablePalettes.Where(palette => palette > 0).Distinct().Order().ToArray();
        if (available.Length == 0) available = [1];
        int button = pressedButton == 0 ? 1 : pressedButton;
        InitialPalette = Validate(mode switch { 1 => 1, 2 => button, _ => mapButton(button) });
        PreviewPalette = applyInitialPalette ? InitialPalette : originalPortraitPalette;
        index = Array.BinarySearch(available, InitialPalette);
    }

    /// <summary>Returns zero when no palette command is active. Start held selects the second bank.</summary>
    public static int ButtonNumber(InputBits activePaletteButtons, bool startHeld)
    {
        for (int i = 0; i < Buttons.Length; i++)
            if ((activePaletteButtons & Buttons[i]) != 0)
                return i + 1 + (startHeld ? Buttons.Length : 0);
        return 0;
    }

    /// <summary>Processes recognized commands for one UI tick after initial character confirmation.</summary>
    public RosterPaletteEffects Step(RosterPaletteCommands commands)
    {
        switch (Phase)
        {
            case RosterPalettePhase.CharacterSelected:
                if (mode > 0)
                {
                    Phase = RosterPalettePhase.Preview;
                    return StepPreview(commands);
                }
                ConfirmedPalette = InitialPalette;
                Phase = RosterPalettePhase.Confirmed;
                break;
            case RosterPalettePhase.Preview:
                return StepPreview(commands);
            case RosterPalettePhase.Confirmed:
                int selection = ConfirmedPalette!.Value;
                PreviewPalette = Validate(mode > 3 ? mapButton(selection) : selection);
                ConfirmedPalette = PreviewPalette;
                Phase = RosterPalettePhase.Committed;
                break;
        }
        return RosterPaletteEffects.None;
    }

    private int Validate(int requested)
    {
        int match = Array.BinarySearch(available, requested);
        int next = match >= 0 ? match : ~match;
        return available[next == available.Length ? 0 : next];
    }

    private RosterPaletteEffects StepPreview(RosterPaletteCommands commands)
    {
        var effects = RosterPaletteEffects.None;
        bool automatic = available.Length <= 1;
        if (automatic || (commands & (RosterPaletteCommands.Confirm | RosterPaletteCommands.TimerExpired)) != 0)
        {
            ConfirmedPalette = DisplayedPalette ?? randomPreview.Value ?? drawRandom(available)!.Value;
            Phase = RosterPalettePhase.Confirmed;
            effects = automatic ? RosterPaletteEffects.CharacterCue : RosterPaletteEffects.CharacterCue | RosterPaletteEffects.ConfirmCue;
        }
        else if (commands.HasFlag(RosterPaletteCommands.Next))
        {
            Move(index == available.Length ? 0 : index + 1);
            effects = RosterPaletteEffects.MoveCue;
        }
        else if (commands.HasFlag(RosterPaletteCommands.Previous))
        {
            Move(index == 0 ? available.Length : index - 1);
            effects = RosterPaletteEffects.MoveCue;
        }
        else if (commands.HasFlag(RosterPaletteCommands.Cancel))
        {
            PreviewPalette = originalPortraitPalette;
            Phase = RosterPalettePhase.Cancelled;
            effects = RosterPaletteEffects.CancelCue;
        }

        // The Random hotkey is checked independently after Confirm/Next/Previous/Cancel.
        if (commands.HasFlag(RosterPaletteCommands.ChooseRandom)) index = available.Length;
        else if (Phase == RosterPalettePhase.Cancelled) return effects;
        if (!IsRandom || !randomPreview.Advance(randomSwitchTime, () => drawRandom(available))) return effects;
        PreviewPalette = applyRandomPalette ? randomPreview.Value!.Value : 1;
        return effects | RosterPaletteEffects.RandomCue;
    }

    private void Move(int target)
    {
        index = target;
        if (DisplayedPalette is { } palette) PreviewPalette = palette;
    }

    private static Func<IEnumerable<int>, int?> LocalDraw(Func<int, int> randomIndex)
    {
        ArgumentNullException.ThrowIfNull(randomIndex);
        var bag = new RosterShuffleBag();
        return choices => bag.Draw(choices, randomIndex);
    }
}
