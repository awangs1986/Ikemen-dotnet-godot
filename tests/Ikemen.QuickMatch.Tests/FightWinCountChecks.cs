using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class FightWinCountChecks
{
    internal static void Run(string game, MatchDefinition definition, CombatInputTape tape)
    {
        const string fight = "reference/win-count.def";
        string original = File.ReadAllText(Path.Combine(game, definition.Setup.Fight));
        File.WriteAllText(Path.Combine(game, fight), original.Replace("[WinCount]", """
            [WinCount]
            p1.text.text = "WINS %s"
            p*.enabled.netplayversus = 1
            p2.enabled.arcade = 1
            p2.text.text = "Second %s %s"
            """));
        var startup = DesktopStartup.Load(game, ["-config", "reference/config.ini"], persist: false);
        var setup = definition.Setup with { Fight = fight, ModeContext = new MatchModeContext(1, 1) { Name = "netplayversus" } };
        var selected = setup.Load(game);
        var readouts = FightScreenReadouts.Load(new(startup, selected))
            ?? throw new Exception("The authored [WinCount] labels are missing in Netplay Versus.");

        var match = selected.Start(tape.Seed);
        var frames = tape.Frames.Select(match.Step).ToArray();
        // The pinned GO input tape reaches its first win pose at 160 and its decisive win pose at 314.
        foreach (int frame in new[] { 0, 159, 160, 313 })
            CheckLabels(readouts, frames[frame], "WINS 0", "Second 0 %s");
        foreach (int frame in new[] { 314, 342 })
            CheckLabels(readouts, frames[frame], "WINS 1", "Second 0 %s");

        var arcade = (setup with { ModeContext = new MatchModeContext(1, 2) { Name = "arcade" } }).Load(game);
        CheckLabels(FightScreenReadouts.Load(new(startup, arcade)), arcade.Start(tape.Seed).Step(tape.Frames[0]), "Second 0 %s");
        var disabled = (setup with { ModeContext = new MatchModeContext(1, 1) { Name = "training" } }).Load(game);
        if (FightScreenReadouts.Load(new(startup, disabled)) is not null)
            throw new Exception("Win counts appeared in an unauthored game mode.");
        Console.WriteLine("PASS [WinCount] keeps 0 through the first round and shows 1 at the decisive win pose, with per-side mode flags");
        CheckWinCountState(game, setup, tape);
        CheckLocalizedFight(game, definition, startup, original);
    }

    private static void CheckWinCountState(string game, MatchSetup setup, CombatInputTape tape)
    {
        var carried = new MatchWinCounts(3, 2);
        var next = setup with { ModeContext = new MatchModeContext(2, 1) { Name = "netplayversus", InitialWinCounts = carried } };
        var rematch = next.Load(game).Start(tape.Seed);
        foreach (var input in tape.Frames.Take(314))
            if (rematch.Step(input).WinCounts != carried)
                throw new Exception("The original count must survive the opening and first round of a rematch.");
        var restored = rematch.CaptureSnapshot().Restore();
        var decisive = rematch.Step(tape.Frames[314]);
        if (decisive.WinCounts != new MatchWinCounts(4, 2) || restored.Step(tape.Frames[314]).WinCounts != decisive.WinCounts)
            throw new Exception("A decisive win must add one to its own counter and survive a snapshot restore.");
        foreach (var input in tape.Frames.Skip(315)) rematch.Step(input);
        if (rematch.WinCounts != decisive.WinCounts)
            throw new Exception("Holding the win pose must not register a second win.");

        var tied = next with { RoundTimeTicks = 1, MatchWins = 1 };
        var drawn = (tied with { MaxDraws = 0 }).Load(game).Start(tape.Seed);
        while (!drawn.Complete) drawn.Step(new(drawn.NextFrame, InputBits.None, InputBits.None));
        if (drawn.WinnerTeam != 0 || drawn.WinCounts != default)
            throw new Exception("An awarded draw must clear both sides' match counters.");

        var nondecisive = (tied with { MaxDraws = -1 }).Load(game).Start(tape.Seed);
        CombatFrame frame;
        do frame = nondecisive.Step(new(nondecisive.NextFrame, InputBits.None, InputBits.None));
        while (!frame.Round.Over);
        if (frame.Round.MatchOver || frame.WinCounts != carried)
            throw new Exception("An unawarded draw must preserve the ongoing match's prior counters.");
        Console.WriteLine("PASS rematch, restore, awarded and unawarded draws keep the original WinCount state rules");
    }

    private static void CheckLocalizedFight(string game, MatchDefinition definition, DesktopStartupPlan english, string original)
    {
        string motifPath = Path.Combine(game, english.MotifPath);
        string motif = File.ReadAllText(motifPath);
        File.WriteAllText(motifPath, motif + "\n[fr.Files]\nfight = win-count-fr.def\n");
        try
        {
            File.WriteAllText(Path.Combine(game, "reference/win-count-fr.def"), original.Replace("[WinCount]", """
                [WinCount]
                p1.enabled.netplayversus = 1
                p1.text.text = "Gagné %s"
                """));
            string configuration = File.ReadAllText(Path.Combine(game, "reference/config.ini"));
            File.WriteAllText(Path.Combine(game, "reference/french.ini"), configuration.Replace("Language = en", "Language = fr"));
            var french = DesktopStartup.Load(game, ["-config", "reference/french.ini"], persist: false);
            var flags = new Dictionary<string, string>
            {
                ["-p1"] = definition.Setup.Player1, ["-p2"] = definition.Setup.Player2, ["-s"] = definition.Setup.Stage,
            };
            var mode = new MatchModeContext(1, 1) { Name = "netplayversus" };
            var localized = QuickVersusMatch.Load(french, flags, default, mode).Definition;
            var match = localized.Start(783);
            CheckLabels(FightScreenReadouts.Load(new(french, localized)), match.Step(new(0, InputBits.None, InputBits.None)), "Gagné 0");
            var quick = QuickVersusMatch.Load(french, flags).Definition;
            if (quick.Setup.Fight != definition.Setup.Fight)
                throw new Exception("An early Quick Versus match must use the base theme's Fight DEF.");
            Console.WriteLine("PASS the localized theme selects a different Fight DEF with its authored UTF-8 WinCount text");
        }
        finally { File.WriteAllText(motifPath, motif); }
    }

    private static void CheckLabels(FightScreenReadouts? readouts, CombatFrame frame, params string[] expected)
    {
        var actual = readouts?.Items.Select(item => item.TextAt(frame)).ToArray() ?? [];
        if (!actual.SequenceEqual(expected))
            throw new Exception($"Win-count labels at frame {frame.Frame}: expected {string.Join(", ", expected)}, got {string.Join(", ", actual)}.");
    }
}
