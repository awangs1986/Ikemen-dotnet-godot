using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class AiAssertionChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string def = SingleCommandFixture.DetachUnusedMoves(game, setup.Player1, "ai-assert");
        MatchDefinition Make(string suffix, bool jam, bool cheat)
        {
            string entry = $"ai-assertions-{suffix}";
            string path = Path.Combine(folder, entry + ".def");
            File.WriteAllText(Path.Combine(game, path), def.Replace("st4 = round.cns",
                $"st4 = round.cns\nst5 = {entry}.zss").Replace("cmd = fighter.cmd", $"cmd = {entry}.cmd"));
            File.WriteAllText(Path.Combine(game, folder, entry + ".cmd"), """
                [Command]
                name = "probe"
                command = m+x
                time = 10
                buffer.time = 1
                """);
            File.WriteAllText(Path.Combine(game, folder, entry + ".zss"), $$"""
                [Statedef -4]
                {{(jam ? "AssertSpecial { flag: noaibuttonjam; }" : "")}}
                {{(cheat ? "AssertSpecial { flag: noaicheat; }" : "")}}
                if RoundState = 2 {
                    VarAdd { v: 58; value: 1; }
                    if var(58) = 5 {
                        AssertCommand { name: "probe"; buffer.time: 1; }
                    }
                    DisplayToClipboard { text: "%d %d %d"; params: IsAsserted(noaibuttonjam), IsAsserted(noaicheat), Command = "probe"; }
                }
                """);
            return (setup with { Player1 = path }).Load(game);
        }

        var onlyJam = Make("jam", true, false).Start(314159, 8, 0);
        var both = Make("both", true, true).Start(314159, 8, 0);
        var onlyCheat = Make("shortcut", false, true).Start(314159, 8, 0);
        var human = Make("human", true, true).Start(314159);
        int shortcutCount = 0, jammedCount = 0;
        for (int index = 0; index < 300; index++)
        {
            var a = Next(onlyJam);
            var b = Next(both);
            var c = Next(onlyCheat);
            var d = Next(human, index == 20 ? InputBits.M | InputBits.X : InputBits.None);
            if (index > 0 && (a.Input.Player1 != InputBits.None || b.Input.Player1 != InputBits.None))
                throw new InvalidOperationException($"Unexpected AI buttons on a NoAiButtonJam tick {index}.");
            if ((c.Input.Player1 & ~InputBits.M) != InputBits.None) jammedCount++;
            if (a.Player1.DebugClipboard is ["1 0 1"]) shortcutCount++;
            if (b.Player1.DebugClipboard is not [var line] || line != (index == 4 ? "1 1 1" : "1 1 0"))
                throw new InvalidOperationException($"NoAiCheat hid a genuine buffer or allowed a synthetic command at {index}: {string.Join(", ", b.Player1.DebugClipboard ?? [])}.");
            if (a.RngState != b.RngState)
                throw new InvalidOperationException("NoAiCheat must not suppress the CPU's command selection draw.");
            if (index == 20 && (!d.Player1.Commands.Contains("probe") || d.Input.Player1 != (InputBits.M | InputBits.X)))
                throw new InvalidOperationException("The assertions must not affect real input or the resulting command.");
        }
        if (shortcutCount < 2 || jammedCount == 0)
            throw new InvalidOperationException($"Test did not observe both independent CPU input paths: {shortcutCount}/{jammedCount}.");
        var expected = Next(both);
        var restored = Next(both.CaptureSnapshot().Restore());
        var continued = Next(both);
        if (continued.Input != restored.Input || continued.RngState != restored.RngState ||
            expected.Input.Player1 != InputBits.None)
            throw new InvalidOperationException("AI assertion state was not preserved by a snapshot.");
        Console.WriteLine("PASS NoAiButtonJam and NoAiCheat independently gate AI inputs, not real commands");
    }

    private static CombatFrame Next(FightingMatch match, InputBits input = InputBits.None)
        => match.Step(new(match.NextFrame, input, default));
}
