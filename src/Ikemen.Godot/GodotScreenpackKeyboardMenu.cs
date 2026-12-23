// Ikemen GO v1.0.0 external/script/options.lua f_keyCfg.
// See ../Ikemen.Core/THIRD-PARTY-NOTICES.txt.
using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using Ikemen.Core;
using MotifVector = System.Numerics.Vector2;

namespace Ikemen.Godot;

public readonly record struct ScreenpackKeyboardControls(InputBits Next, InputBits Previous, InputBits Done,
    InputBits Cancel, InputBits Add, InputBits Subtract);

/// <summary>The original two-pane input configuration flow in the Screenpack options background.</summary>
public sealed class GodotScreenpackKeyboardMenu
{
    private const string OptionSection = "Option Info";
    private enum CaptureMode { None, Single, All }
    private enum Warning { None, Conflict, MissingController }

    private readonly GodotScreenpackMenu owner;
    private readonly Control surface;
    private readonly DesktopStartupPlan startup;
    private readonly GodotInputSource devices;
    private readonly ScreenpackKeyboardMenu theme;
    private readonly ScreenpackKeyboardControls keys;
    private readonly DesktopKeyboardConfiguration configuration;
    private readonly ScreenpackMenuNavigation navigation;
    private readonly ScreenpackVideoDialogs dialogs;
    private readonly Action changed, closed;
    private readonly int configAll;
    private readonly KeyboardPane[] panes;
    private CaptureMode capture;
    private int player = 1, captureStart;
    private Warning warning;
    private bool movedSinceTick, gamepadReleased;
    private int ActiveSide => (player - 1) % 2 + 1;

    /// <summary>Reports the active menu row without reading device state or bound keys.</summary>
    public (bool Gamepad, string? Row, int Player, bool Capturing) ReadSelection() =>
        (theme.IsJoystick, navigation.SelectedItem?.Id, player, capture != CaptureMode.None);

    internal GodotScreenpackKeyboardMenu(GodotScreenpackMenu owner, Control surface, DesktopStartupPlan startup,
        GodotInputSource devices, ScreenpackKeyboardMenu theme, ScreenpackKeyboardControls keys,
        GodotScreenpackText text, GodotScreenpackSprite sprites, Action changed, Action closed)
    {
        this.owner = owner;
        this.surface = surface;
        this.startup = startup;
        this.devices = devices;
        this.theme = theme;
        this.keys = keys;
        this.changed = changed;
        this.closed = closed;
        dialogs = new(startup);
        configuration = new(startup, theme);
        navigation = new(theme.Menu, theme.Style.Motion);
        navigation.Step();
        configAll = Math.Max(1, theme.Menu.Items.ToList().FindIndex(row => row.Id == "configall"));
        navigation.TryFocus(configAll);
        GodotScreenpackMenuFooter.AttachText(surface, new(theme.Menu.Title, theme.Style.Title), text, "KeyboardConfigTitle");
        panes = [new(this, text, sprites, side: 1), new(this, text, sprites, side: 2)];
        Redraw(wrapped: false);
    }

    public void Advance()
    {
        if (warning != Warning.None) return;
        if (theme.IsJoystick && capture != CaptureMode.None) PollGamepad();
        if (!movedSinceTick)
        {
            navigation.Step();
            Redraw(wrapped: false);
        }
        movedSinceTick = false;
    }

    public void HandlePress(InputEvent input)
    {
        bool Pressed(InputBits mask, bool repeat = false) => devices.MatchesPress(input, mask, repeat);
        var raw = input is InputEventKey { Pressed: true, Echo: false } key ? key : null;
        bool escape = raw?.Keycode == Key.Escape;
        bool cancel = escape || Pressed(keys.Cancel);
        bool confirm = Pressed(keys.Done);

        if (warning != Warning.None)
        {
            if (cancel || raw is not null || confirm) DismissWarning(cancel);
            return;
        }
        if (capture != CaptureMode.None)
        {
            if (raw is not null) HandleCapture(raw, escape);
            return;
        }

        string row = navigation.SelectedItem?.Id ?? "";
        if (cancel || confirm && row == "page" && (ActiveSide == 1 || configuration.Players <= 2))
        {
            if (configuration.HasConflicts(player)) ShowConflict();
            else
            {
                owner.PlayCancel(OptionSection);
                Close();
            }
            return;
        }

        if (configuration.Players > 2 && (raw?.Keycode == Key.Tab || confirm && row == "page"))
        {
            player = player + 2 <= configuration.Players ? player + 2 : ActiveSide;
            owner.PlayMove(OptionSection);
            Redraw(wrapped: false);
            return;
        }
        int horizontal = Pressed(keys.Add, true) ? 1 : Pressed(keys.Subtract, true) ? -1 : 0;
        if (horizontal != 0 && player + horizontal >= 1 && player + horizontal <= configuration.Players)
        {
            player += horizontal;
            owner.PlayMove(OptionSection);
            Redraw(wrapped: false);
            return;
        }

        int shortcut = raw?.Keycode is >= Key.F1 and <= Key.F8 ? (int)raw.Keycode - (int)Key.F1 + 1 : 0;
        if (shortcut > 0 && shortcut <= configuration.Players || row == "configall" && confirm)
        {
            if (shortcut > 0 && shortcut <= configuration.Players) player = shortcut;
            int next = configAll + 1;
            if (next >= theme.Menu.Items.Count || theme.Menu.Items[next].Id == "page") return;
            Begin(CaptureMode.All, next);
            return;
        }
        if (confirm && ScreenpackKeyboardMenu.Actions.Contains(row))
        {
            Begin(CaptureMode.Single, navigation.SelectedIndex);
            return;
        }
        if (confirm && row == "rumble")
        {
            owner.PlayConfirm(OptionSection, row);
            configuration.ToggleRumble(player);
            changed();
            Redraw(wrapped: false);
            return;
        }
        if (Pressed(keys.Next, true)) Move(1, captureDriven: false);
        else if (Pressed(keys.Previous, true)) Move(-1, captureDriven: false);
    }

    private void Begin(CaptureMode mode, int row)
    {
        if (theme.IsJoystick && (!startup.JoystickEnabled ||
            startup.Configuration.JoypadInputDevice(player) is not int device ||
            !Input.GetConnectedJoypads().Contains(device)))
        {
            if (mode == CaptureMode.All) owner.PlayConfirm(OptionSection, "gamepad");
            Focus(configAll);
            ShowWarning(Warning.MissingController, dialogs.MissingController());
            return;
        }
        capture = mode;
        captureStart = row;
        gamepadReleased = false;
        owner.PlayConfirm(OptionSection, theme.IsJoystick ? "gamepad" : "keyboard");
        Focus(row);
    }

    private void HandleCapture(InputEventKey raw, bool escape)
    {
        if (escape)
        {
            owner.PlayCancel(OptionSection);
            configuration.Restore(player);
            int target = capture == CaptureMode.All ? configAll : captureStart;
            FinishCapture();
            Focus(target);
            return;
        }

        bool unbind = GodotScreenpackMenu.MatchesAuthoredKey(raw, theme.UnbindKey);
        if (theme.IsJoystick && !unbind) return;
        string? binding = unbind ? null : DesktopKeyboardKey.NameOf(raw);
        if (!unbind && binding is null) return;
        Assign(binding);
    }

    private void PollGamepad()
    {
        if (startup.Configuration.JoypadInputDevice(player) is not int device ||
            !Input.GetConnectedJoypads().Contains(device)) return;
        if (configuration.UpdateGuid(player, DesktopGamepadBinding.ReadGuid(device))) changed();
        string? binding = DesktopGamepadBinding.ReadCapture(device, startup.Configuration.ControllerSensitivity.Stick);
        if (binding is null) gamepadReleased = true;
        else if (gamepadReleased)
        {
            gamepadReleased = false;
            Assign(binding);
        }
    }

    private void Assign(string? binding)
    {
        if (navigation.SelectedItem is not { } row || !ScreenpackKeyboardMenu.Actions.Contains(row.Id)) return;
        if (binding is null) owner.PlayCancel(OptionSection);
        else owner.PlayConfirm(OptionSection, row.Id);
        configuration.Assign(player, row.Id, binding);
        changed();

        int next = navigation.SelectedIndex + 1;
        if (capture == CaptureMode.All && next < theme.Menu.Items.Count &&
            ScreenpackKeyboardMenu.Actions.Contains(theme.Menu.Items[next].Id))
        {
            Move(1, captureDriven: true);
            return;
        }
        bool finishedAll = capture == CaptureMode.All;
        FinishCapture();
        if (finishedAll) Focus(configAll);
        else Redraw(wrapped: false);
    }

    private void FinishCapture()
    {
        capture = CaptureMode.None;
        RefreshBindings();
    }

    private void Move(int direction, bool captureDriven)
    {
        var result = navigation.Step(next: direction > 0, previous: direction < 0, forcedDirection: captureDriven ? direction : null);
        if (result.PlayMoveSound) owner.PlayMove(OptionSection);
        movedSinceTick = true;
        Redraw(result.Wrapped);
    }

    private void Focus(int row)
    {
        navigation.TryFocus(row);
        movedSinceTick = true;
        Redraw(wrapped: false);
    }

    private void Redraw(bool wrapped)
    {
        foreach (var pane in panes) pane.Redraw(wrapped);
    }

    private void ShowConflict() => ShowWarning(Warning.Conflict, dialogs.KeyConflict());

    private void ShowWarning(Warning kind, ScreenpackFooterText body)
    {
        warning = kind;
        surface.Hide();
        owner.ShowDialog(dialogs.WarningOverlay, dialogs.WarningTitle, body);
    }

    private void DismissWarning(bool cancel)
    {
        owner.PlayCue(dialogs.WarningSound(cancel));
        owner.CloseInfoBox();
        bool restore = cancel && warning == Warning.Conflict;
        warning = Warning.None;
        if (restore)
        {
            configuration.RestoreAll();
            Close();
            return;
        }
        owner.HidePageContents();
        surface.Show();
    }

    private void Close()
    {
        RefreshBindings();
        owner.CloseSubmenuSurface(surface);
        closed();
    }

    private void RefreshBindings()
    {
        if (theme.IsJoystick) DefaultInputBindings.RefreshGamepad(devices, startup);
        else DefaultInputBindings.RefreshKeyboard(devices, startup);
    }

    private sealed class KeyboardPane
    {
        private readonly GodotScreenpackKeyboardMenu menu;
        private readonly GodotScreenpackText text;
        private readonly ScreenpackMenuStyle style;
        private readonly int side;
        private readonly MotifVector offset, origin;
        private readonly List<Action> redraws = [];
        private readonly GodotScreenpackMenuLayout.Cursor? cursor;
        private int arrowTick;
        private int Profile => side + menu.player - menu.ActiveSide;
        private bool Active => side == menu.ActiveSide;

        internal KeyboardPane(GodotScreenpackKeyboardMenu menu, GodotScreenpackText text,
            GodotScreenpackSprite sprites, int side)
        {
            this.menu = menu;
            this.text = text;
            this.side = side;
            style = menu.theme.Style;
            offset = menu.theme.PlayerOffset(side);
            origin = style.Position + offset;
            var surface = menu.surface;
            var coords = style.BoxCoordinates;
            if (style.BoxBackground is { } box)
            {
                var bounds = new ScreenpackMenuWindow(origin.X + coords.Left, origin.Y + coords.Top,
                    origin.X + coords.Right + 1,
                    origin.Y + coords.Bottom + 1 + (menu.navigation.VisibleItemCount - 1) * style.ItemSpacing.Y);
                GodotScreenpackMenuFooter.AttachOverlay(surface, box with { Window = bounds }, $"KeyboardPanel{side}");
            }
            var window = style.GetWindow(new(0, menu.theme.PlayerOffset(1).Y + style.ItemSpacing.Y));
            window = window with { Bottom = window.Bottom - style.ItemSpacing.Y };
            foreach (int layer in new[] { style.Item, style.ActiveItem, style.Value, style.ActiveValue,
                         menu.theme.ConflictValue, menu.theme.Info, menu.theme.ActiveInfo }.Select(s => s.Layer).Distinct())
            {
                var canvas = GodotScreenpackCanvas.Add(surface, surface, window, style.LocalSize, layer,
                    (control, clip) => DrawRows(control, clip, layer));
                redraws.Add(canvas.QueueRedraw);
            }

            if (style.BoxCursor is { } paint)
            {
                cursor = new(paint);
                redraws.Add(GodotScreenpackMenuFooter.AttachAnimatedOverlay(surface, $"KeyboardCursor{side}",
                    paint.Layer, Cursor));
            }
            AddArrow(style.ArrowUp, () => menu.navigation.HasItemsAbove);
            AddArrow(style.ArrowDown, () => menu.navigation.HasItemsBelow);
            var heading = menu.theme.PlayerHeading(side, Profile);
            var updateHeading = GodotScreenpackMenuFooter.AttachText(surface, heading, text, $"KeyboardHeading{side}",
                () => menu.theme.PlayerHeading(side, Profile).Text);
            if (updateHeading is not null) redraws.Add(updateHeading);

            void AddArrow(ScreenpackMenuArrow? arrow, Func<bool> visible)
            {
                if (arrow is null) return;
                var canvas = GodotScreenpackCanvas.Add(surface, surface, arrow.Window, arrow.LocalSize, arrow.Layer,
                    (control, clip) =>
                    {
                        if (!visible()) return;
                        var viewport = GodotScreenpackViewport.ForAnimation(surface.Size, arrow.LocalSize);
                        sprites.Draw(control, arrow.Sprite, viewport.At(ToGodot(origin)) - clip, viewport.Scale, arrowTick);
                    });
                redraws.Add(canvas.QueueRedraw);
            }
        }

        internal void Redraw(bool wrapped)
        {
            cursor?.Step(origin.Y + style.BoxCoordinates.Top + menu.navigation.CursorRow * style.ItemSpacing.Y,
                entering: false, wrapped, draw: Active);
            arrowTick++;
            foreach (var update in redraws) update();
        }

        private ScreenpackFooterOverlay? Cursor()
        {
            if (!Active || cursor is null) return null;
            var coords = style.BoxCoordinates;
            float x = origin.X + coords.Left + menu.navigation.CursorRow * style.ItemSpacing.X;
            float y = (float)cursor.Top;
            var window = new ScreenpackMenuWindow(x, y, x + coords.Right - coords.Left + 1, y + coords.Bottom - coords.Top + 1);
            var paint = cursor.Style;
            return new(paint.LocalSize, window, paint.Red, paint.Green, paint.Blue, cursor.Alpha,
                (byte)(255 - cursor.Alpha), paint.Layer);
        }

        private void DrawRows(Control canvas, Vector2 clip, int layer)
        {
            var nav = menu.navigation;
            var rows = menu.theme.Menu.Items;
            int first = Math.Abs(nav.ScrollOffset - nav.TargetScrollOffset) >= 1 ? 0 : nav.FirstVisibleIndex;
            int end = style.WindowMarginsY == MotifVector.Zero
                ? Math.Min(rows.Count, nav.FirstVisibleIndex + nav.VisibleItemCount) : rows.Count;
            for (int index = first; index < end; index++)
            {
                if (Active && index == nav.SelectedIndex) continue;
                Draw(index, active: false);
            }
            if (Active && nav.SelectedIndex >= first && nav.SelectedIndex < end) Draw(nav.SelectedIndex, active: true);

            void Draw(int index, bool active)
            {
                var row = rows[index];
                if (row.IsSpacer) return;
                bool page = row.Id == "page" && side == 2 && menu.configuration.Players > 2;
                string label = page ? menu.theme.Page : row.Label;
                if (style.UppercaseItems) label = label.ToUpperInvariant();
                var point = origin + index * style.ItemSpacing - new MotifVector(0, (float)nav.ScrollOffset);
                Caption(label, active ? style.ActiveItem : style.Item, point);

                if (row.Id is "configall" or "page")
                {
                    string info = row.Id == "configall" ? menu.theme.ConfigureHint(Profile)
                        : page ? menu.theme.PageHint : menu.theme.EscapeHint;
                    Caption(info, active ? menu.theme.ActiveInfo : menu.theme.Info, point);
                    return;
                }
                string binding = row.Id == "rumble" ? menu.theme.RumbleValue(menu.configuration.Rumble(Profile))
                    : active && menu.capture == CaptureMode.Single ? menu.theme.PressKey
                    : menu.configuration.Read(Profile, row.Id);
                var valueStyle = menu.configuration.HasConflict(Profile, binding) ? menu.theme.ConflictValue
                    : active ? style.ActiveValue : style.Value;
                Caption(binding, valueStyle, point);
            }

            void Caption(string content, ScreenpackTextStyle properties, MotifVector point)
            {
                if (properties.Layer != layer || content.Length == 0) return;
                var viewport = new GodotScreenpackViewport(menu.surface.Size, properties.LocalSize);
                text.Draw(canvas, properties, content, viewport.At(ToGodot(point)) - clip, viewport.Scale);
            }
        }

        private static Vector2 ToGodot(MotifVector value) => new(value.X, value.Y);
    }
}
