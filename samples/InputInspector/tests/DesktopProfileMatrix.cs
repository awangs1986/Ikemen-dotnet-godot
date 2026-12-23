using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

/// <summary>Normalized key/button/axis observations only, in an isolated headless fixture.</summary>
public partial class DesktopProfileMatrix : Node
{
    private sealed record Event(string Kind, string Code, int Device, int Value, string Location);
    private sealed record Case(string Label, string Config, bool NoJoy, Event[][] Ticks);

    public override void _Ready()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (DisplayServer.GetName() != "headless" || args.Length is not (3 or 5) ||
                Input.GetConnectedJoypads().Count != 0 || !File.Exists(Path.Combine(args[0], ".input-fixture")))
                throw new InvalidOperationException("Expected a separate CPU fixture and no hardware.");
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", startup => startup);
            string config = Path.Combine(args[0], "save", "config.ini");
            string original = File.ReadAllText(config);
            var cases = JsonSerializer.Deserialize<Case[]>(File.ReadAllBytes(args[1]))!;
            using var output = new StreamWriter(new FileStream(args[2], FileMode.CreateNew, System.IO.FileAccess.Write));
            int count = 0;
            try
            {
                foreach (var c in cases)
                {
                    string? saved = args.Length == 5
                        ? Path.Combine(args[4], count.ToString(System.Globalization.CultureInfo.InvariantCulture) + ".ini")
                        : null;
                    bool restart = saved != null && args[3] == "restart";
                    File.WriteAllText(config, restart ? File.ReadAllText(saved!) : original + "\n" + c.Config);
                    var startup = modes.Open(args[0], c.NoJoy ? ["-nojoy"] : [], persist: false);
                    if (saved is not null && !restart)
                    {
                        if (args[3] != "save" || File.Exists(saved)) throw new IOException("Fresh save fixture required");
                        startup.Configuration.Save(saved);
                    }
                    var input = DefaultInputBindings.CreateSource(startup);
                    if (input.PlayerCount != 4 || startup.JoystickEnabled == c.NoJoy)
                        throw new InvalidOperationException(c.Label + ": unexpected startup result");
                    int[] bits = new int[4], menu = new int[4];
                    var axes = new sbyte[4][];
                    int tick = 0;
                    foreach (var actions in c.Ticks)
                    {
                        int[] edge = new int[4];
                        foreach (var action in actions)
                        {
                            using InputEvent e = MakeEvent(action);
                            GodotInputSource.ObserveKeyboard(e);
                            input.ObserveController(e);
                            if (e is InputEventKey)
                                for (int i = 0; i < 4; i++)
                                    for (int j = 0; j < 14; j++)
                                        if (input.MatchesPress(i + 1, e, (InputBits)(1 << j))) edge[i] |= 1 << j;
                            Input.ParseInputEvent(e);
                            Input.FlushBufferedEvents();
                        }
                        for (int i = 0; i < 4; i++)
                        {
                            var sample = input.SamplePlayer(i + 1);
                            var ui = input.SampleMenuPlayer(i + 1);
                            if (ui.Analog != sample.Analog) throw new InvalidOperationException("Axis mutation");
                            bits[i] = (int)sample.Buttons;
                            menu[i] = (int)ui.Buttons;
                            var a = sample.Analog;
                            axes[i] = [a.LeftX, a.LeftY, a.RightX, a.RightY, a.LeftTrigger, a.RightTrigger];
                        }
                        if (input.SamplePlayer(0) != default || input.SamplePlayer(5) != default)
                            throw new InvalidOperationException("Out-of-range input");
                        output.WriteLine(JsonSerializer.Serialize(new { c.Label, Tick = tick++, Bits = bits, Menu = menu, Axes = axes, Edge = edge }));
                        count++;
                    }
                    if (bits.Any(n => n != 0) || menu.Any(n => n != 0) || axes.Any(a => a.Any(v => v != 0)))
                        throw new InvalidOperationException(c.Label + ": state leaked across fixtures");
                }
            }
            finally
            {
                File.WriteAllText(config, original);
                GodotInputSource.ReleaseKeyboardModifiers();
            }
            GD.Print($"OBSERVED {cases.Length} input profiles, {count} ticks, four players; no verdict.");
            GetTree().Quit();
        }
        catch (Exception ex)
        {
            GD.PrintErr(ex.ToString());
            GetTree().Quit(1);
        }
    }

    private static InputEvent MakeEvent(Event e)
    {
        if (e.Kind == "key")
        {
            Key key = Enum.Parse<Key>(e.Code);
            return new InputEventKey
            {
                Keycode = key, PhysicalKeycode = key, Location = Enum.Parse<KeyLocation>(e.Location), Pressed = e.Value != 0
            };
        }
        if (e.Kind == "button")
            return new InputEventJoypadButton
            {
                Device = e.Device, ButtonIndex = Enum.Parse<JoyButton>(e.Code), Pressed = e.Value != 0
            };
        if (e.Kind != "axis" || e.Value is < -128 or > 127)
            throw new InvalidDataException(e.Kind + "/" + e.Value);
        return new InputEventJoypadMotion
        {
            Device = e.Device, Axis = Enum.Parse<JoyAxis>(e.Code),
            AxisValue = e.Value / (e.Value < 0 ? 128f : 127f)
        };
    }
}
