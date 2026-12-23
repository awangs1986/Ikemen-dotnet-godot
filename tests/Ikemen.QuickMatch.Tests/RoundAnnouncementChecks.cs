using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class RoundAnnouncementChecks
{
    internal static void Run(string game, string fighter, CombatInputTape tape)
    {
        const string fight = "reference/announcements.def";
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, "reference/fight.def"))
            .Replace("[Info]\n", "[Info]\nikemenversion = 1.0\n")
            .Replace("callfight.time = 1", """
                callfight.time = 2
                round.time = 1
                round.default.displaytime = 3
                round.single.snd = 10,0
                round.single.displaytime = 5
                fight.time = 1
                fight.sndtime = 3
                fight.displaytime = 2
                to.time = 2
                to.sndtime = 1
                to.displaytime = 4
                win.time = 2
                win.sndtime = 1
                draw.displaytime = 4
                """));
        var definition = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", fight,
            "reference/config.ini", roundTimeTicks: 8, matchWins: 1, maxDraws: 0);
        var match = definition.StartLive(783);
        var frames = new List<CombatFrame>();
        while (!match.Complete)
            frames.Add(match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default)));

        // The control timer begins when the fight phase is enabled. The fight cue processes elapsed zero one tick later.
        CheckClock(frames, "round", a => (a.RoundTick, a.RoundVisible), 2,
            [new(0, false), new(1, true), new(2, true), new(3, true), new(4, true), new(5, false)]);
        CheckClock(frames, "fight", a => (a.FightTick, a.FightVisible), 5,
            [new(-1, true), new(0, true), new(1, true), new(2, true), new(3, false)]);
        int controlOpening = frames.FindIndex(frame => frame.RoundState == 2 && frame.Player1.Control);
        if (controlOpening != 6)
            throw new Exception($"Expected control on tick 6, got {controlOpening}.");
        if (frames[13].Round.Finish != RoundFinish.TimeDraw || frames[13].Round.Announcements.FinishTick != -1)
            throw new Exception($"Expected a timeout decision before any finish announcement, got {frames[13].Round}.");
        CheckClock(frames, "time over", a => (a.FinishTick, a.FinishVisible), 14,
            [new(0, false), new(1, false), new(2, true), new(3, true), new(4, true), new(5, false)]);
        CheckClock(frames, "draw", a => (a.ResultTick, a.ResultVisible), 24,
            [new(0, false), new(1, false), new(2, true), new(3, true), new(4, true), new(5, false)]);
        if (frames.Any(frame => !frame.Round.Announcements.SingleRound || frame.Round.Announcements.FinalRound)
            || frames[16].Round.Announcements.FinishKind != RoundFinish.TimeDraw
            || frames[26].Round.Announcements.ResultKind != RoundResultAnnouncementKind.Draw
            || frames[26].Round.Announcements.ResultSide != -1)
            throw new Exception("Announcements selected the wrong single-round, timeout or draw variant.");
        if (System.Text.Json.JsonSerializer.Serialize(frames[26].Round).Contains("Announcements", StringComparison.Ordinal))
            throw new Exception("The presentation clocks changed the public round JSON.");

        CheckLegacyKnockout(game, fighter, tape);
        CheckAssertions(game, fighter, fight);
        CheckTeamResult(game, fighter);
        CheckFadeIn(game, fighter);
        CheckFadeOut(game, fighter);
        CheckMatchEndDialogue(game, fighter);
        Console.WriteLine("PASS authored single-round, Fight, KO, Time Over, Win and Draw clocks and round assertions");
    }

    private static void CheckFadeIn(string game, string fighter)
    {
        const string fight = "reference/round-fade.def";
        string baseline = File.ReadAllText(Path.Combine(game, "reference/fight.def"));
        var startup = DesktopStartup.Load(game, ["-config", "reference/config.ini"], persist: false);

        var (stock, stockFrames) = Read("");
        if (!new[] { 0, 1, 14, 29, 30 }.Select(index => stock.FadeInAt(stockFrames[index])?.Alpha)
            .SequenceEqual(new byte?[] { 255, 246, 136, 8, null }))
            throw new Exception("An empty fade definition should uncover the battle over the original 30 ticks.");

        var (colored, colorFrames) = Read("fadein.time = 4\nfadein.col = 70,40,10\nfadein.snd = 12,4");
        if (colored.FadeInAt(colorFrames[0]) is not { Style: { Red: 70, Green: 40, Blue: 10 }, Alpha: 255 } ||
            colored.FadeInAt(colorFrames[3])?.Alpha != 63 || colored.FadeInAt(colorFrames[4]) is not null ||
            !colored.SoundsAt(colorFrames[0]).SequenceEqual(new ScreenpackSoundCue[] { new(12, 4) }) ||
            colored.SoundsAt(colorFrames[0], colorFrames[0].Round).Any())
            throw new Exception("The authored color fade or its once-per-round sound was sampled on the wrong tick.");

        var (disabled, disabledFrames) = Read("fadein.time = 0\nround.default.snd = 19,0");
        if (disabledFrames.Any(frame => disabled.FadeInAt(frame) is not null))
            throw new Exception("An explicitly disabled fight fade should leave the viewport uncovered.");

        var (animated, animatedFrames) = Read("fadein.time = 30\nfadein.anim = 9100",
            "\n[Begin Action 9100]\n 10,0,0,0,3\n 10,1,0,0,2\n 10,2,0,0,-1\n");
        if (!animatedFrames.Take(7).Select(frame => animated.FadeInAt(frame)?.AnimationTick)
            .SequenceEqual(new int?[] { 0, 1, 2, 3, 4, 5, null }) ||
            animated.FadeInAt(animatedFrames[0])?.Alpha != 0)
            throw new Exception("An authored AIR fade should determine the duration and replace the color overlay.");

        Console.WriteLine("PASS fight fade-in follows the round clock, authored color, sound and AIR timing");

        (FightScreenRound Screen, CombatFrame[] Frames) Read(string settings, string air = "")
        {
            File.WriteAllText(Path.Combine(game, fight), baseline.Replace("[Round]", $"[Round]\n{settings}") + air);
            var definition = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", fight,
                "reference/config.ini", roundTimeTicks: 120, matchWins: 2);
            var match = definition.StartLive(783);
            var screen = FightScreenRound.Load(new FightScreenContent(startup, definition));
            return (screen ?? throw new Exception("Expected the Fight DEF's round presenter."),
                Enumerable.Range(0, 32).Select(_ => match.IntroPending
                    ? match.StepIntro() : match.Step(new(match.NextFrame, default, default))).ToArray());
        }
    }

    private static void CheckLegacyKnockout(string game, string fighter, CombatInputTape tape)
    {
        const string fight = "reference/legacy-announcements.def";
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, "reference/fight.def"))
            .Replace("[Round]\n", """
                [Round]
                ko.displaytime = 4
                p1.win.text = "%s"
                p1.win.displaytime = 3

                """));
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", fight,
            "reference/config.ini", matchWins: 2).Start(tape.Seed);
        var frames = tape.Frames.Select(match.Step).ToList();
        if (frames.First(frame => frame.Round.Number == 2).FadeInTick != 1)
            throw new Exception("A later round should start its fight fade from the first tick.");
        CheckClock(frames, "KO legacy delay", a => (a.FinishTick, a.FinishVisible), 152,
            [new(9, false), new(10, true), new(11, true), new(12, true), new(13, false)]);
        CheckClock(frames, "win after the KO wait", a => (a.ResultTick, a.ResultVisible), 158,
            [new(-1, false), new(0, true), new(1, true), new(2, false)]);
        var result = frames[159].Round.Announcements;
        if (!match.Complete || result.FinishKind != RoundFinish.Knockout ||
            result.ResultKind != RoundResultAnnouncementKind.Win || result.ResultSide != 0 ||
            frames[189].Round.Announcements is not { FinishTick: -1, ResultTick: -1 })
            throw new Exception("The legacy knockout selected the wrong winner or kept an old cue in the next round.");
    }

    private static void CheckFadeOut(string game, string fighter)
    {
        const string fight = "reference/round-fade-out.def";
        string baseline = File.ReadAllText(Path.Combine(game, "reference/fight.def")).Replace("fadeout.time = 30\n", "");
        var startup = DesktopStartup.Load(game, ["-config", "reference/config.ini"], persist: false);

        var (stock, stockFrames) = Read("");
        var stockFade = stockFrames.Select(stock.FadeOutAt).OfType<FightRoundFade>().ToArray();
        if (stockFade.Length != 30 || stockFade[0].Alpha != 0 || stockFade[1].Alpha != 8 ||
            stockFade[^1].Alpha != 246 || !stockFrames[^1].Round.MatchOver)
            throw new Exception("The default outgoing fade should end at the normal settlement boundary.");

        var (colored, colorFrames) = Read("fadeout.time = 5\nfadeout.col = 70,40,10\nfadeout.snd = 12,4");
        var shown = colorFrames.Where(frame => colored.FadeOutAt(frame).HasValue).ToArray();
        if (!shown.Select(frame => colored.FadeOutAt(frame)!.Value.Alpha).SequenceEqual(new byte[] { 0, 51, 102, 153, 204 }) ||
            colored.FadeOutAt(shown[1]) is not { Style: { Red: 70, Green: 40, Blue: 10 } } ||
            !colored.SoundsAt(shown[1], shown[0].Round).SequenceEqual(new ScreenpackSoundCue[] { new(12, 4) }) ||
            colored.SoundsAt(shown[1], shown[1].Round).Any() ||
            colored.FadeOutAt(colorFrames[^1]) is null)
            throw new Exception("The authored outgoing fade should cover the last combat frame and play one sound.");

        var (disabled, disabledFrames) = Read("fadeout.time = 0");
        if (disabledFrames.Any(frame => disabled.FadeOutAt(frame) is not null))
            throw new Exception("An explicitly disabled outgoing fade should leave the viewport uncovered.");

        var (animated, animatedFrames) = Read("fadeout.time = 30\nfadeout.anim = 9101",
            "\n[Begin Action 9101]\n 10,0,0,0,3\n 10,1,0,0,2\n 10,2,0,0,-1\n");
        if (!animatedFrames.Select(animated.FadeOutAt).OfType<FightRoundFade>().Select(sample => sample.AnimationTick)
            .SequenceEqual(new int?[] { 0, 0, 1, 2, 3, 4 }) ||
            animatedFrames.Count != colorFrames.Count)
            throw new Exception("The outgoing AIR action should determine the fade length inside the fixed round window.");

        var (skipped, skippedFrames) = Read("fadeout.time = 5", skipVictory: true);
        if (skippedFrames.Count >= colorFrames.Count ||
            !skippedFrames.Select(skipped.FadeOutAt).OfType<FightRoundFade>().Select(sample => sample.Alpha)
                .SequenceEqual(new byte[] { 0, 51, 102, 153, 204 }))
            throw new Exception("Skipping the victory pose should start the complete fade immediately.");

        Console.WriteLine("PASS fight fade-out follows the round boundary, authored color, sound and AIR timing");

        (FightScreenRound Screen, List<CombatFrame> Frames) Read(string settings, string air = "", bool skipVictory = false)
        {
            File.WriteAllText(Path.Combine(game, fight), baseline.Replace("[Round]", $"[Round]\n{settings}") + air);
            var definition = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", fight,
                "reference/config.ini", roundTimeTicks: 8, matchWins: 1, maxDraws: 0);
            var match = definition.StartLive(783);
            var screen = FightScreenRound.Load(new FightScreenContent(startup, definition))
                ?? throw new Exception("Expected the Fight DEF's round presenter.");
            var frames = new List<CombatFrame>();
            while (!match.Complete)
                frames.Add(match.IntroPending ? match.StepIntro() : match.Step(
                    new TwoPlayerInputFrame(match.NextFrame, default, default) { RoundSkipRequested = skipVictory }));
            if (screen.FadeOutAt(match.StepSettlement(new(-1, default, default))) is not null)
                throw new Exception("The fight fade should clear when the motif takes over for settlement.");
            return (screen, frames);
        }
    }

    private static void CheckMatchEndDialogue(string game, string fighter)
    {
        string directory = Path.GetDirectoryName(fighter)!;
        string speaker = Path.Combine(directory, "outro-speaker.def");
        File.WriteAllText(Path.Combine(game, speaker), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = outro-speaker.cns"));
        File.WriteAllText(Path.Combine(game, directory, "outro-speaker.cns"), """
            [Statedef -3]
            [State -3, Guarantee a winner on timeout]
            type = LifeSet
            trigger1 = RoundState = 2
            value = 1

            [State -3, Queue the final dialogue]
            type = Dialogue
            trigger1 = TeamSide = 1 && RoundState >= 3
            persistent = 0
            hidebars = 1
            text1 = "End of match"

            [State -3, Observe the dialogue visible to character scripts]
            type = DisplayToClipboard
            trigger1 = TeamSide = 1
            text = "dialogue=%d"
            params = MotifState(Dialogue)
            """);
        const string motif = "reference/outro-dialogue.def";
        File.WriteAllText(Path.Combine(game, motif), """
            [Dialogue Info]
            enabled = 1
            endtime = 0
            p1.text.textdelay = 0
            """);
        const string fight = "reference/outro-dialogue-fight.def";
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, "reference/fight.def"))
            .Replace("fadeout.time = 30", "fadeout.time = 5"));
        var startup = DesktopStartup.Load(game, ["-config", "reference/config.ini"], persist: false);
        var (match, screen) = Load(motif);
        var frames = new List<CombatFrame>();
        for (int tick = 0; tick < 600 && !match.Complete && frames.Count(frame => frame.Dialogue is not null) < 12; tick++)
            frames.Add(match.IntroPending ? match.StepIntro() : match.Step(
                new TwoPlayerInputFrame(match.NextFrame, default, default) { RoundSkipRequested = true }));

        var dialogue = frames.Where(frame => frame.Dialogue is not null).ToArray();
        if (dialogue.Length != 12 || dialogue.Any(frame => frame.Round.Number != 2 || !frame.HideHud) ||
            dialogue.Select(frame => frame.Round.Intro).Distinct().Count() != 1 || match.Complete)
            throw new Exception("The decisive round must wait for authored match-end dialogue before settlement.");
        if (dialogue[0].Player1.DebugClipboard?.FirstOrDefault() != "dialogue=0" ||
            dialogue.Skip(1).Any(frame => frame.Player1.DebugClipboard?.FirstOrDefault() != "dialogue=1"))
            throw new Exception("Dialogue MotifState must become true on the character tick after motif initialization.");
        var duringDialogue = match.CaptureSnapshot();
        CheckDialogueRngTrace(game, dialogue[0]);
        CheckCommittedDemoReturns(game, dialogue[0]);
        if (!frames.Any(frame => frame.Round.Number == 1 && screen.FadeOutAt(frame) is not null) ||
            frames.Any(frame => frame.Round.Number == 2 && (screen.FadeOutAt(frame) is not null || frame.Round.Over)))
            throw new Exception("The match-end dialogue must defer only the decisive round's fade.");

        var canceled = match.Step(new(match.NextFrame, InputBits.B, default));
        var outro = new List<CombatFrame> { canceled };
        for (int tick = 0; tick < 30 && !match.Complete; tick++)
            outro.Add(match.Step(new(match.NextFrame, default, default)));
        var restored = duringDialogue.Restore();
        var activeAgain = restored.Step(new(restored.NextFrame, default, default));
        if (canceled.Player1.DebugClipboard?.FirstOrDefault() != "dialogue=1" ||
            outro[1].Player1.DebugClipboard?.FirstOrDefault() != "dialogue=0" ||
            activeAgain.Dialogue is null || activeAgain.Player1.DebugClipboard?.FirstOrDefault() != "dialogue=1")
            throw new Exception("Dialogue MotifState must clear after cancel and remain active in an independent restored match.");
        if (!match.Complete || !outro[^1].Round.Over || outro.Take(outro.Count - 1).Any(frame => frame.Round.Over) ||
            outro.Any(frame => frame.Dialogue is not null) ||
            !outro.Select(screen.FadeOutAt).OfType<FightRoundFade>().Select(fade => fade.Alpha)
                .SequenceEqual(new byte[] { 0, 51, 102, 153, 204, 255 }))
            throw new Exception("Canceling match-end dialogue should play the authored fade once before settlement.");
        Console.WriteLine("PASS decisive match-end dialogue defers fade and settlement until it finishes");

        const string hiddenMotif = "reference/outro-hidden-dialogue.def";
        File.WriteAllText(Path.Combine(game, hiddenMotif), "[Dialogue Info]\nenabled = 0\n");
        var (hidden, hiddenScreen) = Load(hiddenMotif);
        var hiddenFrames = new List<CombatFrame>();
        for (int tick = 0; tick < 600 && !hidden.Complete; tick++)
            hiddenFrames.Add(hidden.IntroPending ? hidden.StepIntro() : hidden.Step(new(hidden.NextFrame, default, default)));
        if (!hidden.Complete || hiddenFrames.Any(frame => frame.Dialogue is not null || frame.HideHud) ||
            !hiddenFrames.Any(frame => frame.Round.Number == 1 && hiddenScreen.FadeOutAt(frame) is not null) ||
            hiddenFrames.Any(frame => frame.Round.Number == 2 && hiddenScreen.FadeOutAt(frame) is not null) ||
            !hiddenFrames.Any(frame => frame.Player1.DebugClipboard?.FirstOrDefault() == "dialogue=0") ||
            hiddenFrames.Any(frame => frame.Player1.DebugClipboard?.FirstOrDefault() == "dialogue=1"))
            throw new Exception("Disabled dialogue art must settle an authored ending without the normal final-round fade.");
        Console.WriteLine("PASS disabled dialogue layout keeps the original final-round transition");

        (FightingMatch Match, FightScreenRound Screen) Load(string motifPath)
        {
            var definition = MatchDefinition.Load(game, speaker, fighter, "stages/robot-duel.def", fight,
                "reference/config.ini", roundTimeTicks: 8, matchWins: 2, maxDraws: 0, motifDefinition: motifPath);
            var presenter = FightScreenRound.Load(new FightScreenContent(startup, definition))
                ?? throw new Exception("Expected the Fight DEF's round presenter.");
            return (definition.StartLive(783), presenter);
        }
    }

    private static void CheckDialogueRngTrace(string game, CombatFrame opening)
    {
        var scenario = Path.Combine(game, "outro-rng-scenario.json");
        var output = Path.Combine(game, "outro-rng-trace.json");
        File.WriteAllText(scenario, """
            {"schema":1,"id":"outro-rng","entry":"game","limits":{"ui":0,"battle":1},
             "input":[],"stop":{"domain":"battle","tick":0}}
            """);
        var run = BehaviorAcceptanceRun.Open(scenario, output);
        run.ObserveBattle(opening, winnerTeam: null);

        using var trace = JsonDocument.Parse(File.ReadAllBytes(output));
        var observations = trace.RootElement.GetProperty("observations");
        var end = observations.EnumerateArray().Single(row => row.GetProperty("phase").GetString() == "end")
            .GetProperty("values");
        var motif = observations.EnumerateArray().Single(row => row.GetProperty("phase").GetString() == "motif-end")
            .GetProperty("values");
        int beforeMotif = end.GetProperty("rng_state").GetInt32();
        int afterMotif = motif.GetProperty("rng_state").GetInt32();
        if (!run.Passed || !motif.GetProperty("dialogue_active").GetBoolean() ||
            beforeMotif == afterMotif || (long)beforeMotif * 16807 % int.MaxValue != afterMotif ||
            afterMotif != opening.RngState)
            throw new Exception("Battle end must capture the RNG before the dialogue owner draw, and motif end after it.");
    }

    private static void CheckCommittedDemoReturns(string game, CombatFrame frame)
    {
        var scenario = Path.Combine(game, "demo-return-scenario.json");
        var output = Path.Combine(game, "demo-return-trace.json");
        File.WriteAllText(scenario, """
            {"schema":1,"id":"demo-return","entry":"game","limits":{"ui":9,"battle":3},
             "input":[],"stop":{"domain":"ui","tick":8}}
            """);
        var run = BehaviorAcceptanceRun.Open(scenario, output);
        Refresh("title", 0);
        run.ObserveBattle(frame, winnerTeam: null, mode: "demo");
        run.ObserveDemoEnd((0, default, 1));
        Refresh("title", 1, presentations: 0);
        Refresh("title", 2);
        Refresh("title", 3);
        run.ObserveBattle(frame, winnerTeam: null, mode: "demo");
        run.ObserveDemoEnd((0, default, 1));
        run.ObserveDemoRanking([]);
        Refresh("ranking", 4, demoRanking: true);
        Refresh("ranking", 5, demoRanking: true);
        Refresh("opening", 6);
        Refresh("title", 7);
        Refresh("ranking", 8);

        using var trace = JsonDocument.Parse(File.ReadAllBytes(output));
        var root = trace.RootElement;
        var uiEvents = root.GetProperty("events").EnumerateArray().Where(row =>
            row.GetProperty("domain").GetString() == "ui" && row.GetProperty("phase").GetString() == "end")
            .ToArray();
        var expected = new[] { ("group_changed", 0), ("demo-title-return", 2), ("return_to_ui", 2),
            ("demo-ranking", 4), ("mode_changed", 4), ("return_to_ui", 4),
            ("demo-title-return", 7), ("demo-cycle-complete", 7), ("mode_changed", 7) };
        var actual = uiEvents.Select(row =>
            (row.GetProperty("key").GetString(), row.GetProperty("tick").GetInt32())).ToArray();
        if (!run.Passed || !actual.SequenceEqual(expected))
            throw new Exception($"Each settled demo should return on its first committed UI refresh, in reference event order. " +
                $"Completion: {root.GetProperty("completion").GetString()}; actual: {string.Join(", ", actual)}.");

        var returns = uiEvents.Where(row => row.GetProperty("key").GetString() == "return_to_ui").ToArray();
        var committed = root.GetProperty("observations").EnumerateArray().Where(row =>
            row.GetProperty("domain").GetString() == "ui" && row.GetProperty("phase").GetString() == "end").ToArray();
        foreach (var returned in returns)
        {
            int tick = returned.GetProperty("tick").GetInt32();
            var context = returned.GetProperty("values");
            var sample = committed.Single(row => row.GetProperty("tick").GetInt32() == tick).GetProperty("values");
            string expectedStage = tick == 2 ? "title" : "ranking";
            string expectedMode = tick == 2 ? "" : "demo";
            if (context.GetProperty("group").GetString() != "title_info" ||
                context.GetProperty("mode").GetString() != expectedMode ||
                sample.GetProperty("group").GetString() != "title_info" ||
                sample.GetProperty("mode").GetString() != expectedMode ||
                sample.GetProperty("stage").GetString() != expectedStage)
                throw new Exception("The demo return should record the actual host group, mode and committed stage.");
        }

        foreach (int tick in new[] { 5, 6, 7 })
        {
            var sample = committed.Single(row => row.GetProperty("tick").GetInt32() == tick).GetProperty("values");
            if (sample.GetProperty("group").GetString() != "title_info" ||
                sample.GetProperty("mode").GetString() != (tick == 7 ? "" : "demo"))
                throw new Exception("The demo should own the ranking and its intro until title commits.");
        }
        var normalRanking = committed.Single(row => row.GetProperty("tick").GetInt32() == 8).GetProperty("values");
        if (normalRanking.TryGetProperty("mode", out _) || normalRanking.TryGetProperty("group", out _))
            throw new Exception("A normal ranking refresh inherited the preceding demo's context.");
        Console.WriteLine("PASS committed attract ranking retains demo context and clears it on title return");

        void Refresh(string stage, int tick, int presentations = 1, bool demoRanking = false)
        {
            run.StepUi(stage, null, tick, static (_, _) => { });
            (string Group, string Mode)? context = stage != "ranking" ? ("title_info", "") :
                demoRanking ? ("title_info", "demo") : null;
            run.ObserveUiRefresh(stage, tick, presentations,
                initialGroup: tick == 0 ? "title_info" : null, demoReturnContext: context);
        }
    }

    private static void CheckAssertions(string game, string fighter, string fight)
    {
        string definitionPath = Path.Combine(game, fighter);
        string definition = File.ReadAllText(definitionPath);
        string script = Path.Combine(Path.GetDirectoryName(definitionPath)!, "announcement-assertions.cns");
        File.WriteAllText(definitionPath, definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = announcement-assertions.cns"));
        File.WriteAllText(script, """
            [StateDef -2]
            [State -2, Hold an announced round]
            type = AssertSpecial
            trigger1 = TeamSide = 1 && RoundTime = [3,4]
            flag = RoundFreeze

            [State -2, Suppress the result after timeout]
            type = AssertSpecial
            trigger1 = TeamSide = 1 && RoundState >= 3
            flag = SkipKODisplay
            flag2 = SkipWinDisplay
            """);
        try
        {
            var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", fight,
                "reference/config.ini", roundTimeTicks: 8, matchWins: 1, maxDraws: 0).StartLive(783);
            var frames = new List<CombatFrame>();
            while (!match.Complete)
                frames.Add(match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default)));

            CheckClock(frames, "round freeze", a => (a.RoundTick, a.RoundVisible), 3,
                [new(1, true), new(1, true), new(1, true), new(2, true)]);
            if (frames.FindIndex(frame => frame.RoundState == 2 && frame.Player1.Control) != 8 ||
                frames[15].Round.Finish != RoundFinish.TimeDraw ||
                frames.Exists(frame => frame.Round.Announcements is not { FinishTick: -1, ResultTick: -1 }))
                throw new Exception("RoundFreeze or the authored finish and result suppression changed the wrong clocks.");
        }
        finally { File.WriteAllText(definitionPath, definition); }
    }

    private static void CheckTeamResult(string game, string fighter)
    {
        const string fight = "reference/team-announcements.def";
        File.WriteAllText(Path.Combine(game, "reference/banner-font.def"), "[Def]\ntype = bitmap\n");
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, "reference/fight.def"))
            .Replace("[Files]\n", "[Files]\nfont0 = banner-font.def\n")
            .Replace("[Round]\n", """
                [Round]
                win.time = 2
                win.sndtime = 3
                p1.win.text = "%s"
                p1.win.font = 0,0,1
                p1.win.displaytime = 3
                p1.win.snd = 10,0
                p1.win2.text = "%d:%s and %d:%s"
                p1.win2.font = 0,0,1
                p1.win2.displaytime = 5
                p1.win2.snd = 10,2
                win2.bg0.spr = 8000,1
                p1.win2.top.spr = 8000,2
                p1.win3.text = "P1-only three-player override"
                p1.win3.font = 0,0,1
                p1.win3.displaytime = 9
                p2.win4.text = "%s / %s / %s / %s"
                p2.win4.font = 0,0,1
                p2.win4.displaytime = 4
                p2.win4.snd = 10,4
                p1.ai.lose2.text = "Players %s and %s won"
                p1.ai.lose2.font = 0,0,1
                p1.ai.lose2.displaytime = 6
                p1.ai.lose2.snd = 11,2
                p1.ai.win2.text = "CPU won against %s and %s"
                p1.ai.win2.font = 0,0,1
                p1.ai.win2.displaytime = 5
                p1.ai.win2.snd = 12,2

                """));
        string folder = Path.GetDirectoryName(fighter)!;
        string baseline = File.ReadAllText(Path.Combine(game, fighter));
        string leader = Character("Slate");
        string partner = Character("Copper");
        string amber = Character("Amber");
        string cobalt = Character("Cobalt");
        string opponent = Character("Reed", shortLife: true);
        string teammate = Character("Flax", shortLife: true);
        File.WriteAllText(Path.Combine(game, folder, "banner-life.cns"), """
            [Statedef -2]
            [State -2, Short round loser]
            type = LifeSet
            trigger1 = RoundState = 2
            value = 25
            """);
        var startup = DesktopStartup.Load(game, ["-config", "reference/config.ini"], persist: false);
        var setup = new MatchSetup(leader, opponent, "stages/robot-duel.def", fight, "reference/config.ini", 8)
        {
            MatchWins = 1,
            MaxDraws = 0,
        };
        CheckBanner(setup with { Player1SimulPartners = [new(partner, 1, 6)] },
            "Two-member winner banner", (RoundResultAnnouncementKind.Win, 0, 2), "1:Slate and 3:Copper",
            [2, 3, 4, 5], (10, 2), [1, 2]);
        CheckBanner(setup with { Player1TagPartners = [new(partner, 1, 6), new(amber, 1, 6)] },
            "Tag all-side two-member fallback", (RoundResultAnnouncementKind.Win, 0, 3), "1:Slate and 3:Copper",
            [2, 3, 4, 5], (10, 2), [1, 2]);
        CheckBanner(setup with { Player1 = opponent, Player2 = leader,
                Player2TagPartners = [new(partner, 1, 6), new(amber, 1, 6), new(cobalt, 1, 6)] },
            "Four-member winner banner", (RoundResultAnnouncementKind.Win, 1, 4), "Slate / Copper / Amber / Cobalt",
            [2, 3, 4], (10, 4), []);
        CheckBanner(setup with { Player1SimulPartners = [new(partner, 1, 0)] },
            "Mixed-control team beats AI", (RoundResultAnnouncementKind.AiLose, 0, 2), "Players Slate and Copper won",
            [2, 3, 4, 5, 6], (11, 2), []);
        CheckBanner(setup with { Player1 = opponent, Player2 = leader, Player1SimulPartners = [new(teammate, 1, 0)] },
            "AI beats the mixed-control team", (RoundResultAnnouncementKind.AiWin, 0, 2), "CPU won against Reed and Flax",
            [2, 3, 4, 5], (12, 2), []);
        CheckBanner(setup with { Player1TurnsReserves = [new(partner, 1)],
                ModeContext = new(1, 1) { Player1TurnsOffset = 1 } },
            "Turns active member banner", (RoundResultAnnouncementKind.Win, 0, 1), "Copper", [2, 3], (10, 0), []);
        Console.WriteLine("PASS team result uses the selected variant's names, artwork, sound and clock");

        string Character(string name, bool shortLife = false)
        {
            string path = Path.Combine(folder, $"banner-{name.ToLowerInvariant()}.def");
            string data = baseline.Replace("Robot Duelist", name);
            if (shortLife) data = data.Replace("[Files]\n", "[Files]\nst5 = banner-life.cns\n");
            File.WriteAllText(Path.Combine(game, path), data);
            return path;
        }

        void CheckBanner(MatchSetup selection, string label, (RoundResultAnnouncementKind Kind, int Side, int Size) expected,
            string caption, int[] expectedTicks, (int Group, int Number) sound, int[] sprites)
        {
            var definition = selection.Load(game);
            var screen = FightScreenRound.Load(new FightScreenContent(startup, definition))
                ?? throw new Exception("The team Fight DEF did not load any announcements.");
            var match = definition.StartLive(783, 5, 5);
            var frames = new List<CombatFrame>();
            while (!match.Complete && frames.Count < 240)
                frames.Add(match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default)));

            var visible = frames.Where(frame => frame.Round.Announcements.ResultVisible).ToArray();
            var captions = visible.Select(frame => screen.LayersAt(frame).Single(layer => layer.Font is not null).Caption).ToArray();
            if (!match.Complete || visible.Length == 0 || captions.Any(value => value != caption))
                throw new Exception($"{label}: expected '{caption}', got [{string.Join(", ", captions)}].");
            var ticks = visible.Select(frame => frame.Round.Announcements).ToArray();
            if (ticks.Any(tick => (tick.ResultKind, tick.ResultSide, tick.ResultTeamSize) != expected) ||
                !ticks.Select(tick => tick.ResultTick).SequenceEqual(expectedTicks))
                throw new Exception($"{label}: selected the wrong variant or displayed it on the wrong ticks.");
            var artwork = screen.LayersAt(visible[0]).Where(layer => layer.Art is not null)
                .Select(layer => layer.Art!.Sprite.Number);
            if (!artwork.SequenceEqual(sprites))
                throw new Exception($"{label}: expected the chosen variant's authored artwork.");
            var cues = frames.SelectMany((frame, index) => screen.SoundsAt(frame, index == 0 ? null : frames[index - 1].Round)
                .Select(cue => (frame.Round.Announcements.ResultTick, cue.Group, cue.Number))).ToArray();
            if (!cues.SequenceEqual([(3, sound.Group, sound.Number)]))
                throw new Exception($"{label}: expected one result sound at tick 3.");
        }
    }

    private static void CheckClock(List<CombatFrame> frames, string stage, Func<RoundAnnouncementFrame, (int, bool)> clock,
        int start, (int, bool)[] expected)
    {
        for (int i = 0; i < expected.Length; i++)
        {
            int tick = start + i;
            var actual = clock(frames[tick].Round.Announcements);
            if (actual != expected[i]) throw new Exception($"Announcement '{stage}' at tick {tick}: expected {expected[i]}, got {actual}.");
        }
    }
}
