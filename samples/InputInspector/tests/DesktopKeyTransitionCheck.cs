using System;
using System.IO;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

/// <summary>Drives real desktop bindings with normalized keys. This is not an OS keyboard probe.</summary>
public partial class DesktopKeyTransitionCheck : Node
{
    private sealed record Step(string Op, string Key = "", string Side = "Unspecified", int Player = 0, string Action = "a");

    public override void _Ready()
    {
        try
        {
            string[] args = OS.GetCmdlineUserArgs();
            if (DisplayServer.GetName() != "headless" || args.Length != 4 || args[0] != "-nojoy")
                throw new ArgumentException("Use headless, -nojoy, an isolated game directory, tape and new output path.");
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", plan => plan);
            var plan = modes.Open(args[1], ["-nojoy"], persist: false);
            var input = DefaultInputBindings.CreateSource(plan);
            var editor = new DesktopKeyboardConfiguration(plan, new ScreenpackKeyboardMenu(plan, "Keyboard"));
            if (plan.JoystickEnabled || input.PlayerCount != 2) throw new InvalidOperationException("Expected two keyboard slots.");
            var tape = JsonSerializer.Deserialize<Step[]>(File.ReadAllBytes(args[2]))!;
            using var output = new StreamWriter(new FileStream(args[3], FileMode.CreateNew, System.IO.FileAccess.Write));
            for (int tick = 0; tick < tape.Length; tick++)
            {
                var step = tape[tick];
                int[] edge = [0, 0];
                switch (step.Op)
                {
                    case "press":
                    case "release":
                        var code = Enum.Parse<Key>(step.Key);
                        using (var key = new InputEventKey
                        {
                            Keycode = code, PhysicalKeycode = code, Location = Enum.Parse<KeyLocation>(step.Side),
                            Pressed = step.Op == "press"
                        })
                        {
                            GodotInputSource.ObserveKeyboard(key);
                            for (int i = 0; i < 2; i++)
                                foreach (var bit in new[] { InputBits.A, InputBits.B })
                                    if (input.MatchesPress(i + 1, key, bit)) edge[i] |= (int)bit;
                            Input.ParseInputEvent(key);
                            Input.FlushBufferedEvents();
                        }
                        break;
                    case "idle": break;
                    // Same sided-modifier hook used by VersusMode on NotificationWMWindowFocusOut.
                    // It does not pretend to receive a real OS notification or to clear OS keyboard state.
                    case "focus-loss": GodotInputSource.ReleaseKeyboardModifiers(); break;
                    case "assign": editor.Assign(step.Player, step.Action, step.Key); Refresh(); break;
                    case "unbind": editor.Assign(step.Player, step.Action, null); Refresh(); break;
                    case "cancel": editor.Restore(step.Player); Refresh(); break;
                    case "cancel-all": editor.RestoreAll(); Refresh(); break;
                    case "save": plan.Configuration.Save(Path.Combine(args[1], "save", "config.ini")); break;
                    default: throw new InvalidDataException($"Unknown tape operation {step.Op}.");
                }

                TwoPlayerInputFrame battle = input.Sample(tick), menu = input.SampleMenu(tick);
                output.WriteLine(JsonSerializer.Serialize(new
                {
                    tick = battle.Tick, menuTick = menu.Tick, edge,
                    battle = new[] { (int)battle.Player1, (int)battle.Player2 },
                    menu = new[] { (int)menu.Player1, (int)menu.Player2 },
                    keys = new[] { editor.Read(1, "a"), editor.Read(1, "b"), editor.Read(2, "a"), editor.Read(2, "b") },
                    conflict = new[] { editor.HasConflicts(1), editor.HasConflicts(2) }
                }));
            }
            GetTree().Quit();
            void Refresh() => DefaultInputBindings.RefreshDesktop(input, plan);
        }
        catch (Exception error)
        {
            GD.PrintErr(error.ToString());
            GetTree().Quit(1);
        }
    }
}
