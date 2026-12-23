using System.Text.RegularExpressions;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class QuickMatchPaletteChecks
{
    internal static void Run(string game, string fighter)
    {
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string legacy = File.ReadAllText(Path.Combine(game, fighter)).Replace("sprite = robot.sff", "sprite = palette-test.sff");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "palette-test.sff"), Path.Combine(folder, "palette-test.sff"));
        WriteDefinition("palette-single", legacy);
        WriteDefinition("palette-sparse", legacy, 3, 7);
        WriteDefinition("palette-multiple", legacy, 1, 2);

        Verify("palette-single", 1, 1, []);
        Verify("palette-single", 1, 1, ["-p2.pal", "6"]);
        Verify("palette-sparse", 3, 3, []);
        Verify("palette-sparse", 7, 3, ["-p1.pal", "7", "-p2.pal", "5"]);
        Verify("palette-sparse", 3, 7, ["-p2.pal", "3", "-p2.color", "7"]);
        Verify("palette-sparse", 3, 7, ["-p2.color", "invalid", "-p2.pal", "7"]);
        Verify("palette-sparse", 3, 7, ["-p2.color", "", "-p2.pal", "7"]);
        Verify("palette-sparse", 3, 7, ["-p2.color", "0x7", "-p2.pal", "3"]);
        Verify("palette-sparse", 3, 7, ["-p2.color", "3e0", "-p2.pal", "7"]);
        Verify("palette-sparse", 3, 7, ["-p2.color", "7.0e0", "-p2.pal", "3"]);
        Verify("palette-multiple", 1, 2, ["-p2.ai", "0x2"], secondAi: 2);
        try
        {
            Verify("palette-multiple", 1, 2, ["-p2.ai", "1e0"]);
            throw new InvalidOperationException("An undotted exponent is not a numeric CLI AI level.");
        }
        catch (ArgumentException error) when (error.Message.Contains("-p2.ai requires a number", StringComparison.Ordinal)) { }
        Verify("palette-multiple", 1, 2, []);
        Console.WriteLine("PASS quick-match settlement reports the resolved palette for single, sparse and multiple ACT slots");

        void WriteDefinition(string name, string source, params int[] slots)
        {
            string acts = string.Join('\n', slots.Select(slot => $"pal{slot} = palette-{slot}.act"));
            string body = source.Replace("anim = robot.air", $"anim = robot.air\n{acts}");
            foreach (int slot in slots)
                File.WriteAllBytes(Path.Combine(folder, $"palette-{slot}.act"), Enumerable.Repeat((byte)slot, 768).ToArray());
            File.WriteAllText(Path.Combine(folder, $"{name}.def"), body);
        }

        void Verify(string name, int first, int second, string[] flags, float secondAi = 0)
        {
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("reference/match.lua", startup => startup);
            var launch = modes.Open(game, ["-config", "reference/config.ini", "-s", "stages/robot-duel.def",
                "-p1", $"hit-confirm/{name}.def", "-p2", $"hit-confirm/{name}.def",
                "-rounds", "1", "-draws", "0", "-time", "1", .. flags], persist: false);
            var quick = QuickVersusMatch.Load(launch);
            if (quick.Player2.AiLevel != secondAi)
                throw new Exception($"Expected slot 2 AI {secondAi}, got {quick.Player2.AiLevel}.");
            var match = quick.Definition.Start(783);
            var log = new QuickMatchLog(quick.Definition, quick.Player1.AiLevel, quick.Player2.AiLevel,
                quick.Player1.Palette, quick.Player2.Palette);
            while (!match.Complete) log.Observe(match.Step(new(match.NextFrame, InputBits.None, InputBits.None)));
            string output = Path.Combine(folder, "palette-test.log");
            log.Write(output);
            var palettes = Regex.Matches(File.ReadAllText(output), """\["PalNo"\] => (\d+)""")
                .Select(entry => int.Parse(entry.Groups[1].Value)).ToArray();
            if (!palettes.SequenceEqual([first, second]))
                throw new Exception($"{name} with {string.Join(' ', flags)} logged [{string.Join(", ", palettes)}]; expected [{first}, {second}].");
        }
    }
}
