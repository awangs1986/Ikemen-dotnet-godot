using System.IO.Compression;
using System.Text.Json.Nodes;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SurvivalCampaignChecks
{
    private const string Stage = "stages/robot-duel.def";

    internal static void Run(string game)
    {
        string root = Path.Combine(game, "survival-campaign");
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "duel.zip"), root);
        var startup = Prepare(root);
        MatchFighterSource[] players = [new("chars/hit-confirm/robot.def", 2), new("chars/hit-confirm/wing.def", 1)];
        VerifyTagPersistence(game, players);
        var campaign = new SurvivalCampaign(startup, players, TeamMode.Simul, TeamMode.Simul, 2, Stage, 783, cooperative: true);
        var current = campaign.Current ?? throw new Exception("Survival Co-op did not load its authored opponent roster.");
        // Pinned start.f_makeRoster, default.lua shuffle and start.f_remapAI at seed 783.
        if (current.OpponentTeam is not { Mode: TeamMode.Simul, Members.Count: 2 } team
            || !team.Members.Select(member => (member.DefinitionPath, member.AiLevel)).SequenceEqual(new[]
                { ("chars/hit-confirm/fighter.def", 3f), ("chars/hit-confirm/guard.def", 7f) }))
            throw new Exception("Survival Co-op must select the two order-one CPU fighters with their own AI overrides.");

        var opening = campaign.LoadBattle(1);
        if (opening.Definition.Setup.ModeContext is not { Name: "survivalcoop", PersistLife: true }
            || opening.Definition.Setup.MatchWins != 1 || opening.Definition.Setup.MaxDraws != 0
            || !opening.Definition.ActivePlayerSlots.SequenceEqual(new[] { 1, 2, 3, 4 }))
            throw new Exception("Survival Co-op must preserve the mode and launch both teams with its one-win rule.");
        if (opening.Definition.Setup.Player1SimulPartners is not [{ AiLevel: 0 } partner]
            || partner.Character != players[1].DefinitionPath)
            throw new Exception("The second selected cooperative fighter must be a human Simul partner.");
        var battle = opening.Definition.Start(783, opening.Player1.AiLevel, opening.Player2.AiLevel);
        var final = Finish(battle);
        if (battle.WinnerTeam != 1 || final.Round.Number != 1 || final.Player1.Life != 77 || final.FindPlayer(3)?.Life != 0)
            throw new Exception("The first Survival Co-op fight must end in a one-round victory with one injured and one KO'd player.");
        if (!campaign.RecordResult(battle) || campaign.MatchNumber != 2 || campaign.MatchesWon != 1)
            throw new Exception("The Survival Co-op victory must advance one encounter.");
        if (campaign.Current?.OpponentTeam is not { Mode: TeamMode.Simul, Members.Count: 1 })
            throw new Exception("A Survival opponent marked single must appear alone in the selected CPU team mode.");

        var next = campaign.LoadBattle(1, battle.WinCounts);
        var restart = next.Definition.StartLive(783, next.Player1.AiLevel, next.Player2.AiLevel).StepIntro();
        // start.f_matchPersistence uses raw survivor life and f_lifeRecovery for KO. With no time remaining,
        // this fixture's partner receives floor(130 * 12.5 / 100), while the lead keeps his 77 life.
        if (restart.Player1.Life != 77 || restart.FindPlayer(3)?.Life != 16)
            throw new Exception($"Survival carry must be member-specific, got {restart.Player1.Life}/{restart.FindPlayer(3)?.Life}.");
        if (next.Definition.Setup.Stage != opening.Definition.Setup.Stage || next.Definition.Setup.Player2SimulPartners is not [])
            throw new Exception("Survival must keep the selected stage and the singleton CPU's Simul mode.");

        var againstTurns = new SurvivalCampaign(startup, players, TeamMode.Tag, TeamMode.Turns, 2, Stage, 783, cooperative: true);
        var turnsOpening = againstTurns.LoadBattle(1);
        var turnsBattle = turnsOpening.Definition.Start(783, turnsOpening.Player1.AiLevel, turnsOpening.Player2.AiLevel);
        if (turnsBattle.StageMusic?.FileName != "fighter-round.wav")
            throw new Exception($"The first Turns opponent must start its own roster music, got {turnsBattle.StageMusic?.FileName}.");
        string? replacementMusic = null;
        var twice = Finish(turnsBattle, frame =>
        {
            if (frame.Round.Number == 2 && frame.Tick == 0) replacementMusic = turnsBattle.StageMusic?.FileName;
        });
        if (turnsBattle.WinnerTeam != 1 || twice.Round.Number != 2 || twice.Round.FirstWins != 2)
            throw new Exception("Survival overrides team defaults to one win but still requires defeating every CPU Turns member.");
        if (replacementMusic != "guard-round.wav")
            throw new Exception($"The replacement Turns opponent must use its own roster music, got {replacementMusic}.");
        Console.WriteLine("PASS Survival Co-op keeps the authored team roster, opponent rounds, mode and per-member life recovery");
        VerifyNetplayEncounterPower(startup, players);

        var ordinary = new SurvivalCampaign(startup, [players[1], players[0]], TeamMode.Turns,
            TeamMode.Single, 1, Stage, 783);
        var turnsFirst = ordinary.LoadBattle(2);
        var lostLead = turnsFirst.Definition.Start(783, turnsFirst.Player1.AiLevel, turnsFirst.Player2.AiLevel);
        var survived = Finish(lostLead);
        if (ordinary.IsCooperative || lostLead.WinnerTeam != 1 ||
            survived.Player1.Team?.MemberIndex != 1 || survived.Player1.Life != 77 ||
            !ordinary.RecordResult(lostLead))
            throw new Exception("Ordinary Survival Turns must settle with its reserve after the original lead's KO.");
        if (lostLead.SelectVictoryMusic()?.FileName != "robot-win.wav")
            throw new Exception("The surviving Turns member must supply its own victory music.");
        VerifyRosterReplay(root, turnsFirst, lostLead.NextFrame);
        var turnsNext = ordinary.LoadBattle(2);
        var survivingLead = turnsNext.Definition.StartLive(783, turnsNext.Player1.AiLevel, turnsNext.Player2.AiLevel).StepIntro();
        if (turnsNext.Player1.Input != 2 || turnsNext.Definition.Setup.ModeContext is not { Name: "survival", Player1TurnsOffset: 1 }
            || turnsNext.Definition.GetFighterSource(1, 0) != players[1] || turnsNext.Definition.GetFighterSource(1) != players[0]
            || survivingLead.Player1.Team?.MemberIndex != 1 || survivingLead.Player1.Life != 77
            || turnsNext.Definition.GetTurnsHudKnockoutCount(1, 1) != 1)
            throw new Exception("Survival Turns must keep the full roster while restarting at the remaining member and life.");
        Console.WriteLine("PASS Survival Turns preserves authored member music, roster identities and the winning reserve's life");

        VerifyPreloadedSurvival(root, startup, [players[1], players[0], players[1]]);
    }

    private static void VerifyNetplayEncounterPower(DesktopStartupPlan startup, MatchFighterSource[] players)
    {
        var campaign = SurvivalCampaign.OpenNetplay(startup, players, TeamMode.Simul, TeamMode.Single, 1, Stage, 783);
        var initial = campaign.LoadBattle(1);
        var previous = initial.Definition.Start(783);
        if (Finish(previous).Player2.Hit.Power != 50 || !campaign.RecordResult(previous))
            throw new Exception("The first CPU fighter must earn 50 power before the team advances.");

        campaign.AdvanceAfterSynchronization(783);
        var next = campaign.LoadBattle(1);
        if (next.Definition.GetFighterSource(2) == initial.Definition.GetFighterSource(2))
            throw new Exception("The second Survival Co-op encounter must select a different CPU fighter.");
        var match = next.Definition.StartRollback(783, preMatchTime: 300, connectionTime: 100);
        var opening = match.StepIntro();
        // Pinned Windows Go keeps slot 2's meter on the new CPU DEF when PersistRounds and side 1 won.
        if (opening.Player2.Hit.Power != 50)
            throw new Exception($"The replacement CPU in slot 2 must start at 50 power, got {opening.Player2.Hit.Power}.");
        Console.WriteLine("PASS Survival Co-op keeps the defeated CPU fighter's slot power through the next rollback opening");

        VerifyStartingPowerReplay(startup.ContentRoot, next.Definition.Setup);
    }

    private static void VerifyStartingPowerReplay(string root, MatchSetup encounter)
    {
        // The diagnostic format supports two active slots. Reuse the captured slot powers with a Single lineup.
        var twoSlots = encounter with
        {
            Player1SimulPartners = null,
            ModeContext = encounter.ModeContext!.Value with { Player1TeamStartingLife = null },
            MusicOverrides = null,
        };
        var definition = twoSlots.Load(root);
        string path = Path.Combine(root, "survival-starting-power-replay.json");
        DiagnosticReplay.Write(path, definition, 783, [new(0, InputBits.None, InputBits.None)]);
        var replay = DiagnosticReplay.Read(path);
        var restored = replay.LoadDefinition(root, definition.Setup).StartLive(783).StepIntro();
        if (restored.Player2.Hit.Power != 50)
            throw new Exception("The two-slot diagnostic replay must restore the captured CPU meter.");
        Console.WriteLine("PASS the two-slot diagnostic replay restores the captured Survival CPU meter");
    }

    private static void VerifyPreloadedSurvival(string root, DesktopStartupPlan startup, MatchFighterSource[] players)
    {
        new DesktopGameplayOptions(startup).Adjust(DesktopGameplayOption.TurnsLoading, 1);
        var campaign = new SurvivalCampaign(startup, players, TeamMode.Turns, TeamMode.Single, 1, Stage, 783);
        var previous = campaign.LoadBattle(1).Definition.Start(783);
        if (Finish(previous).Player1.Team?.MemberIndex != 1 || !campaign.RecordResult(previous))
            throw new Exception("The opening preloaded match must advance after losing its first member.");

        var next = campaign.LoadBattle(1).Definition;
        var intro = next.StartLive(783).StepIntro();
        if (!next.PreloadsTurnsMembers || next.GetFighterSource(1) != players[0] ||
            intro.Player1.Team?.MemberIndex != 0 || intro.Player1.Life != 0 ||
            next.GetTurnsHudKnockoutCount(1, 0) != 1)
            throw new Exception("With Turns Loading enabled, the original loader opens on the zero-life first selection.");

        var bout = next.Start(783);
        if (bout.CaptureTurnsPreload() is not { } prepare)
            throw new Exception("The remaining two-member team must prepare its replacement.");
        prepare();
        var final = Finish(bout);
        if (bout.WinnerTeam != 1 || final.Round.Number != 2 || final.Round.SecondWins != 1 ||
            final.Player1.Team?.MemberIndex != 1 || final.Player1.Life != 77 ||
            bout.VictoryFighters(1, 1, false) is not [{ Palette: 2 }] ||
            next.GetTurnsHudKnockoutCount(1, 1) != 2 ||
            bout.CaptureTurnsPreload() is not null)
            throw new Exception("The preloaded team must promote the second selection with its carried life and palette.");
        Console.WriteLine("PASS preloaded Survival Turns keeps the original combat and HUD offsets independent");

        string path = Path.Combine(root, "survival-continued-replay.json");
        DiagnosticReplay.Write(path, next, 783, Enumerable.Range(0, checked((int)bout.NextFrame))
            .Select(frame => new TwoPlayerInputFrame(frame, InputBits.None, InputBits.None)));
        var restored = DiagnosticReplay.Read(path).LoadDefinition(root, next.Setup);
        if (restored.StartLive(783).StepIntro().Player1.Life != 0 || Finish(restored.Start(783)).Round.SecondWins != 1)
            throw new Exception("The diagnostic replay must retain the unsaved Turns Loading selection.");

        var recording = JsonNode.Parse(File.ReadAllText(path))!;
        if (!recording["match"]!.AsObject().Remove("turnsLoading"))
            throw new Exception("The continued Turns replay did not record its loader.");
        File.WriteAllText(path, recording.ToJsonString());
        var legacy = DiagnosticReplay.Read(path).LoadDefinition(root).StartLive(783).StepIntro();
        if (legacy.Player1.Team?.MemberIndex != 1 || legacy.Player1.Life != 77)
            throw new Exception("A continued Turns replay recorded before loader tracking must retain its original behavior.");
        Console.WriteLine("PASS diagnostic Survival Turns replays retain the loader for new and existing recordings");
    }

    private static void VerifyRosterReplay(string root, QuickVersusMatch selected, long frames)
    {
        string path = Path.Combine(root, "turns-music-replay.json");
        DiagnosticReplay.Write(path, selected.Definition, 783,
            Enumerable.Range(0, checked((int)frames)).Select(frame => new TwoPlayerInputFrame(frame, InputBits.None, InputBits.None)));
        var replay = DiagnosticReplay.Read(path);
        var setup = selected.Definition.Setup;
        var restored = replay.LoadDefinition(root, setup).Start(replay.Tape.Seed,
            selected.Player1.AiLevel, selected.Player2.AiLevel);
        Finish(restored);
        if (restored.SelectVictoryMusic()?.FileName != "robot-win.wav")
            throw new Exception("The replay lost the Turns reserve's roster music.");

        var music = setup.MusicOverrides!;
        try
        {
            replay.LoadDefinition(root, setup with
            {
                MusicOverrides = music with { FirstTeam = music.FirstTeam!.Reverse().ToArray() },
            });
            throw new Exception("The diagnostic replay accepted a different order of roster music.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("roster music", StringComparison.Ordinal)) { }
    }

    private static void VerifyTagPersistence(string game, MatchFighterSource[] players)
    {
        var root = Path.Combine(game, "survival-tag-order");
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "duel.zip"), root);
        Prepare(root);
        var config = Path.Combine(root, "reference/config.ini");
        File.WriteAllText(config, File.ReadAllText(config).Replace("States =", "States = reference/tag-order.zss"));
        File.WriteAllText(Path.Combine(root, "reference/tag-order.zss"), """
            [Statedef -3]
            if MatchNo = 1 && GameTime = 4 && PlayerNo = 3 {
                TagIn { self:0; memberno:1; }
            }
            """);
        var startup = DesktopStartup.Load(root, ["-config", "reference/config.ini"], persist: false);
        var campaign = new SurvivalCampaign(startup, players, TeamMode.Tag, TeamMode.Single, 1, Stage, 783, cooperative: true);
        var first = campaign.LoadBattle(1);
        var battle = first.Definition.Start(783, first.Player1.AiLevel, first.Player2.AiLevel);
        var final = Finish(battle);
        if (final.Player1 is not { Life: 77, Team.MemberIndex: 0, Tag.Order: 1 } ||
            final.FindPlayer(3) is not { Life: 0, Team.MemberIndex: 1, Tag.Order: 0 } ||
            !campaign.RecordResult(battle))
            throw new Exception("Expected the reserve to trade Tag positions but not roster slots before its KO.");

        // The defeated fighter has MemberNo 0. Its recovered life goes to the first
        // selection, and the surviving fighter's life goes to the second selection.
        var next = campaign.LoadBattle(1, battle.WinCounts);
        var frame = next.Definition.StartLive(783, next.Player1.AiLevel, next.Player2.AiLevel).StepIntro();
        if (frame.Player1.Life != 16 || frame.FindPlayer(3)?.Life != 77)
            throw new Exception($"Survival used the old Tag order: {frame.Player1.Life}/{frame.FindPlayer(3)?.Life}.");
    }

    private static DesktopStartupPlan Prepare(string root)
    {
        string config = Path.Combine(root, "reference/config.ini");
        File.WriteAllText(config, File.ReadAllText(config).Replace("Time = 99", """
            Time = 1
            Match.Wins = 3
            Simul.LoseOnKO = 0
            Tag.LoseOnKO = 0
            Turns.Recovery.Base = 12.5
            """));
        File.AppendAllText(Path.Combine(root, "reference/system.def"), "\n[Files]\nselect = select.def\n");
        File.WriteAllText(Path.Combine(root, "reference/select.def"), """
            [Characters]
            hit-confirm/robot.def, order = 0, ordersurvival = 0, maxmatches = crew, victory.music = robot-win.wav
            hit-confirm/wing.def, order = 0, ordersurvival = 0, maxmatches = rotating
            hit-confirm/fighter.def, stages/hit-confirm.def, order = 0, ordersurvival = 1, ai = 3, time = 1, rounds = 5, round1.music = fighter-round.wav
            hit-confirm/guard.def, order = 0, ordersurvival = 1, ai = 7, time = 1, round1.music = guard-round.wav
            hit-confirm/solo.def, order = 0, ordersurvival = 2, single = 1
            [ExtraStages]
            stages/robot-duel.def
            stages/hit-confirm.def
            [Options]
            crew.survivalcoop.maxmatches = 1,1
            crew.netplaysurvivalcoop.maxmatches = 1,1
            rotating.survival.maxmatches = 1,1
            survival.maxmatches = 1,0
            """);
        string characters = Path.Combine(root, "chars/hit-confirm");
        string leader = File.ReadAllText(Path.Combine(characters, "robot.def"));
        foreach (var name in new[] { "robot", "wing", "fighter", "guard", "solo" })
        {
            var definition = name == "fighter" ? File.ReadAllText(Path.Combine(characters, "fighter.def")) : leader;
            File.WriteAllText(Path.Combine(characters, name + ".def"), definition.Replace("st = moves.cns", $"st = {name}-survival.cns"));
        }
        string moves = File.ReadAllText(Path.Combine(characters, "moves.cns"));
        foreach (var (name, life) in new[] { ("robot", 77), ("wing", 0), ("fighter", 1), ("guard", 1), ("solo", 1) })
        {
            string encounter = name == "solo" ? "MatchNo = 2" : "MatchNo = 1";
            File.WriteAllText(Path.Combine(characters, name + "-survival.cns"), moves + FormattableString.Invariant($"""

                [Statedef -2]
                [State -2, Deterministic Survival damage]
                type = LifeSet
                trigger1 = {encounter} && RoundState = 2
                value = {life}

                [State -2, CPU power before replacement]
                type = PowerSet
                trigger1 = GameMode = "netplaysurvivalcoop" && MatchNo = 1 && RoundState = 2 && TeamSide = 2
                value = 50

                """));
        }
        return DesktopStartup.Load(root, ["-config", "reference/config.ini"], persist: false);
    }

    private static CombatFrame Finish(FightingMatch battle, Action<CombatFrame>? observe = null)
    {
        for (int frame = 0; frame < 600; frame++)
        {
            var result = battle.Step(new(battle.NextFrame, InputBits.None, InputBits.None));
            observe?.Invoke(result);
            if (battle.Complete) return result;
        }
        throw new Exception("The fixture Survival fight did not settle.");
    }
}
