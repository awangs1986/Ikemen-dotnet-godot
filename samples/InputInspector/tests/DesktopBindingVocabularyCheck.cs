using System;
using System.IO;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class DesktopBindingVocabularyCheck : Node
{
    private readonly record struct Binding(string Name, string Control, string Location, int Sign);

    public override void _Ready()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            string root = args[0];
            var matrix = JsonSerializer.Deserialize<Binding[][]>(File.ReadAllBytes(args[1]))!;
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", plan => plan);
            string config = Path.Combine(root, "save", "config.ini");
            string initial = File.ReadAllText(config);
            int keyboard = 0, pad = 0;
            foreach (var binding in matrix[0])
            {
                var value = (Key)Enum.Parse(typeof(Key), binding.Control);
                var location = (KeyLocation)Enum.Parse(typeof(KeyLocation), binding.Location);
                var first = Open(binding.Name, "Not used", padName: "Not used");
                using var key = new InputEventKey { Keycode = value, PhysicalKeycode = value, Location = location, Pressed = true };
                Check(first.MatchesPress(1, key, InputBits.A) && !first.MatchesPress(2, key, InputBits.A), binding.Name);
                if (location != KeyLocation.Unspecified)
                {
                    key.Location = location == KeyLocation.Left ? KeyLocation.Right : KeyLocation.Left;
                    Check(!first.MatchesPress(1, key, InputBits.A), binding.Name + " wrong side");
                    key.Location = location;
                }
                Emit(key);
                Check(HasA(first, 1) && !HasA(first, 2), binding.Name + " held");
                key.Pressed = false;
                Emit(key);
                Check(!HasA(first, 1), binding.Name + " released");
                keyboard++;
            }

            foreach (var binding in matrix[1])
            {
                var first = Open("Not used", "Not used", binding.Name);
                if (binding.Sign == 0)
                {
                    var button = (JoyButton)Enum.Parse(typeof(JoyButton), binding.Control);
                    using var sample = new InputEventJoypadButton { Device = 3, ButtonIndex = button, Pressed = true };
                    Check(first.MatchesPress(1, sample, InputBits.A) && !first.MatchesPress(2, sample, InputBits.A), binding.Name);
                    Emit(sample);
                    Check(HasA(first, 1) && !HasA(first, 2), binding.Name + " held");
                    sample.Pressed = false;
                    Emit(sample);
                }
                else
                {
                    var axis = (JoyAxis)Enum.Parse(typeof(JoyAxis), binding.Control);
                    using var sample = new InputEventJoypadMotion { Device = 3, Axis = axis };
                    sample.AxisValue = binding.Sign * .49f;
                    Emit(sample);
                    Check(!HasA(first, 1), binding.Name + " below threshold");
                    sample.AxisValue = binding.Sign * .80f;
                    Check(first.MatchesPress(1, sample, InputBits.A) && !first.MatchesPress(2, sample, InputBits.A), binding.Name);
                    Emit(sample);
                    Check(HasA(first, 1) && !HasA(first, 2), binding.Name + " above threshold");
                    sample.AxisValue = 0;
                    Emit(sample);
                }
                Check(!HasA(first, 1), binding.Name + " neutral/reset");
                pad++;
            }

            var boundary = Open("KP_EQUALS", "EQUALS", "Not used", saveAndReload: true);
            using var equal = new InputEventKey { Keycode = Key.Equal, PhysicalKeycode = Key.Equal, Pressed = true };
            Check(!boundary.MatchesPress(1, equal, InputBits.A) && boundary.MatchesPress(2, equal, InputBits.A),
                "do not alias unsupported KP_EQUALS to ordinary EQUALS");
            Emit(equal);
            Check(!HasA(boundary, 1) && HasA(boundary, 2), "ordinary equal held");
            equal.Pressed = false;
            Emit(equal);
            var disabled = Open("Z", "Not used", "Not used"); // Go tokens use lowercase for alphabetic keys.
            using var z = new InputEventKey { Keycode = Key.Z, PhysicalKeycode = Key.Z, Pressed = true };
            Check(!disabled.MatchesPress(1, z, InputBits.A), "invalid uppercase Z absent");
            GD.Print($"PASS normalized binding routes: {keyboard} keyboard and {pad} controller; KP_EQUALS preserved but unsupported");
            GetTree().Quit();

            GodotInputSource Open(string firstKey, string secondKey, string padName, bool saveAndReload = false)
            {
                File.WriteAllText(config, initial + $"\n[Keys_P1]\na = {firstKey}\n[Keys_P2]\na = {secondKey}\n" +
                    $"[Joystick_P1]\nJoystick = 3\na = {padName}\n[Joystick_P2]\nJoystick = 4\na = {padName}\n");
                var startup = modes.Open(root, [], persist: false);
                if (saveAndReload)
                {
                    startup.Configuration.Save(config);
                    startup = modes.Open(root, [], persist: false);
                    Check(startup.Configuration.GetValue("Keys_P1", "a") == firstKey, "unsupported binding preserved");
                }
                return DefaultInputBindings.CreateSource(startup);
            }
        }
        catch (Exception exception)
        {
            GD.PrintErr(exception.ToString());
            GetTree().Quit(1);
        }
    }

    private static void Emit(InputEvent input)
    {
        using var sample = (InputEvent)input.Duplicate();
        GodotInputSource.ObserveKeyboard(sample);
        Input.ParseInputEvent(sample);
        Input.FlushBufferedEvents();
    }

    private static bool HasA(GodotInputSource source, int player) =>
        (source.SamplePlayer(player).Buttons & InputBits.A) != 0;

    private static void Check(bool result, string label)
    {
        if (!result) throw new InvalidOperationException("Input binding differs: " + label);
    }
}
