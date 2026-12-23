using System;
using System.Globalization;
using Godot;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Godot;

/// <summary>Presents the team picker before the Arcade campaign starts.</summary>
internal sealed class ArcadeTeamMenu
{
    private const string Section = "Select Info";
    private readonly Control surface;
    private readonly GodotInputSource devices;
    private readonly int controller;
    private readonly GodotScreenpackTeamMenu view;
    private readonly ScreenpackMenuKeys keys;
    private readonly ScreenpackTitleFades fades;
    private readonly Action<ScreenpackSoundCue> playCue;
    private readonly Action<TeamMode, int> confirm;
    private readonly Action returnToTitle;
    private readonly DesktopStartupPlan startup;
    private readonly string prefix;
    private ScreenpackColorFade? fade;
    private ScreenpackFadeStyle fadeStyle;
    private ColorRect? fadeCover;
    private bool leaving;
    private readonly bool cancelDuringEntry;

    public ArcadeTeamMenu(Control surface, DesktopStartupPlan startup, GodotInputSource devices, int controller,
        ScreenpackTeamMenu teamModes, GodotScreenpackSprite motifSprites, Action<ScreenpackSoundCue> playCue,
        Action<TeamMode, int> confirm, Action returnToTitle, int side = 1,
        (TeamMode Mode, int Size)? previous = null, bool cancelDuringEntry = false)
    {
        this.cancelDuringEntry = cancelDuringEntry;
        this.surface = surface;
        this.startup = startup;
        this.devices = devices;
        this.controller = controller;
        this.playCue = playCue;
        this.confirm = confirm;
        this.returnToTitle = returnToTitle;
        prefix = $"p{side}.teammenu.";
        keys = new(ReadKey(prefix + "next.key", InputBits.Down), ReadKey(prefix + "previous.key", InputBits.Up),
            ReadKey(prefix + "done.key", InputBits.A | InputBits.B | InputBits.C | InputBits.X | InputBits.Y | InputBits.Z | InputBits.S),
            ReadKey("cancel.key", InputBits.M), ReadKey(prefix + "add.key", InputBits.Right),
            ReadKey(prefix + "subtract.key", InputBits.Left));
        fades = ScreenpackTitleFades.Load(startup, Section);
        view = new(surface, startup, teamModes, motifSprites);
        if (previous is { } choice) view.Restore(choice.Mode.ToString().ToLowerInvariant(), choice.Size);
        if (side == 1) StartFade(fades.Enter, entering: true);
    }

    public bool HandlePress(InputEvent input)
    {
        if (input is not (InputEventKey or InputEventJoypadButton or InputEventJoypadMotion)) return false;
        bool cancel = input is InputEventKey { Keycode: Key.Escape, Echo: false } || devices.MatchesPress(input, keys.Cancel);
        if (fade is not null)
        {
            if (cancel && cancelDuringEntry && !leaving) BeginCancel();
            else if (cancel) FinishFade();
            return true;
        }
        if (cancel) BeginCancel();
        else if (Pressed(keys.Previous, repeat: true)) Move(-1);
        else if (Pressed(keys.Next, repeat: true)) Move(1);
        else if (Pressed(keys.Subtract, repeat: true)) AdjustSize(-1);
        else if (Pressed(keys.Add, repeat: true)) AdjustSize(1);
        else if (Pressed(keys.Done)) Confirm();
        return true;

        bool Pressed(InputBits binding, bool repeat = false) => devices.MatchesPress(controller, input, binding, allowEcho: repeat);
    }

    private void BeginCancel()
    {
        if (fade is { IsEntering: true }) FinishFade();
        Cue("cancel.snd", 100, 2);
        StartFade(fades.Leave, entering: false);
    }

    internal void CancelOnOpeningRefresh()
    {
        if (!cancelDuringEntry || leaving) return;
        BeginCancel();
        if (fade is not null) Advance();
    }

    public void Advance()
    {
        view.Advance();
        if (fade is null) return;
        if (fade.IsFirstFrame) playCue(fadeStyle.Sound);
        if (!fade.IsActive)
        {
            FinishFade();
            return;
        }
        DrawFade();
        fade.Advance();
    }

    internal void FinishExpiredCancel()
    {
        if (leaving && fade is { IsActive: false }) FinishFade();
    }

    private void Move(int direction)
    {
        if (!view.Move(direction)) return;
        Cue(prefix + "move.snd", 100, 0);
    }

    private void AdjustSize(int direction)
    {
        if (view.AdjustSize(direction)) Cue(prefix + "value.snd", 100, 0);
    }

    private void Confirm()
    {
        var mode = view.Selected;
        var format = Enum.Parse<TeamMode>(mode.Id, ignoreCase: true);
        Cue(prefix + "done.snd", 100, 1);
        view.Close();
        confirm(format, view.SelectedSize);
    }

    private void StartFade(ScreenpackFadeStyle style, bool entering)
    {
        leaving = !entering;
        if (style.Time <= 0)
        {
            if (leaving) returnToTitle();
            return;
        }
        fadeStyle = style;
        fade = new(style, entering);
        fadeCover = new ColorRect { Name = "TeamSelectionFade", ZIndex = 4096, MouseFilter = Control.MouseFilterEnum.Ignore };
        surface.AddChild(fadeCover);
        fadeCover.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        DrawFade();
    }

    private void DrawFade() => fadeCover!.Color = Color.Color8(fadeStyle.Red, fadeStyle.Green, fadeStyle.Blue, fade!.Alpha);

    private void FinishFade()
    {
        fadeCover!.Hide();
        fadeCover.QueueFree();
        fadeCover = null;
        fade = null;
        if (leaving) returnToTitle();
    }

    private InputBits ReadKey(string key, InputBits fallback)
    {
        var binding = ScreenpackMenuKeys.ReadMask(startup, Section, key);
        return binding == InputBits.None ? fallback : binding;
    }

    private void Cue(string field, int group, int number)
    {
        string[] values = ScreenpackMenuKeys.ReadValue(startup, Section, field).Split(',', 2);
        playCue(new(Read(0, group), Read(1, number)));

        int Read(int index, int fallback) => index < values.Length &&
            int.TryParse(values[index], NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) ? value : fallback;
    }
}
