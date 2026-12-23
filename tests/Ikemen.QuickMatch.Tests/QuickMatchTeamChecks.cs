using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class QuickMatchTeamChecks
{
    internal static void Run(string game, string fighter)
    {
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string content = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = quick-team.zss");
        foreach (string member in new[] { "lead", "rival", "partner" })
            File.WriteAllText(Path.Combine(folder, $"quick-team-{member}.def"), content.Replace("Robot Duelist", member));
        File.WriteAllText(Path.Combine(folder, "quick-team.zss"), """
            [Statedef -2]
            if RoundState = 2 && TeamSide = 2 { LifeSet { value: 1 } }
            """);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", startup => startup);

        var simul = Load("-p3", "hit-confirm/quick-team-partner.def", "-p3.ai", "2", "-p3.input", "4",
            "-p3.life", "60", "-p3.lifeMax", "150", "-p3.guardPoints", "40");
        var opening = simul.Definition.StartLive(783).StepIntro();
        if (simul.GetQuickPartnerInput(3) != 4 || opening.Partners?.Single() is not { Slot: 3, AiLevel: 2, Life: 60, MaximumLife: 150 } partner ||
            partner.Hit.GuardPoints != 40)
            throw new Exception("Quick Versus did not promote a third character or apply the slot's launch overrides.");

        var sparse = Load("-p11", "hit-confirm/quick-team-partner.def", "-p11.ai", "2", "-p11.life", "60", "-p3.ai", "5");
        opening = sparse.Definition.StartLive(783).StepIntro();
        if (sparse.GetQuickPartnerInput(3) != 3 || opening.Partners?.Single() is not { Slot: 3, AiLevel: 0, Life: 130 })
            throw new Exception("The sparse Quick Versus roster moved a slot's AI, input or starting life along with its character.");

        var tag = Load("-p3", "hit-confirm/quick-team-partner.def", "-tmode1", "3");
        var solo = Load("-tmode1", "3", "-tmode2", "1");
        if (tag.Definition.Setup.RoundTimeTicks != 120 || solo.Definition.Setup.RoundTimeTicks != 60 ||
            solo.Definition.ActivePlayerSlots.Count != 2 || tag.Definition.ActivePlayerSlots.Count != 3)
            throw new Exception("The Quick Versus timer must scale by the declared Tag size and a solo Tag must play Single.");

        foreach (string time in new[] { "0x1", "1.0e0" })
            if (Load("-time", time).Definition.Setup.RoundTimeTicks != 60)
                throw new Exception($"Quick Versus did not parse stock time {time} as one count.");
        try
        {
            Load("-time", "1e0");
            throw new InvalidOperationException("An undotted exponent is not a numeric CLI time.");
        }
        catch (ArgumentException error) when (error.Message.Contains("-time requires a number", StringComparison.Ordinal)) { }

        foreach (var (flag, ticks) in new[] { ("0x3", 120), ("3.0e0", 120), ("3.5", 60) })
        {
            var derivedTag = Load("-p3", "hit-confirm/quick-team-partner.def", "-tmode1", flag);
            if (derivedTag.Definition.Setup.RoundTimeTicks != ticks || derivedTag.Definition.ActivePlayerSlots.Count != 3)
                throw new Exception($"Quick Versus Tag with mode {flag} must preserve the stock clock rule.");
        }
        try
        {
            Load("-tmode1", "3e0");
            throw new InvalidOperationException("An undotted exponent is not a numeric CLI team mode.");
        }
        catch (ArgumentException error) when (error.Message.Contains("-tmode1 requires a number", StringComparison.Ordinal)) { }

        foreach (string input in new[] { "3", "0x3", "3.0e0" })
            if (Load("-p1.input", input).Player1.Input != 3)
                throw new Exception($"Quick Versus did not resolve input slot 3 from {input}.");
        try
        {
            Load("-p1.input", "3e0");
            throw new InvalidOperationException("An undotted exponent is not a numeric CLI input slot.");
        }
        catch (ArgumentException error) when (error.Message.Contains("-p1.input requires a number", StringComparison.Ordinal)) { }

        const string stageConfig = "reference/quick-stage.ini";
        File.WriteAllText(Path.Combine(game, stageConfig),
            File.ReadAllText(Path.Combine(game, "reference/config.ini")) + "\n[Debug]\nStartStage = stages/robot-duel.def\n");
        File.Copy(Path.Combine(game, "stages/robot-duel.def"), Path.Combine(game, "stages/quick-stage.def"));
        var shortStage = Load("-config", stageConfig, "-s", "quick-stage");
        var quotedStage = Load("-config", stageConfig, "-s", "\"quick-stage\"");
        if (!shortStage.Definition.AssetHashes.ContainsKey("stages/quick-stage.def") ||
            !quotedStage.Definition.AssetHashes.ContainsKey("stages/robot-duel.def"))
            throw new Exception("The Quick Versus CLI must distinguish a short stage name from literal quotes in argv.");

        var limits = Load("-rounds", "0x1", "-draws", "0x0").Definition.Setup;
        if (limits.MatchWins != 1 || limits.MaxDraws != 0)
            throw new Exception("Quick Versus did not parse the original round and draw limits.");
        foreach (string option in new[] { "-rounds", "-draws" })
        {
            try
            {
                Load(option, "1e0");
                throw new InvalidOperationException($"An undotted exponent is not numeric {option}.");
            }
            catch (ArgumentException error) when (error.Message.Contains(option + " requires a number", StringComparison.Ordinal)) { }
        }
        var bothTurns = Load("-tmode1", "2", "-tmode2", "2", "-rounds", "invalid");
        if (bothTurns.Definition.Setup.ModeContext?.QuickWinsRequired is not { Player1: 1, Player2: 1 })
            throw new Exception("Two Turns sides must take their limits from the matchup's team sizes.");

        var turns = Load("-p4", "hit-confirm/quick-team-partner.def", "-tmode2", "2", "-p4.ai", "2", "-p4.life", "60",
            "-p4.lifeMax", "150", "-p4.power", "500", "-p4.guardPoints", "40");
        var match = turns.Definition.Start(783);
        var log = new QuickMatchLog(turns.Definition, 0, 0, 1, 1);
        CombatFrame? replacement = null;
        while (!match.Complete && match.NextFrame < 1000)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            if (frame.Round.Number == 2) replacement ??= frame;
            log.Observe(frame);
        }
        if (!match.Complete || replacement?.Player2 is not { Team.MemberIndex: 1, MaximumLife: 150, Life: 60, AiLevel: 0 } reserve ||
            reserve.Hit.GuardPoints != 40 || reserve.Hit.Power != 0)
            throw new Exception("Turns must start its next member with the authored override and the active slot's CPU and power.");
        string path = Path.Combine(game, "quick-team.log");
        log.Write(path);
        string stats = File.ReadAllText(path);
        if (!stats.Contains("[\"Name\"] => \"partner\"") || !stats.Contains("[\"LastRound\"] => 2"))
            throw new Exception("The Turns quick-match log did not include the replacement and final round.");

        DiagnosticReplay.Write(path, turns.Definition, 783, [new(0, InputBits.None, InputBits.None)]);
        var replay = DiagnosticReplay.Read(path).LoadDefinition(game, turns.Definition.Setup).Start(783);
        CombatFrame replayFrame;
        do replayFrame = replay.Step(new(replay.NextFrame, InputBits.None, InputBits.None));
        while (replay.NextFrame <= replacement.Frame);
        if (replayFrame.Player2 is not { Team.MemberIndex: 1, Life: 60, MaximumLife: 150 })
            throw new Exception("The Turns teammate's starting stats did not survive diagnostic replay.");
        Console.WriteLine("PASS Quick Versus launches Simul, Tag and Turns, preserves slot overrides and records the active team members");

        // Only the Tag member number follows the current order. Identity and
        // select-screen index still belong to the originally selected fighter.
        File.WriteAllText(Path.Combine(folder, "quick-team-last.def"), content
            .Replace("Robot Duelist", "last").Replace("quick-team.zss", "quick-tag-last.zss"));
        File.WriteAllText(Path.Combine(folder, "quick-tag-last.zss"), """
            [Statedef -2]
            if GameTime = 5 { TagIn { self: 0; leader: 5 } }
            """);
        var rotate = Load("-tmode1", "3", "-p3", "hit-confirm/quick-team-partner.def",
            "-p5", "hit-confirm/quick-team-last.def");
        var fight = rotate.Definition.Start(783);
        var journal = new QuickMatchLog(rotate.Definition, 0, 0, 1, 1);
        while (!fight.Complete && fight.NextFrame < 500)
            journal.Observe(fight.Step(new(fight.NextFrame, InputBits.None, InputBits.None)));
        string tagPath = Path.Combine(game, "quick-tag.log");
        journal.Write(tagPath);
        var fields = File.ReadAllLines(tagPath).Select(line => line.TrimStart()).ToArray();
        IEnumerable<string> Column(string key)
        {
            string prefix = $"[\"{key}\"] => ";
            return fields.Where(f => f.StartsWith(prefix, StringComparison.Ordinal))
                .Select(f => f[prefix.Length..].Trim('"'));
        }
        if (!Column("MemberNo").SequenceEqual(["1", "2", "0", "0"]) ||
            !Column("Name").SequenceEqual(["lead", "partner", "last", "rival"]) ||
            !Column("SelectNo").SequenceEqual(["0", "2", "3", "1"]))
            throw new Exception("A Tag promotion must change the recorded order without moving character or selection identity.");
        Console.WriteLine("PASS Quick Versus reports Tag member order while preserving fighter and select identities");

        QuickVersusMatch Load(params string[] flags) => QuickVersusMatch.Load(modes.Open(game,
            ["-config", "reference/config.ini", "-p1", "hit-confirm/quick-team-lead.def", "-p2", "hit-confirm/quick-team-rival.def",
             "-s", "stages/robot-duel.def", "-time", "1", "-rounds", "1", "-draws", "0", .. flags], persist: false));
    }
}
