using System;
using System.Globalization;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class VersusMode
{
    // f_menuCommonCalc reads Next (then Previous), once per refresh. A physical
    // key can assert multiple tokens and another local player can confirm then.
    private readonly long[,] titleHolds = new long[2, 4];
    private readonly InputBits[] titleEdges = new InputBits[2];
    private int titleDelay, titleRate;
    private bool titleSampling, titleCancel, titleWarningActive;
    private ScreenpackMenuItem? titleOrigin;
    private readonly record struct TitleToken(InputBits Bit, string Name);
    private TitleToken[] titleNext = [], titlePrevious = [], titleDone = [], titleHiscore = [];

    private void LoadTitleRepeat()
    {
        titleDelay = Math.Max(0, Timing("UiRepeatDelay", 30));
        titleRate = Math.Max(1, Timing("UiRepeatRate", 4));
        titleNext = Tokens("next", "D, R", titleKeys.Next);
        titlePrevious = Tokens("previous", "U, L", titleKeys.Previous);
        titleDone = Tokens("done", "a, b, c, x, y, z, s", titleKeys.Done);
        titleHiscore = Tokens("hiscore", "s", titleKeys.Hiscore);

        int Timing(string key, int fallback) =>
            int.TryParse(Startup.Configuration.GetValue("Input", key), CultureInfo.InvariantCulture, out int value)
                ? value : fallback;

        // Preserve the authored order and the existing mask. B/F and L/R may
        // share physical bits but uiConsumeTokenThisFrame compares token names.
        TitleToken[] Tokens(string field, string defaults, InputBits enabled)
        {
            var text = ScreenpackMenuKeys.ReadValue(Startup, "Title Info", $"menu.{field}.key");
            return (text.Length == 0 ? defaults : text)
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Select(name => new TitleToken(ScreenpackMenuKeys.ParseMask(name), name))
                .Where(k => (enabled & k.Bit) != 0).ToArray();
        }
    }

    private bool UsesTitleNavigation(GodotScreenpackMenu view) =>
        replayMenu is null && view.IsTitleSection && !view.ContainsPage(menus.Options) &&
        !(networkAddresses is { } addresses && view.IsCurrentPage(addresses.Page));

    private bool QueueTitlePress(GodotScreenpackMenu view, InputEvent input, bool cancel)
    {
        if (replayListInputGuard || input.IsEcho()) return false;
        var mask = titleKeys.Next | titleKeys.Previous | titleKeys.Done | titleKeys.Hiscore;
        if (!cancel && !devices.MatchesPress(input, mask)) return false;
        if (!ReferenceEquals(titleOrigin, view.SelectedItem))
        {
            Array.Clear(titleEdges);
            titleOrigin = view.SelectedItem;
            titleCancel = false;
        }
        titleCancel |= cancel;
        for (int player = 0; player < titleEdges.Length; player++)
            for (int b = 1; b <= (int)InputBits.M; b <<= 1)
                if (((int)mask & b) != 0 && devices.MatchesPress(player + 1, input, (InputBits)b))
                    titleEdges[player] |= (InputBits)b;
        return true;
    }

    private void AdvanceTitleNavigation()
    {
        Span<InputBits> pulses = [titleEdges[0], titleEdges[1]];
        var origin = titleOrigin;
        bool cancel = titleCancel;
        Array.Clear(titleEdges);
        titleOrigin = null;
        titleCancel = false;
        if (battle is not null || arcade is not null || localVersus is not null || opening is not null ||
            menuRanking is not null || replayListInputGuard ||
            afterMenuFade is not null || afterSelectionPreload is not null || demoAfterTitleRefresh ||
            screenpackMenu is not { IsVisible: true } view || !UsesTitleNavigation(view))
        {
            titleWarningActive = false;
            titleSampling = false;
            return;
        }

        // f_createMenu recurses without clearing held durations on a page change.
        // Even while a fade or warning owns the frame the command list keeps
        // counting. f_warning then guards getInput for the following refresh.
        bool guarded = titleWarningActive;
        titleWarningActive = view.IsInfoBoxOpen;
        // Input dispatch still belongs to the fade until AdvanceMenuFade runs.
        // Only a transition from a previously sampled release is a new direction.
        bool lastTitleFade = menuFade is { IsEntering: true, IsLastFadingFrame: true } &&
            view.IsAtRoot && titleSampling && !Startup.IsFirstRun && titleFadeConfirmationPlayer is null;
        if (!titleSampling) Array.Clear(titleHolds);
        titleSampling = true;
        if (!ReferenceEquals(origin, view.SelectedItem))
        {
            pulses.Clear();
            cancel = false;
        }
        ReadOnlySpan<InputBits> directions = [InputBits.Up, InputBits.Down, InputBits.Left, InputBits.Right];
        for (int player = 0; player < pulses.Length; player++)
        {
            var buttons = devices.SampleMenuPlayer(player + 1).Buttons;
            if (lastTitleFade) pulses[player] = InputBits.None;
            for (int index = 0; index < directions.Length; index++)
            {
                var bit = directions[index];
                ref long held = ref titleHolds[player, index];
                held = (buttons & bit) == 0 ? 0 : held + 1;
                if (lastTitleFade)
                {
                    if (held == 1) pulses[player] |= bit;
                    continue;
                }
                // The original polls directions after the event pump: a key
                // already released is not a tap, nor is a second event another edge.
                if (held != 1) pulses[player] &= ~bit;
                long elapsed = held - 1 - titleDelay;
                if (held > 1 && elapsed >= 0 && elapsed % titleRate == 0) pulses[player] |= bit;
            }
        }

        if (titleWarningActive || (menuFade is { IsFading: true } && !lastTitleFade)) return;
        if (guarded) pulses.Clear();

        var movement = First(pulses, titleNext);
        int direction = 1;
        if (movement.Player == 0)
        {
            movement = First(pulses, titlePrevious);
            direction = -1;
        }
        if (movement.Player != 0)
            MoveMenuFocus(view, direction, isOptions: false, deferIdleReset: view.IsAtRoot && demoEnabled);
        if (lastTitleFade) return;

        // f_createMenu uses raw hold time for Cancel. Hiscore consumes an input
        // only if the focused item has a ranking. Done uses the remaining token.
        if (cancel)
        {
            CancelMenu(view, escape: false);
            return;
        }
        if (First(pulses, titleHiscore, movement).Player != 0 && OpenMenuRanking(view)) return;
        int confirming = First(pulses, titleDone, movement).Player;
        if (confirming != 0) ConfirmMenu(view, confirming);

        static (int Player, string? Name) First(ReadOnlySpan<InputBits> pressed, TitleToken[] tokens,
            (int Player, string? Name) consumed = default)
        {
            for (int p = 0; p < pressed.Length; p++)
                foreach (var key in tokens)
                    if ((pressed[p] & key.Bit) != 0 && consumed != (p + 1, key.Name)) return (p + 1, key.Name);
            return default;
        }
    }
}
