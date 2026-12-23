using System;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class DesktopKeyboardProfileCheck : Node
{
    public override async void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            bool remapped = args.Contains("--remapped");
            var defaultRoot = remapped ? args[3] : args[1];
            var customRoot = remapped ? args[1] : args[3];
            CheckProfiles(defaultRoot, customRoot);
            CheckCooperativeProfiles(defaultRoot, customRoot);
            CheckProfileDefaults(customRoot);
            CheckDeviceConflicts(customRoot);
            CheckKeyboardDevice(defaultRoot);
            CheckMenuStick(customRoot);
            CheckDefaultStickBoundary(defaultRoot);
            CheckControllerTable(defaultRoot);

            AddChild(GD.Load<PackedScene>("res://DesktopGame.tscn").Instantiate());
            await CheckFocus("Initial");
            int pad = remapped ? 3 : 0;
            await Tilt(pad, .85f);
            await CheckFocus("Workshop");
            await Tilt(pad, -.85f);
            await CheckFocus("Initial");
            await Press(remapped ? Key.Down : Key.Kp2);
            await CheckFocus("Initial");
            await Press(remapped ? Key.Kp2 : Key.Down);
            await CheckFocus("Workshop");
            await Press(remapped ? Key.Z : Key.V);
            await CheckFocus("Workshop");
            await Press(remapped ? Key.V : Key.Z);
            await CheckFocus("Game Settings");
            GD.Print($"PASS original keyboard profile, cooperative controllers, sided modifiers and {(remapped ? "remapped" : "default")} native title commands");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error.ToString());
            GetTree().Quit(1);
        }
    }

    private static void CheckProfiles(string defaultRoot, string customRoot)
    {
        var modes = new DesktopGameModes<GodotInputSource>();
        modes.Register("external/script/main.lua", DefaultInputBindings.CreateSource);
        var vanilla = modes.Open(defaultRoot, [], persist: false);
        var custom = modes.Open(customRoot, [], persist: false);
        Check(Key.Z, InputBits.A, InputBits.None);
        Check(Key.X, InputBits.B, InputBits.None);
        Check(Key.C, InputBits.C, InputBits.None);
        Check(Key.Right, InputBits.Right, InputBits.None);
        Check(Key.J, InputBits.None, InputBits.Left);
        Check(Key.K, InputBits.None, InputBits.Down);
        Check(Key.L, InputBits.None, InputBits.Right);
        Check(Key.F, InputBits.None, InputBits.A);
        Check(Key.V, InputBits.None, InputBits.None, InputBits.A);
        Check(Key.N, InputBits.None, InputBits.None, InputBits.None, InputBits.A);
        Check(Key.Apostrophe, InputBits.None, InputBits.None, InputBits.Left);
        Check(Key.Semicolon, InputBits.None, InputBits.None, InputBits.Right);
        Check(Key.Bracketleft, InputBits.None, InputBits.D);
        Check(Key.Backslash, InputBits.None, InputBits.None, InputBits.W);
        Check(Key.Quoteleft, InputBits.None, InputBits.None, InputBits.Y);
        Check(Key.KpAdd, InputBits.None, InputBits.None, InputBits.Z);
        Check(Key.KpEnter, InputBits.None, InputBits.None, InputBits.D);
        Check(Key.F24, InputBits.None, InputBits.None, InputBits.None, InputBits.Right);

        Send(Key.Shift, pressed: true, KeyLocation.Left, track: true);
        EqualBits(vanilla, InputBits.None, InputBits.None, "left Shift must not trigger the default right Shift");
        EqualBits(custom, InputBits.S, InputBits.None, "configured left Shift");
        Send(Key.Shift, pressed: true, KeyLocation.Right, track: true);
        EqualBits(vanilla, InputBits.None, InputBits.S, "default P2 right Shift");
        EqualBits(custom, InputBits.S, InputBits.None, "left and right Shift are independent");
        Send(Key.Shift, pressed: false, KeyLocation.Right, track: true);
        EqualBits(custom, InputBits.S, InputBits.None, "releasing right Shift leaves left Shift held");
        Send(Key.Shift, pressed: false, KeyLocation.Left, track: true);
        EqualBits(custom, InputBits.None, InputBits.None, "both modifiers released");

        Send(Key.V, pressed: true);
        var late = modes.Open(customRoot, [], persist: false);
        EqualBits(late, InputBits.A, InputBits.None, "newly loaded remap reads the already-held key");
        EqualBits(vanilla, InputBits.None, InputBits.None, "another profile is unchanged by the newer one");
        Send(Key.V, pressed: false);

        return;

        void Check(Key key, InputBits first, InputBits second, InputBits custom1 = InputBits.None, InputBits custom2 = InputBits.None)
        {
            Send(key, pressed: true);
            EqualBits(vanilla, first, second, $"default {key}");
            EqualBits(custom, custom1, custom2, $"remapped {key}");
            Send(key, pressed: false);
        }
    }

    private static void CheckCooperativeProfiles(string defaultRoot, string customRoot)
    {
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", plan => plan);
        var plan = modes.Open(customRoot, [], persist: false);
        var vanilla = DefaultInputBindings.CreateSource(modes.Open(defaultRoot, [], persist: false));
        var custom = DefaultInputBindings.CreateSource(plan);
        var noJoy = DefaultInputBindings.CreateSource(modes.Open(customRoot, ["-nojoy"], persist: false));
        if (vanilla.PlayerCount != 4 || custom.PlayerCount != 4)
            throw new Exception("The desktop source must expose all four stock input profiles.");

        using var third = new InputEventKey { Keycode = Key.U, PhysicalKeycode = Key.U, Pressed = true };
        using var fourth = new InputEventKey { Keycode = Key.O, PhysicalKeycode = Key.O, Pressed = true };
        using var second = new InputEventKey { Keycode = Key.N, PhysicalKeycode = Key.N, Pressed = true };
        if (!custom.MatchesPress(3, third, InputBits.A) || !custom.MatchesPress(4, fourth, InputBits.A))
            throw new Exception("Authored keyboard confirms must reach cooperative controllers 3 and 4.");
        if (vanilla.MatchesPress(3, third, InputBits.A) || vanilla.MatchesPress(4, fourth, InputBits.A)
            || custom.MatchesPress(3, fourth, InputBits.A) || custom.MatchesPress(4, third, InputBits.A)
            || custom.MatchesPress(0, second, InputBits.A) || custom.MatchesPress(5, second, InputBits.A))
            throw new Exception("Cooperative confirms must stay with their own configured controller.");

        if (!custom.MatchesAnyPress(third, InputBits.A) || !custom.MatchesAnyPress(fourth, InputBits.A)
            || custom.MatchesPress(third, InputBits.A) || custom.MatchesPress(fourth, InputBits.A))
            throw new Exception("Only the all-player command matcher should include cooperative controllers 3 and 4.");

        Send(Key.U, pressed: true);
        Send(Key.O, pressed: true);
        if (custom.SamplePlayer(3) != (InputBits.A, default) || custom.SamplePlayer(4) != (InputBits.A, default)
            || custom.SamplePlayer(5) != default)
            throw new Exception("Held keys must sample for both cooperative controllers without leaking to unavailable slots.");
        EqualBits(custom, InputBits.None, InputBits.None, "cooperative keys on the two-player API");
        EqualBits(vanilla, InputBits.None, InputBits.None, "cooperative keys on a separate stock source");
        Send(Key.U, pressed: false);
        Send(Key.O, pressed: false);

        using var button = new InputEventJoypadButton { Device = 6, ButtonIndex = JoyButton.Y, Pressed = true };
        if (!custom.MatchesPress(4, button, InputBits.A) || custom.MatchesPress(3, button, InputBits.A))
            throw new Exception("An authored joystick button must reach its own cooperative controller.");

        CheckStick(.61f, expected: false);
        CheckStick(.75f, expected: true);
        CheckStick(.9f, expected: false);
        CheckStick(0, expected: false);
        CheckStick(.75f, expected: true);

        using var stick = new InputEventJoypadMotion { Device = 4, Axis = JoyAxis.LeftX, AxisValue = .75f };
        Input.ParseInputEvent(stick);
        Input.ParseInputEvent(button);
        Input.FlushBufferedEvents();
        var thirdPad = custom.SamplePlayer(3);
        var fourthPad = custom.SamplePlayer(4);
        if (thirdPad != (InputBits.Right, new PlayerAnalogInput(95, 0, 0, 0, 0, 0))
            || fourthPad != (InputBits.A, default)
            || noJoy.SamplePlayer(3) != default || noJoy.SamplePlayer(4) != default)
            throw new Exception($"Gamepad sample mismatch: controller 3 {thirdPad}, controller 4 {fourthPad}, "
                + $"disabled controllers {noJoy.SamplePlayer(3)}/{noJoy.SamplePlayer(4)}.");
        using var center = new InputEventJoypadMotion { Device = 4, Axis = JoyAxis.LeftX, AxisValue = 0 };
        using var release = new InputEventJoypadButton { Device = 6, ButtonIndex = JoyButton.Y, Pressed = false };
        Input.ParseInputEvent(center);
        Input.ParseInputEvent(release);
        Input.FlushBufferedEvents();
        if (custom.SamplePlayer(3) != default || custom.SamplePlayer(4) != default)
            throw new Exception("Releasing the gamepads must clear the cooperative samples.");

        var keyboard = new DesktopKeyboardConfiguration(plan, new ScreenpackKeyboardMenu(plan, "Key Config"));
        keyboard.Assign(4, "a", "F15");
        DefaultInputBindings.RefreshDesktop(custom, plan);
        using var changed = new InputEventKey { Keycode = Key.F15, PhysicalKeycode = Key.F15, Pressed = true };
        if (custom.MatchesPress(4, fourth, InputBits.A) || !custom.MatchesPress(4, changed, InputBits.A)
            || !custom.MatchesPress(3, third, InputBits.A))
            throw new Exception("Refreshing the input editor must update controller 4 without changing controller 3.");

        void CheckStick(float value, bool expected)
        {
            using var motion = new InputEventJoypadMotion { Device = 4, Axis = JoyAxis.LeftX, AxisValue = value };
            custom.ObserveController(motion);
            if (custom.MatchesPress(3, motion, InputBits.Right) != expected ||
                custom.MatchesPress(4, motion, InputBits.Right))
                throw new Exception($"A right stick press at {value} must reach only controller 3 at its threshold crossing.");
        }
    }

    private static void CheckProfileDefaults(string customRoot)
    {
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", plan => plan);
        var plan = modes.Open(customRoot, [], persist: false);
        var devices = DefaultInputBindings.CreateSource(plan);
        using var old = new InputEventJoypadButton { Device = 3, ButtonIndex = JoyButton.B, Pressed = true };
        using var reset = new InputEventJoypadButton { Device = 0, ButtonIndex = JoyButton.A, Pressed = true };
        if (!devices.MatchesPress(1, old, InputBits.A) || devices.MatchesPress(1, reset, InputBits.A))
            throw new Exception("The profile did not load its authored controller device and button.");

        var joystick = new ScreenpackKeyboardMenu(plan, "Joystick Config", joystick: true);
        var keyboard = new ScreenpackKeyboardMenu(plan, "Key Config");
        var editor = new DesktopKeyboardConfiguration(plan, joystick);
        if (joystick.Menu.Items.Single(row => row.Id == "rumble").Label != "Vibration" ||
            keyboard.Menu.Items.Any(row => row.Id == "rumble") || editor.Device(1) != 3 ||
            !editor.HasConflicts(1) || editor.HasConflicts(2))
            throw new Exception("Joystick rows, device or per-device conflict detection differ.");

        editor.Assign(1, "c", "B");
        editor.ToggleRumble(1);
        editor.UpdateGuid(1, "030000005e0400008e02000014010000");
        DefaultInputBindings.RefreshDesktop(devices, plan);
        if (devices.MatchesPress(1, old, InputBits.A | InputBits.B) || !devices.MatchesPress(1, old, InputBits.C)
            || editor.Read(1, "a") != "Unbound" || editor.Read(2, "b") != "B" || editor.Rumble(1))
            throw new Exception("Joystick assignment did not update only its profile, including duplicates and rumble.");

        editor.Restore(1);
        if (editor.Read(1, "a") != "B" || editor.Read(1, "c") != "RT" ||
            plan.Configuration.GetValue("Joystick_P1", "GUID") != "" || editor.Rumble(1))
            throw new Exception("Cancel did not restore the entry bindings and GUID while retaining the separate rumble setting.");

        DesktopInputDefaults.Apply(plan);
        DefaultInputBindings.RefreshDesktop(devices, plan);
        if (devices.MatchesPress(1, old, InputBits.A) || !devices.MatchesPress(1, reset, InputBits.A))
            throw new Exception("Input Defaults did not update the active mapped controller.");
        if (plan.Configuration.GetValue("Keys_P2", "w") != "Unbound" ||
            plan.Configuration.GetValue("Joystick_P1", "w") != "Unbound" ||
            plan.Configuration.JoypadRumbleProfile(1) != (0, false))
            throw new Exception("Default reset did not apply the theme unbind sentinel or clear rumble.");

        AssertTrigger(.49f, expected: false);
        AssertTrigger(.75f, expected: true);
        AssertTrigger(.9f, expected: false);
        AssertTrigger(0, expected: false);
        AssertTrigger(1, expected: true);

        void AssertTrigger(float value, bool expected)
        {
            using var input = new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.TriggerRight, AxisValue = value };
            devices.ObserveController(input);
            if (devices.MatchesPress(1, input, InputBits.C) != expected)
                throw new Exception($"Default RT mapping at axis {value} expected {expected}.");
        }
    }

    private static void CheckKeyboardDevice(string root)
    {
        // input.go GetKeyboardState: non-negative Joy marks a non-keyboard
        // profile. Check the signed host-width value, not the narrowed low bits.
        const string relative = "save/keyboard-joy.ini";
        var config = Path.Combine(root, relative);
        string original = File.ReadAllText(Path.Combine(root, "save/config.ini"));
        var modes = new DesktopGameModes<GodotInputSource>();
        modes.Register("external/script/main.lua", DefaultInputBindings.CreateSource);
        using var key = new InputEventKey { Keycode = Key.F16, PhysicalKeycode = Key.F16, Pressed = true };
        foreach (var (value, enabled) in new[] {
            ("", true), ("invalid", true), ("-01", true), ("-2", true), ("-4294967296", true),
            ("0", false), ("+1", false), ("12", false), ("4294967295", false) })
        {
            string joy = value.Length == 0 ? "" : $"Joystick = {value}\n";
            File.WriteAllText(config, original + $"\n[Keys_P1]\n{joy}a = F16\n[Keys_P2]\nJoystick = -1\na = F16\n");
            var source = modes.Open(root, ["-config", relative, "-nojoy"], persist: false);
            Send(Key.F16, true);
            try
            {
                for (int p = 1; p <= 2; p++)
                {
                    bool expected = p == 2 || enabled;
                    if (source.MatchesPress(p, key, InputBits.A) != expected ||
                        ((source.SamplePlayer(p).Buttons & InputBits.A) != 0) != expected ||
                        ((source.SampleMenuPlayer(p).Buttons & InputBits.A) != 0) != expected)
                        throw new Exception($"Unexpected keyboard route for slot {p}, Keys_P1.Joystick = '{value}'.");
                }
            }
            finally { Send(Key.F16, false); }
        }
        GD.Print("PASS keyboard Joy sign, wide device values, absent/invalid fallback and peer isolation");
    }

    private static void CheckDeviceConflicts(string root)
    {
        const string isolatedConfig = "save/conflict-devices.ini";
        string path = Path.Combine(root, isolatedConfig);
        File.WriteAllText(path, File.ReadAllText(Path.Combine(root, "save/config.ini")) + """

            [Joystick P1]
            Joystick = +03
            a = LB
            z = Unbound
            d = Unbound
            [Joystick_P2]
            Joystick = 003
            a = B
            b = Not used
            z = LB
            d = Unbound
            [Joystick P3]
            Joystick = 4
            a = LB
            z = Unbound
            d = Unbound
            [Joystick_P4]
            Joystick = 6
            [Keys P1]
            Joystick = -01
            x = F17
            [Keys P2]
            Joystick = -1
            x = F17
            """);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", plan => plan);
        var plan = modes.Open(root, ["-config", isolatedConfig], persist: false);
        var editor = new DesktopKeyboardConfiguration(plan, new ScreenpackKeyboardMenu(plan, "Joystick", joystick: true));
        var keys = new DesktopKeyboardConfiguration(plan, new ScreenpackKeyboardMenu(plan, "Keyboard"));
        if (editor.Device(1) != 3 || editor.Device(2) != 3 || editor.Device(3) != 4
            || !editor.HasConflict(1, "LB") || !editor.HasConflict(2, "LB") || editor.HasConflict(3, "LB")
            || !keys.HasConflict(1, "F17") || !keys.HasConflict(2, "F17"))
            throw new Exception($"Conflict groups must use the effective integer joystick index. " +
                $"Devices: {editor.Device(1)},{editor.Device(2)},{editor.Device(3)}. " +
                $"Pad: {editor.HasConflict(1, "LB")},{editor.HasConflict(2, "LB")},{editor.HasConflict(3, "LB")}. " +
                $"Keys: {keys.HasConflict(1, "F17")},{keys.HasConflict(2, "F17")}. " +
                $"Bindings: {editor.Read(1, "a")},{editor.Read(2, "z")},{editor.Read(3, "a")};" +
                $"{keys.Read(1, "x")},{keys.Read(2, "x")}. FirstRun: {plan.IsFirstRun}.");

        var source = DefaultInputBindings.CreateSource(plan);
        using var leftShoulder = new InputEventJoypadButton { Device = 3, ButtonIndex = JoyButton.LeftShoulder, Pressed = true };
        if (!source.MatchesPress(1, leftShoulder, InputBits.A) || !source.MatchesPress(2, leftShoulder, InputBits.Z)
            || source.MatchesPress(3, leftShoulder, InputBits.A))
            throw new Exception("The same device event must see both compiled bindings only on its two slots.");
        editor.Assign(2, "z", null);
        if (editor.HasConflict(1, "LB") || editor.HasConflict(2, "LB") || editor.HasConflict(1, "Unbound"))
            throw new Exception("Unbinding one slot must clear the shared conflict without counting the unbound token.");
        editor.Restore(2);
        if (editor.Read(2, "z") != "LB" || !editor.HasConflict(1, "LB"))
            throw new Exception("Restoring one slot must restore the shared conflict.");

        editor.Assign(2, "z", null);
        plan.Configuration.Save(path);
        var restarted = modes.Open(root, ["-config", isolatedConfig], persist: false);
        var reopened = new DesktopKeyboardConfiguration(restarted, new ScreenpackKeyboardMenu(restarted, "Joystick", joystick: true));
        var newSource = DefaultInputBindings.CreateSource(restarted);
        if (reopened.Device(2) != 3 || reopened.Read(2, "z") != "Unbound" || reopened.HasConflict(1, "LB")
            || !newSource.MatchesPress(1, leftShoulder, InputBits.A) || newSource.MatchesPress(2, leftShoulder, InputBits.Z))
            throw new Exception("Saved remap must survive restart without changing the device or the other slot.");

        GD.Print("PASS numeric device aliases, shared conflicts, independent pad, unbind, restore and save/reload");
    }

    private static void CheckMenuStick(string customRoot)
    {
        var modes = new DesktopGameModes<GodotInputSource>();
        modes.Register("external/script/main.lua", DefaultInputBindings.CreateSource);
        var source = modes.Open(customRoot, [], persist: false);
        var disabled = modes.Open(customRoot, ["-nojoy"], persist: false);
        // Controller 4 uses a D-pad for directions, and a .65 LS threshold.
        Check(JoyAxis.LeftY, -.65f, InputBits.None, InputBits.None);
        Check(JoyAxis.LeftY, -.66f, InputBits.Up, InputBits.Up);
        Check(JoyAxis.LeftY, -.99f, InputBits.Up, InputBits.None);
        Check(JoyAxis.LeftY, .80f, InputBits.Down, InputBits.Down);
        Check(JoyAxis.LeftX, .80f, InputBits.Down | InputBits.Right, InputBits.Right);
        Check(JoyAxis.RightX, .80f, InputBits.Down | InputBits.Right, InputBits.None);
        Check(JoyAxis.LeftY, 0f, InputBits.Right, InputBits.None);
        Check(JoyAxis.LeftX, 0f, InputBits.None, InputBits.None);
        Check(JoyAxis.RightX, 0f, InputBits.None, InputBits.None);
        GD.Print("PASS unbound left stick navigates menus without injecting battle directions");

        void Check(JoyAxis axis, float value, InputBits held, InputBits edge)
        {
            const InputBits directions = InputBits.Up | InputBits.Down | InputBits.Left | InputBits.Right;
            using var input = new InputEventJoypadMotion { Device = 6, Axis = axis, AxisValue = value };
            source.ObserveController(input);
            disabled.ObserveController(input);
            foreach (var direction in new[] { InputBits.Up, InputBits.Down, InputBits.Left, InputBits.Right })
            {
                if (source.MatchesPress(4, input, direction) != ((edge & direction) != 0)
                    || source.MatchesPress(3, input, direction) || disabled.MatchesPress(4, input, direction))
                    throw new Exception($"Menu stick edge mismatch on {axis}={value}, {direction}; expected {edge}.");
            }
            Input.ParseInputEvent(input);
            Input.FlushBufferedEvents();
            var menu = source.SampleMenuPlayer(4);
            var battle = source.SamplePlayer(4);
            if ((menu.Buttons & directions) != held || (battle.Buttons & directions) != InputBits.None
                || menu.Analog != battle.Analog || disabled.SampleMenuPlayer(4) != default
                || source.SampleMenuPlayer(3).Buttons != InputBits.None)
                throw new Exception($"Menu/battle stick sample mismatch on {axis}={value}: menu {menu}, battle {battle}.");
        }
    }

    private static void CheckControllerTable(string root)
    {
        const string config = "save/controller-table.ini";
        string path = Path.Combine(root, config);
        File.WriteAllText(path, File.ReadAllText(Path.Combine(root, "save/config.ini")) + """

            [Joystick_P1]
            Joystick = 11
            [Joystick_P2]
            Joystick = 12
            [Joystick_P3]
            Joystick = 4294967307
            [Joystick_P4]
            Joystick = -1
            [Keys_P2]
            a = F17
            """);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("external/script/main.lua", plan => plan);
        var plan = modes.Open(root, ["-config", config], persist: false);
        var source = DefaultInputBindings.CreateSource(plan);
        var disabled = DefaultInputBindings.CreateSource(modes.Open(root, ["-config", config, "-nojoy"], persist: false));
        Check(12);
        Check(11);
        Send(Key.F17, pressed: true);
        if (source.SamplePlayer(2).Buttons != InputBits.A || disabled.SampleMenuPlayer(2).Buttons != InputBits.A)
            throw new Exception("Rejecting a controller index must not disable its keyboard profile.");
        Send(Key.F17, pressed: false);

        plan.Configuration.Save(path);
        var reopened = modes.Open(root, ["-config", config], persist: false);
        var editor = new DesktopKeyboardConfiguration(reopened, new ScreenpackKeyboardMenu(reopened, "Joystick", joystick: true));
        if (editor.Device(2) != 12 || reopened.Configuration.GetValue("Joystick_P3", "Joystick") != "4294967307" ||
            reopened.Configuration.GetValue("Joystick_P4", "Joystick") != "-1")
            throw new Exception("Input bounds must not clamp or delete the saved controller selection.");
        source = DefaultInputBindings.CreateSource(reopened);
        Check(11);
        Check(12);
        GD.Print("PASS controller slot 11, rejected 12/wide alias, keyboard, nojoy and reload");

        void Check(int device)
        {
            using var button = new InputEventJoypadButton { Device = device, ButtonIndex = JoyButton.A, Pressed = true };
            using var motion = new InputEventJoypadMotion { Device = device, Axis = JoyAxis.LeftX, AxisValue = .75f };
            source.ObserveController(motion);
            Input.ParseInputEvent(button);
            Input.ParseInputEvent(motion);
            Input.FlushBufferedEvents();
            for (int player = 1; player <= 4; player++)
            {
                bool active = device == 11 && player == 1;
                var analog = active ? new PlayerAnalogInput(95, 0, 0, 0, 0, 0) : default;
                if (source.MatchesPress(player, button, InputBits.A) != active ||
                    source.MatchesPress(player, motion, InputBits.Right) != active ||
                    source.SamplePlayer(player) != (active ? InputBits.A : InputBits.None, analog) ||
                    source.SampleMenuPlayer(player) != (active ? InputBits.A | InputBits.Right : InputBits.None, analog) ||
                    disabled.SamplePlayer(player) != default || disabled.SampleMenuPlayer(player) != default)
                    throw new Exception($"Controller table mismatch for joystick {device}, player {player}.");
            }
            using var release = new InputEventJoypadButton { Device = device, ButtonIndex = JoyButton.A, Pressed = false };
            using var center = new InputEventJoypadMotion { Device = device, Axis = JoyAxis.LeftX, AxisValue = 0 };
            source.ObserveController(center);
            Input.ParseInputEvent(release);
            Input.ParseInputEvent(center);
            Input.FlushBufferedEvents();
        }
    }

    private static void CheckDefaultStickBoundary(string game)
    {
        var modes = new DesktopGameModes<GodotInputSource>();
        modes.Register("external/script/main.lua", DefaultInputBindings.CreateSource);
        var source = modes.Open(game, [], persist: false);
        Check(.5f, 63, InputBits.None);
        Check(.51f, 64, InputBits.Right);
        Check(-.5f, -64, InputBits.None);
        Check(-.51f, -65, InputBits.Left);
        Check(0f, 0, InputBits.None);
        GD.Print("PASS stock 0.5 stick threshold: -64/+63 neutral, -65/+64 active");

        void Check(float value, sbyte expectedByte, InputBits expectedMenu)
        {
            using var motion = new InputEventJoypadMotion { Device = 0, Axis = JoyAxis.LeftX, AxisValue = value };
            source.ObserveController(motion);
            if (source.MatchesPress(1, motion, InputBits.Left | InputBits.Right) != (expectedMenu != InputBits.None))
                throw new Exception($"Unexpected menu event at signed byte {expectedByte}.");
            Input.ParseInputEvent(motion);
            Input.FlushBufferedEvents();
            var buttons = source.SampleMenu(99);
            var battle = source.Sample(99);
            if (buttons.Player1 != expectedMenu || buttons.Player2 != InputBits.None
                || battle.Player1 != InputBits.None || battle.Player2 != InputBits.None
                || buttons.Analog1.LeftX != expectedByte || buttons.Analog1 != battle.Analog1
                || buttons.Analog2 != default || battle.Analog2 != default)
                throw new Exception($"Unexpected menu/battle or controller split at byte {expectedByte}.");
        }
    }

    private static void EqualBits(GodotInputSource source, InputBits p1, InputBits p2, string label)
    {
        var sampled = source.Sample(0);
        if (sampled.Player1 != p1 || sampled.Player2 != p2)
            throw new Exception($"{label}: expected {p1}/{p2}, got {sampled.Player1}/{sampled.Player2}");
    }

    private async Task Tilt(int device, float value)
    {
        Send(value);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Send(0f);

        void Send(float axisValue)
        {
            using var motion = new InputEventJoypadMotion { Device = device, Axis = JoyAxis.LeftY, AxisValue = axisValue };
            Input.ParseInputEvent(motion);
            Input.FlushBufferedEvents();
        }
    }

    private async Task Press(Key key)
    {
        Send(key, pressed: true);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        Send(key, pressed: false);
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private async Task CheckFocus(string expected)
    {
        for (int tick = 0; tick < 50; tick++)
        {
            if ((GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text == expected) return;
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        throw new Exception($"Expected menu focus {expected}, got {(GetNode<DesktopGame>("DesktopGame").GameViewport?.GuiGetFocusOwner() as Button)?.Text}.");
    }

    private static void Send(Key key, bool pressed, KeyLocation location = KeyLocation.Unspecified, bool track = false)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Location = location, Pressed = pressed };
        if (track) GodotInputSource.ObserveKeyboard(input);
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }
}
