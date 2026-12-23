using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class QuickMatchStartingStatsChecks
{
    internal static void Run(string game, string fighter)
    {
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string fixture = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("body.cns", "quick-stats-body.cns")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = quick-stats.zss");
        File.WriteAllText(Path.Combine(folder, "quick-stats.def"), fixture);
        File.WriteAllText(Path.Combine(folder, "quick-stats-body.cns"), File.ReadAllText(Path.Combine(folder, "body.cns"))
            .Replace("life = 130", "life = 1000"));
        File.WriteAllText(Path.Combine(folder, "quick-stats.zss"), """
            [Statedef -2]
            if RoundState = 2 && var(58) != RoundNo {
                var(58) := RoundNo;
                if TeamSide = 1 {
                    PowerAdd { value: 200 }
                    DizzyPointsSet { value: 100 }
                    GuardPointsSet { value: 200 }
                }
                if TeamSide = 2 { LifeSet { value: 1 } }
            }
            """);
        const string config = "reference/quick-stats.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, "reference/config.ini"))
            .Replace("GameSpeed = 0", "GameSpeed = 0\nLife = 75\nDizzy = 1\nGuardBreak = 1"));
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", startup => startup);
        var definition = Load(
            "-p1.life", "480", "-p1.lifeMax", "1600", "-p1.power", "400",
            "-p1.dizzyPoints", "310", "-p1.guardPoints", "420",
            "-p2.life", "200", "-p2.lifeMax", "800", "-p2.power", "500",
            "-p2.dizzyPoints", "510", "-p2.guardPoints", "620");
        var match = definition.StartLive(783);
        CombatFrame opening = match.StepIntro();
        Check(opening, (480, 1200, 400, 310, 420), (200, 600, 500, 510, 620));

        string path = Path.Combine(game, "quick-stats-replay.json");
        DiagnosticReplay.Write(path, definition, 783, [new(0, InputBits.None, InputBits.None)]);
        var recording = DiagnosticReplay.Read(path);
        var replay = recording.LoadDefinition(game, definition.Setup).StartLive(783);
        Check(replay.StepIntro(), Read(opening.Player1), Read(opening.Player2));
        try
        {
            recording.LoadDefinition(game, Load().Setup);
            throw new Exception("A quick-match replay accepted different starting stats.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("starting fighter stats")) { }

        Check(NextRound(match), (1200, 1200, 600, 100, 200), (600, 600, 500, 510, 620));
        var control = Load().StartLive(783);
        Check(control.StepIntro(), (750, 750, 0, 1000, 1000), (750, 750, 0, 1000, 1000));
        Check(NextRound(control), (750, 750, 200, 100, 200), (750, 750, 0, 1000, 1000));

        var bounds = Load("-p1.life", "-1", "-p1.lifeMax", "0", "-p1.power", "-4", "-p1.dizzyPoints", "0",
            "-p1.guardPoints", "-2", "-p2.life", "5000", "-p2.lifeMax", "-1", "-p2.power", "5000",
            "-p2.dizzyPoints", "2222", "-p2.guardPoints", "3333");
        Check(bounds.StartLive(783).StepIntro(), (750, 750, 0, 1000, 1000), (750, 750, 3000, 2222, 3333));

        var numbers = Load("-p1.life", "601.9", "-p1.lifeMax", "900.9", "-p1.power", "invalid-number",
            "-p1.dizzyPoints", "6e2", "-p2.guardPoints", "127.9");
        Check(numbers.StartLive(783).StepIntro(), (601, 675, 0, 1000, 1000), (750, 750, 0, 1000, 127));
        var numericEdges = Load("-p1.life", "0x12c", "-p1.lifeMax", "1.0e3", "-p1.power", "1.2e20",
            "-p1.dizzyPoints", "0.00001", "-p1.guardPoints", "1000000.25", "-p2.life", "0x-1", "-p2.power", "0x7d0");
        Check(numericEdges.StartLive(783).StepIntro(), (300, 750, 1, 1, 1), (750, 750, 2000, 1000, 1000));
        var stockGrammar = Load("-p1.life", "0x1.4p6", "-p1.power", "2_0.0",
            "-p1.guardPoints", "2_0_0", "-p2.life", "8_0.0", "-p2.dizzyPoints", "0x1.0p6");
        Check(stockGrammar.StartLive(783).StepIntro(), (80, 750, 20, 1000, 1000), (80, 750, 0, 64, 1000));
        Console.WriteLine("PASS quick-match stats initialize before the intro and preserve round and replay semantics");

        MatchDefinition Load(params string[] flags) => QuickVersusMatch.Load(modes.Open(game,
            ["-config", config, "-s", "stages/robot-duel.def", "-p1", "hit-confirm/quick-stats.def",
             "-p2", "hit-confirm/quick-stats.def", "-rounds", "2", "-draws", "0", "-time", "1", .. flags],
            persist: false)).Definition;
    }

    private static CombatFrame NextRound(FightingMatch match)
    {
        while (match.IntroPending) match.StepIntro();
        CombatFrame frame;
        do frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
        while (frame.Round.Number == 1 && !match.Complete && match.NextFrame < 600);
        if (frame.Round.Number != 2) throw new Exception("The quick match did not enter round two.");
        return frame;
    }

    private static (int Life, int Max, int Power, int Dizzy, int Guard) Read(FighterFrame frame) =>
        (frame.Life, frame.MaximumLife, frame.Hit.Power, frame.Hit.DizzyPoints, frame.Hit.GuardPoints);

    private static void Check(CombatFrame frame, (int, int, int, int, int) first, (int, int, int, int, int) second)
    {
        var actual = (Read(frame.Player1), Read(frame.Player2));
        if (actual != (first, second)) throw new Exception($"Round {frame.Round.Number}: expected {(first, second)}, got {actual}.");
    }
}
