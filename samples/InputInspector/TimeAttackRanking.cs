// Ikemen GO v1.0.0 motif.go: MotifHiscore.step and updateRowNameFromLetters.
// See ../../src/Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>The ranking screen's name entry, timeout and return to the surrounding mode.</summary>
internal sealed class TimeAttackRanking
{
    private const InputBits Directions = InputBits.Up | InputBits.Down | InputBits.Left | InputBits.Right;
    private readonly ScreenpackTimeAttackRanking layout;
    private readonly GodotInputSource devices;
    private readonly GodotScreenpackTimeAttackRanking? view;
    private readonly Action<ScreenpackSoundCue> playCue;
    private readonly Action<string> saveName;
    private readonly InputBits previous, next, done, cancel;
    private readonly int repeatDelay, repeatRate;
    private readonly bool editableRow;
    private readonly bool readPreviousRefresh;
    private readonly MatchMotifActivity? activity;
    private readonly int place;
    private readonly List<int> initials = [0];
    private int timer, timerFrames, tick, counter, previousHeld, nextHeld;
    private long closeAt;
    private bool editing, edited, closing, finished;
    private readonly record struct Presses(bool Previous, bool Next, bool Done, bool Cancel);
    private Presses presses;
    private (TwoPlayerInputFrame Sample, Presses Presses) previousRefresh;

    public TimeAttackRanking(Control surface, DesktopStartupPlan startup, GodotInputSource devices, ScreenpackAssets assets,
        IReadOnlyList<PublishedRankingRecord> rows, int place, SelectRoster roster, Action<ScreenpackSoundCue> playCue, Action<string> saveName,
        ScreenpackTimeAttackRanking? configuredLayout = null, bool readPreviousRefresh = false,
        MatchMotifActivity? activity = null)
    {
        this.activity = activity;
        this.devices = devices;
        this.playCue = playCue;
        this.saveName = saveName;
        this.place = place;
        this.readPreviousRefresh = readPreviousRefresh;
        layout = configuredLayout ?? new(startup);
        (previous, next, done, cancel) = (Read(layout.Keys.Previous), Read(layout.Keys.Next),
            Read(layout.Keys.Done), Read(layout.Keys.Cancel));
        repeatDelay = Configured("UiRepeatDelay", 30);
        repeatRate = Math.Max(1, Configured("UiRepeatRate", 4));
        int visible = layout.VisibleRows > 0 ? Math.Min(rows.Count, layout.VisibleRows) : rows.Count;
        editing = place > 0;
        editableRow = editing && place <= visible;
        (timer, timerFrames) = (layout.Timer.Count, layout.Timer.FramesPerCount);
        if (layout.Enabled)
        {
            view = GodotScreenpackTimeAttackRanking.FromPublished(surface, assets, layout,
                rows.Take(visible).ToArray(), place, roster, playCue);
            Present();
            // runHiscore starts outside the combat loop. A title-only table owns
            // no battle, and opening one must not revive the last match.
            if (activity is not null)
            {
                activity.Hiscore = true;
                surface.TreeExiting += () => { if (!finished) activity.Hiscore = false; };
            }
        }

        int Configured(string key, int fallback) => int.TryParse(startup.Configuration.GetValue("Input", key),
            NumberStyles.Integer, CultureInfo.InvariantCulture, out int number) ? number : fallback;
        static InputBits Read(string keys) => ScreenpackMenuKeys.ParseMask(keys
            .Replace("LS_Y+", "D", StringComparison.Ordinal).Replace("LS_Y-", "U", StringComparison.Ordinal)
            .Replace("LS_X-", "L", StringComparison.Ordinal).Replace("LS_X+", "R", StringComparison.Ordinal));
    }

    public bool HandlePress(InputEvent input)
    {
        if (view is null || finished) return false;
        bool escapes = input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false }
            || devices.MatchesPress(input, cancel);
        bool confirms = devices.MatchesPress(input, done);
        bool up = editing && devices.MatchesPress(input, previous);
        bool down = editing && devices.MatchesPress(input, next);
        presses = new(presses.Previous || up, presses.Next || down, presses.Done || confirms, presses.Cancel || escapes);
        return escapes || confirms || up || down;
    }

    public bool Advance()
    {
        var current = presses;
        presses = default;
        if (!readPreviousRefresh) return AdvanceCore(null, current);

        // The original campaign steps the ranking before polling the next refresh.
        var prior = previousRefresh;
        previousRefresh = (devices.SampleMenu(tick), current);
        return AdvanceCore(prior.Sample, prior.Presses);
    }

    public BehaviorAcceptanceRun.RankingObservation Observe() =>
        new(layout.Mode, place, editing, place > 0 ? Name() : "");

    public bool Advance(TwoPlayerInputFrame sample, InputBits pressed)
    {
        presses = default;
        return AdvanceCore(sample, MappedPresses(pressed));
    }

    internal void SeedOpeningInput(TwoPlayerInputFrame prior, InputBits priorPressed, InputBits currentPressed)
    {
        previousRefresh = (prior, MappedPresses(priorPressed));
        presses = MappedPresses(currentPressed);
    }

    private Presses MappedPresses(InputBits pressed) =>
        new((pressed & previous) != 0, (pressed & next) != 0, (pressed & done) != 0, (pressed & cancel) != 0);

    private bool AdvanceCore(TwoPlayerInputFrame? sample, Presses current)
    {
        if (view is null || finished) return true;
        if (!closing && (current.Cancel || !editing && (current.Done || counter == layout.ShowTime)))
        {
            closeAt = (long)counter + view.BeginClosing();
            closing = true;
        }
        else view.StepFade();

        if (editing && editableRow)
        {
            StepTimer();
            if (editing) StepInitials(sample ?? devices.SampleMenu(tick), current);
        }

        if (closing && counter >= closeAt)
        {
            finished = true;
            if (activity is not null) activity.Hiscore = false;
            return true;
        }
        counter++;
        tick++;
        Present();
        return false;
    }

    private void StepTimer()
    {
        if (layout.Timer.Count == -1) return;
        if (timerFrames > 0) timerFrames--;
        else
        {
            if (timer > 0) timer--;
            timerFrames = layout.Timer.FramesPerCount;
        }
        if (timer <= 0) AcceptName();
    }

    private void StepInitials(TwoPlayerInputFrame input, Presses current)
    {
        var held = (input.Player1 | input.Player2) & Directions;
        bool repeatPrevious = Repeat(ref previousHeld, held & previous);
        bool repeatNext = Repeat(ref nextHeld, held & next);
        if (current.Previous || repeatPrevious) Move(-1);
        else if (current.Next || repeatNext) Move(1);
        else if (current.Done) ConfirmGlyph();
    }

    private bool Repeat(ref int duration, InputBits held)
    {
        duration = held == InputBits.None ? 0 : duration + 1;
        long start = 1L + repeatDelay;
        return duration > 1 && duration >= start && (duration - start) % repeatRate == 0;
    }

    private void Move(int direction)
    {
        var length = layout.Glyphs.Length;
        if (length > 0) initials[^1] = (initials[^1] + direction + length) % length;
        Play(layout.Keys.MoveSound);
        edited = true;
    }

    private void ConfirmGlyph()
    {
        if (Glyph(initials[^1]) == "<")
        {
            if (initials.Count > 1) initials.RemoveAt(initials.Count - 1);
            else initials[0] = 0;
            Play(layout.Keys.CancelSound);
            edited = true;
        }
        else if (initials.Count < layout.InitialsWidth)
        {
            initials.Add(initials[^1]);
            Play(layout.Keys.DoneSound);
            edited = true;
        }
        else AcceptName();
    }

    private void AcceptName()
    {
        Play(layout.Keys.DoneSound);
        editing = false;
        counter = layout.ShowTime - layout.DoneTime;
        if (edited && layout.NormalizeName(Name()).Trim() is { Length: > 0 } name) saveName(name);
    }

    private string Glyph(int index) => index < layout.Glyphs.Length ? layout.Glyphs[index] : "";

    private string Name() => string.Concat(initials.Select(index =>
    {
        string glyph = Glyph(index);
        return glyph == ">" ? " " : glyph;
    }));

    private void Present() => view?.Present(tick, editing, editableRow ? Name() : null, timer);

    private void Play(ScreenpackSoundCue sound)
    {
        if (sound.IsEnabled) playCue(sound);
    }
}
