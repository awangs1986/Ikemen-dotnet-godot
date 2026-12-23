using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Owns the paused presentation and its input until the match resumes or changes screens.</summary>
internal sealed class MatchPause : IDisposable
{
    private sealed record Choice(string Id, string Label);
    private sealed record Option(Choice[] Choices, Func<TrainingDummySettings, int> Selected,
        Func<TrainingDummySettings, int, TrainingDummySettings> Choose);

    private static readonly InputBits[] ButtonChoices =
        [InputBits.None, InputBits.A, InputBits.B, InputBits.C, InputBits.X, InputBits.Y, InputBits.Z,
            InputBits.S, InputBits.D, InputBits.W];

    private static readonly Dictionary<string, Option> Options = new(StringComparer.Ordinal)
    {
        ["dummycontrol"] = new([new("cooperative", "Cooperative"), new("ai", "AI"), new("manual", "Manual")],
            settings => (int)settings.Control, (settings, index) => settings with { Control = (TrainingDummyControl)index }),
        ["ailevel"] = new(Enumerable.Range(1, 8).Select(level =>
            {
                string label = level.ToString(CultureInfo.InvariantCulture);
                return new Choice(label, label);
            }).ToArray(),
            settings => settings.AiLevel - 1, (settings, index) => settings with { AiLevel = index + 1 }),
        ["dummymode"] = new([new("stand", "Stand"), new("crouch", "Crouch"), new("jump", "Jump"), new("wjump", "W Jump")],
            settings => (int)settings.Posture, (settings, index) => settings with { Posture = (TrainingDummyPosture)index }),
        ["guardmode"] = new([new("none", "None"), new("auto", "Auto"), new("all", "All"), new("random", "Random")],
            settings => (int)settings.Guard, (settings, index) => settings with { Guard = (TrainingDummyGuard)index }),
        ["fallrecovery"] = new([new("none", "None"), new("ground", "Ground"), new("air", "Air"), new("random", "Random")],
            settings => (int)settings.FallRecovery, (settings, index) => settings with { FallRecovery = (TrainingDummyFallRecovery)index }),
        ["distance"] = new([new("any", "Any"), new("close", "Close"), new("medium", "Medium"), new("far", "Far")],
            settings => (int)settings.Distance, (settings, index) => settings with { Distance = (TrainingDummyDistance)index }),
        ["buttonjam"] = new([new("none", "None"), new("a", "A"), new("b", "B"), new("c", "C"),
                new("x", "X"), new("y", "Y"), new("z", "Z"), new("s", "Start"), new("d", "D"), new("w", "W")],
            settings => Array.IndexOf(ButtonChoices, settings.ButtonJam),
            (settings, index) => settings with { ButtonJam = ButtonChoices[index] })
    };

    private readonly CanvasLayer overlay = new() { Layer = 10 };
    private readonly Control contents = new() { Name = "MatchPause" };
    private const int MenuFadeDepth = 4096;
    private readonly GodotScreenpackFade fadeCover;
    private readonly GodotScreenpackMenu view;
    private readonly GodotScreenpackBackdrop backdrop;
    private readonly DesktopStartupPlan startup;
    private GodotScreenpackKeyboardMenu? keyboard;
    private GodotScreenpackCommandList? commandList;
    private ScreenpackCommandList? commandListLayout;
    private readonly GodotInputSource devices;
    private readonly ScreenpackMenuKeys keys;
    private readonly ScreenpackPauseMenu artwork;
    private readonly VersusBattle battle;
    private readonly Action resume, changeFighters, exit;
    private readonly int exitDelay;
    private int? ticksBeforeResume;
    private bool resumeRequested;
    private bool inputEdited;
    private bool IsTraining => battle.ModeName == "training";
    private ScreenpackColorFade? fade;
    private ScreenpackFadeStyle fadeStyle;
    private Action? afterFade;
    private Action? leaveMatch;
    private bool exitFadeStarted;

    internal string? SelectedItem => view.IsVisible && contents.Visible ? view.SelectedItem?.Id : null;

    // Use the same one-based choice indices as menu.f_trainingReset and
    // menu.f_valueChanged. Only the prepared local training probe calls this.
    internal void ObserveTrainingChoices(int sample)
    {
        if (!IsTraining || sample is < 0 or >= 512) return;
        var current = battle.DummySettings;
        int ChoiceIndex(string id) => Options[id].Selected(current) + 1;
        int[] choices = [ChoiceIndex("dummycontrol"), ChoiceIndex("ailevel"), ChoiceIndex("dummymode"),
            ChoiceIndex("guardmode"), ChoiceIndex("fallrecovery"), ChoiceIndex("distance"), ChoiceIndex("buttonjam")];
        GD.Print(FormattableString.Invariant($"Training choices sample={sample} values={string.Join(",", choices)}"));
        if (keyboard is not null && System.Environment.GetEnvironmentVariable("IKEMEN_ACCEPTANCE_BINDING_ROWS") == "1")
        {
            var currentRow = keyboard.ReadSelection();
            string panel = currentRow.Gamepad ? "gamepad" : "keyboard";
            GD.Print(FormattableString.Invariant($"Binding selection sample={sample} panel={panel} row={currentRow.Row} player={currentRow.Player} capturing={currentRow.Capturing}"));
        }
    }

    public MatchPause(Node host, DesktopStartupPlan startup, GodotInputSource devices, VersusBattle battle,
        ScreenpackPauseMenu artwork, ScreenpackMenuKeys keys, Action resume, Action changeFighters, Action exit)
    {
        this.startup = startup;
        this.devices = devices;
        this.battle = battle;
        this.artwork = artwork;
        this.keys = keys;
        this.resume = resume;
        this.changeFighters = changeFighters;
        this.exit = exit;
        exitDelay = int.TryParse(startup.Configuration.GetValue("Input", "PauseExitDelay"), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out int delay) ? Math.Max(0, delay) : 0;
        host.AddChild(overlay);
        overlay.AddChild(contents);
        contents.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        var assets = new ScreenpackAssets(startup);
        backdrop = new(assets);
        fadeCover = new(overlay, MenuFadeDepth, new GodotScreenpackSprite(assets), artwork.Style.LocalSize);
        view = new(contents, artwork.Menu, Activate, Value, backdrop, startup, null, artwork.Section,
            artwork.Background, artwork.Style, overlay: artwork.Overlay);
        BeginFade(artwork.Fades.Leave, entering: false, ShowMenu);
    }

    private void ShowMenu()
    {
        battle.SetPauseHudHidden(artwork.HideBars);
        battle.CommandListNavigation.ResetFighter();
        view.Show();
        view.PlayCue(artwork.EnterSound);
        BeginFade(artwork.Fades.Enter, entering: true, completed: null);
    }

    private void BeginFade(ScreenpackFadeStyle style, bool entering, Action? completed)
    {
        var transition = new ScreenpackColorFade(style, entering, fadeCover.AnimationLength(style.Animation));
        // Opening still hands the frozen fight to the menu on a refresh when the fade is disabled.
        if (!transition.IsActive && completed is null) return;
        fade = transition;
        fadeStyle = style;
        afterFade = completed;
        if (transition.IsActive)
        {
            view.PlayCue(style.Sound);
            DrawFade(transition);
        }
    }

    private void DrawFade(ScreenpackColorFade transition) =>
        fadeCover.Present(fadeStyle, transition.Alpha, transition.AnimationTick, contents.Size);

    private void RequestMatchExit(Action complete)
    {
        // Both fades advance on the pause menu's clock. The fight's fade owns the screen handoff.
        battle.BeginPausedExit(overlay, MenuFadeDepth - 1, contents.Size);
        leaveMatch = complete;
        exitFadeStarted = true;
        BeginFade(artwork.Fades.Leave, entering: false, completed: null);
    }

    private void RequestResume()
    {
        view.PlayCue(artwork.ExitSound);
        resumeRequested = true;
    }

    private void ResumeMatch()
    {
        // Like MotifMenu.step, both closing fades own their remaining == 0 refresh.
        // Even a disabled fade hands off on the next menu step, never inside the request.
        BeginFade(artwork.Fades.Leave, entering: false, () =>
        {
            contents.Hide();
            battle.SetPauseHudHidden(false);
            BeginFade(artwork.Fades.Enter, entering: true, resume);
        });
    }

    private string? Value(ScreenpackMenuItem item)
    {
        if (!IsTraining || !Options.TryGetValue(item.Id, out var option)) return null;
        var choice = option.Choices[option.Selected(battle.DummySettings)];
        return artwork.ValueName(item.Id, choice.Id, choice.Label);
    }

    private void Adjust(int direction)
    {
        if (!IsTraining || view.SelectedItem is not { } item || !Options.TryGetValue(item.Id, out var option)) return;
        var current = battle.DummySettings;
        int index = (option.Selected(current) + direction + option.Choices.Length) % option.Choices.Length;
        battle.SetTrainingDummy(option.Choose(current, index));
        view.PlayMove();
        view.RefreshValue();
    }

    private void Activate(ScreenpackMenuItem item)
    {
        if (IsTraining && Options.ContainsKey(item.Id)) return; // The original changes values with left and right.
        switch (item.Id)
        {
            case "back":
                if (!view.Back(playCancel: true)) RequestResume();
                break;
            case "keyboard" or "gamepad":
                // menu.lua opens saved bindings in both pause menus. The editor
                // checks JoystickEnabled before starting device capture.
                OpenKeyboard(item);
                break;
            case "inputdefault":
                DesktopInputDefaults.Apply(startup);
                DefaultInputBindings.RefreshDesktop(devices, startup);
                if (SaveInput()) view.PlayConfirm(item.Id);
                break;
            case "commandlist":
                view.PlayConfirm(item.Id);
                commandListLayout ??= ScreenpackCommandList.Load(startup, artwork.Section, artwork.Style.LocalSize);
                var navigation = battle.CommandListNavigation;
                navigation.Open(commandListLayout, battle.CommandLists());
                commandList = view.OpenCommandList(commandListLayout, navigation);
                break;
            case "characterchange":
                view.PlayConfirm(item.Id);
                RequestMatchExit(changeFighters);
                break;
            case "exit":
                view.PlayConfirm(item.Id);
                RequestMatchExit(exit);
                break;
            default:
                Unavailable(item);
                break;
        }
    }

    private void Unavailable(ScreenpackMenuItem item) => view.Report($"Unavailable action: {item.Label}");

    private void OpenKeyboard(ScreenpackMenuItem item)
    {
        inputEdited = false;
        keyboard = ScreenpackMenuKeys.OpenKeyboard(view, startup, devices, item, () => inputEdited = true, () =>
        {
            keyboard = null;
            if (inputEdited) SaveInput();
        });
    }

    private bool SaveInput()
    {
        try
        {
            new DesktopGameplayOptions(startup).Save();
            return true;
        }
        catch (Exception error) when (error is (IOException or UnauthorizedAccessException)
            and not StartupConfigurationSaveException)
        {
            view.Report(error.Message);
            return false;
        }
    }

    public void Advance()
    {
        // The menu requests the exit after the original fade step for this refresh.
        if (exitFadeStarted)
        {
            exitFadeStarted = false;
            return;
        }
        if (fade is { } transition)
        {
            transition.Advance();
            if (transition.IsActive) DrawFade(transition);
            else
            {
                var completed = afterFade;
                fade = null;
                afterFade = null;
                fadeCover.Clear();
                completed?.Invoke();
                if (leaveMatch is null) return;
            }
        }
        if (leaveMatch is { } leave && !battle.AdvancePausedExit(contents.Size))
        {
            leaveMatch = null;
            leave();
            return;
        }
        // The input that requests resume runs after the original menu's countdown step.
        if (resumeRequested)
        {
            resumeRequested = false;
            ticksBeforeResume = exitDelay;
        }
        else if (ticksBeforeResume is { } remaining)
        {
            if (remaining == 0)
            {
                ticksBeforeResume = null;
                ResumeMatch();
                return;
            }
            ticksBeforeResume = remaining - 1;
        }
        if (!view.IsVisible || !contents.Visible) return;
        backdrop.Advance();
        if (keyboard is { } editor) editor.Advance();
        else if (commandList is { } list) list.Advance();
        else view.Advance();
    }

    public void HandlePress(InputEvent input)
    {
        if (leaveMatch is not null || fade is not null || resumeRequested || ticksBeforeResume.HasValue) return;
        if (keyboard is { } editor)
        {
            editor.HandlePress(input);
            return;
        }
        if (commandList is { } list)
        {
            HandleCommandListPress(list, input);
            return;
        }
        if (IsCancel(input))
        {
            if (!view.Back(playCancel: true)) RequestResume();
        }
        else if (devices.MatchesAnyPress(input, keys.Previous, allowEcho: true)) view.Move(-1);
        else if (devices.MatchesAnyPress(input, keys.Next, allowEcho: true)) view.Move(1);
        else if (devices.MatchesAnyPress(input, keys.Add, allowEcho: true)) Adjust(1);
        else if (devices.MatchesAnyPress(input, keys.Subtract, allowEcho: true)) Adjust(-1);
        else if (devices.MatchesAnyPress(input, keys.Done)) view.Confirm();
    }

    private bool IsCancel(InputEvent input) => input is InputEventKey { Keycode: Key.Escape, Echo: false }
        || devices.MatchesAnyPress(input, keys.Cancel);

    private void HandleCommandListPress(GodotScreenpackCommandList list, InputEvent input)
    {
        if (IsCancel(input) || devices.MatchesAnyPress(input, keys.Done))
        {
            view.PlayCancel();
            view.CloseCommandList(list);
            commandList = null;
            return;
        }
        var navigation = battle.CommandListNavigation;
        bool moved = devices.MatchesAnyPress(input, keys.Subtract, allowEcho: true) ? navigation.MoveFighter(-1)
            : devices.MatchesAnyPress(input, keys.Add, allowEcho: true) ? navigation.MoveFighter(1)
            : devices.MatchesAnyPress(input, keys.Previous, allowEcho: true) ? navigation.Scroll(-1)
            : devices.MatchesAnyPress(input, keys.Next, allowEcho: true) && navigation.Scroll(1);
        if (moved) view.PlayMove();
    }

    public void Dispose()
    {
        battle.SetPauseHudHidden(false);
        overlay.Hide();
        overlay.QueueFree();
    }
}
