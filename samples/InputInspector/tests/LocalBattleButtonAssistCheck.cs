using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;
using Ikemen.Core;
using Ikemen.Godot;

public partial class LocalBattleButtonAssistCheck : Node
{
    public override void _Ready()
    {
        try
        {
            var arguments = OS.GetCmdlineUserArgs();
            string content = arguments[0];
            bool enabled = arguments[1] == "enabled";
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("external/script/main.lua", startup => startup);
            string trace = Path.Combine(content, "button-assist-battle.json");
            var plan = modes.Open(content,
                ["-p1", "hit-confirm/robot.def", "-p2", "hit-confirm/robot.def", "-s", "stages/robot-duel.def",
                 "-rounds", "1", "-draws", "0", "-time", "5", "-ikemen-trace", trace], persist: false);
            if (plan.Configuration.GetValue("Input", "ButtonAssist") != (enabled ? "1" : "0"))
                throw new Exception("Fixture must set Input.ButtonAssist in save/config.ini.");
            var selection = QuickVersusMatch.Load(plan, plan.CommandLine, default, new(1, 1) { Name = "versus" });
            var devices = DefaultInputBindings.CreateSource();
            using var battle = new VersusBattle(this, plan, selection, devices,
                displayHud: true, diagnosticOptions: true, battleSeed: 783);
            bool finished = false;
            for (int tick = 0; tick < 1600 && !finished; tick++)
            {
                Set(1, InputBits.Right, tick is >= 8 and <= 16);
                Set(1, InputBits.A, tick is 8 or 14);
                Set(1, InputBits.B, tick is 9 or 15);
                Set(2, InputBits.C, tick == 11);
                if (tick == 15)
                {
                    battle.BeginMatchPause(100);
                    battle.EndMatchPause();
                }
                finished = battle.Advance(60, out int presented);
                if (!finished && presented != 1) throw new Exception($"Missing presentation at tick {tick}.");
            }
            if (!finished) throw new Exception("Fixture did not finish its battle.");
            using var captured = JsonDocument.Parse(File.ReadAllBytes(trace));
            int[][] inputs = captured.RootElement.GetProperty("frames").EnumerateArray()
                .Select(frame => frame.GetProperty("input").EnumerateArray().Select(mask => mask.GetInt32()).ToArray())
                .ToArray();
            int index = Array.FindIndex(inputs, row => (row[0] & (int)InputBits.Right) != 0);
            if (index < 0 || inputs.Length < index + 10) throw new Exception("No live directional window in the battle.");
            int[] p1 = enabled ? [8, 56, 40, 8, 8, 8, 8, 8, 40, 0] : [24, 40, 8, 8, 8, 8, 24, 40, 8, 0];
            int[] p2 = enabled ? [0, 0, 0, 0, 64, 0, 0, 0, 0, 0] : [0, 0, 0, 64, 0, 0, 0, 0, 0, 0];
            for (int i = 0; i < p1.Length; i++)
                if (inputs[index + i][0] != p1[i] || inputs[index + i][1] != p2[i])
                    throw new Exception($"Input frame {index + i}: got [{string.Join(',', inputs[index + i])}], expected [{p1[i]},{p2[i]}].");
            GD.Print($"PASS local battle button assist {(enabled ? "enabled" : "disabled")}, both players, 10 action/direction samples");
            GetTree().Quit();
        }
        catch (Exception error)
        {
            GD.PrintErr(error);
            GetTree().Quit(1);
        }

        static void Set(int slot, InputBits bit, bool held)
        {
            using var action = new StringName(GodotInputSource.ActionName(slot, bit));
            if (held) Input.ActionPress(action);
            else Input.ActionRelease(action);
        }
    }
}
