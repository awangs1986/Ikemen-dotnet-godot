using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class MatchMusicChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        var stageFile = Path.Combine(game, setup.Stage);
        var fighterFile = Path.Combine(game, Path.GetDirectoryName(setup.Player1)!, "body.cns");
        string originalStage = File.ReadAllText(stageFile), originalFighter = File.ReadAllText(fighterFile);
        try
        {
            WriteFighter();
            var anyRound = Load(1).Start(783);
            AdvanceToFirstLowSample(anyRound, round: 1, lowSlot: 2);
            // Exactly 30% qualifies. The stage reads life before the current frame's scripts.
            var branch = anyRound.CaptureSnapshot().Restore();
            Next(anyRound);
            Next(branch);
            ExpectTrack(anyRound, "low.wav");
            ExpectTrack(branch, "low.wav");
            if (anyRound.RngState != branch.RngState)
                throw new Exception("The low-life transition in a restored match changed its random draw.");
            int selectedRandom = anyRound.RngState;
            for (int index = 0; index < 10; index++) Next(anyRound);
            ExpectTrack(anyRound, "low.wav");
            if (anyRound.RngState != selectedRandom)
                throw new Exception("Low-life music drew again after healing and dropping below the threshold.");
            AdvanceToRound(anyRound, 2);
            ExpectTrack(anyRound, "round.wav");
            AdvanceToFirstLowSample(anyRound, round: 2, lowSlot: 2);
            Next(anyRound);
            ExpectTrack(anyRound, "low.wav");

            var decisiveOnly = Load(0).Start(783);
            AdvanceToFirstLowSample(decisiveOnly, round: 1, lowSlot: 2);
            Next(decisiveOnly);
            ExpectTrack(decisiveOnly, "round.wav");
            AdvanceToRound(decisiveOnly, 2);
            AdvanceToFirstLowSample(decisiveOnly, round: 2, lowSlot: 2);
            Next(decisiveOnly);
            ExpectTrack(decisiveOnly, "low.wav");

            var localized = Load(1, ratio: "0.25", section: "en.Music").Start(783);
            AdvanceToFirstLowSample(localized, round: 1, lowSlot: 2);
            Next(localized);
            ExpectTrack(localized, "round.wav");

            var team = Load(1, setup with { Player2SimulPartners = [new SimulPartner(setup.Player2)] }).Start(783);
            var lowLeader = AdvanceToFirstLowSample(team, round: 1, lowSlot: 2);
            if (lowLeader.FindPlayer(4)?.Life != 130)
                throw new Exception("The Simul partner began the threshold check at the wrong life.");
            var lowPartner = AdvanceToFirstLowSample(team, round: 1, lowSlot: 4);
            if (lowPartner.Player2.Life != 39)
                throw new Exception("The leader and partner must both be at the threshold.");
            Next(team);
            ExpectTrack(team, "low.wav");

            WriteFighter(bothSidesLow: true);
            var priority = Load(1, setup with
            {
                MusicOverrides = new([], ["life.music = first.wav"], ["life.music = second.wav"]),
            }).Start(783);
            var bothLow = AdvanceToFirstLowSample(priority, round: 1, lowSlot: 2);
            if (bothLow.Player1.Life != 39)
                throw new Exception("Both sides must reach the threshold on the same frame.");
            Next(priority);
            ExpectTrack(priority, "second.wav");
            Console.WriteLine("PASS low-life music follows the stage threshold, match point, team life, P2 priority and round reset");
        }
        finally
        {
            File.WriteAllText(fighterFile, originalFighter);
            File.WriteAllText(stageFile, originalStage);
        }

        CheckScriptMusic(game, setup, stageFile, fighterFile, originalStage, originalFighter);
        CheckScriptReadback(game, setup);

        MatchDefinition Load(int trigger, MatchSetup? selected = null, string ratio = "0.3", string section = "Music")
        {
            File.WriteAllText(stageFile, originalStage + $"""

                [{section}]
                bgmusic = round.wav
                life.bgmusic = low.wav
                bgmratio = {ratio}
                bgmtrigger = {trigger}
                """);
            return ((selected ?? setup) with { RoundTimeTicks = 30, MatchWins = 2 }).Load(game);
        }

        void WriteFighter(bool bothSidesLow = false)
        {
            string leads = bothSidesLow ? "PlayerNo <= 2" : "PlayerNo = 2";
            File.WriteAllText(fighterFile, originalFighter + $"""

                [Statedef -2]
                [State -2, Count playable frames]
                type = VarAdd
                trigger1 = RoundState = 2
                v = 59
                value = 1

                [State -2, Just above 30 percent]
                type = LifeSet
                triggerall = {leads}
                trigger1 = Var(59) = 2
                value = 40

                [State -2, First threshold crossing]
                type = LifeSet
                triggerall = {leads}
                trigger1 = Var(59) = 4
                trigger2 = Var(59) = 9
                value = 39

                [State -2, Temporary healing]
                type = LifeSet
                triggerall = {leads} && NumPartner = 0
                trigger1 = Var(59) = 7
                value = 100

                [State -2, The second member drops later]
                type = LifeSet
                triggerall = PlayerNo = 4
                trigger1 = Var(59) = 10
                value = 39
                """);
        }
    }

    private static void CheckScriptMusic(string game, MatchSetup setup, string stageFile, string fighterFile,
        string originalStage, string originalFighter)
    {
        const string motif = "reference/script-music.def";
        string motifPath = Path.Combine(game, motif);
        string trackPath = Path.Combine(Path.GetDirectoryName(fighterFile)!, "direct-script.wav");
        string[] sources = ["match.cue.bgm", "stagedef.cue.bgm", "charparams.cue.bgm",
            "stageparams.cue.bgm", "launchparams.cue.bgm", "motif.cue.bgm"];
        string[] expected = ["launch.wav", "stage.wav", "char.wav", "stageparams.wav", "launch.wav", "motif.wav"];
        try
        {
            File.WriteAllText(stageFile, originalStage + "\n[Music]\ncue.bgm = stage.wav\ncue.bgm.volume = 65\n");
            File.WriteAllText(motifPath, "[Music]\ncue.bgm = motif.wav\n");
            File.WriteAllBytes(trackPath, []);
            var script = new System.Text.StringBuilder(originalFighter).AppendLine().AppendLine("[Statedef -2]");
            script.AppendLine("""
                [State -2, Modify before opening a track]
                type = ModifyBGM
                trigger1 = PlayerNo = 1 && GameTime = 7
                volume = Random
                """);
            for (int index = 0; index < sources.Length; index++)
                script.AppendLine($"""
                    [State -2, Select music]
                    type = PlayBGM
                    trigger1 = PlayerNo = 1 && GameTime = {index + 8}
                    source = "{sources[index]}"
                    """);
            script.AppendLine("""
                [State -2, File replaces the source but inherits its options]
                type = PlayBGM
                trigger1 = PlayerNo = 1 && GameTime = 14
                source = "stagedef.cue.bgm"
                bgm = "direct-script.wav"
                startposition = 2000
                freqmul = 2
                loopcount = 3

                [State -2, Update volume only]
                type = PlayBGM
                trigger1 = PlayerNo = 1 && GameTime = 14
                volume = 42

                [State -2, Update optional music fields in order]
                type = ModifyBGM
                trigger1 = PlayerNo = 1 && GameTime = 14
                volume = 60
                loopend = 2147483648
                position = -1
                freqmul = 0

                [State -2, Explicit stop overrides a selected file]
                type = PlayBGM
                trigger1 = PlayerNo = 1 && GameTime = 14
                source = "stagedef.cue.bgm"
                bgm = ""

                [State -2, Modify after the stream stopped]
                type = ModifyBGM
                trigger1 = PlayerNo = 1 && GameTime = 15
                volume = Random
                """);
            File.WriteAllText(fighterFile, script.ToString());
            var scriptedSetup = setup with
            {
                Motif = motif,
                MusicOverrides = new(["cue.music = stageparams.wav"], ["cue.music = char.wav"], [])
                {
                    Launch = ["cue.music = launch.wav"]
                },
            };
            var definition = scriptedSetup.Load(game);
            var match = definition.StartLive(783);
            CombatFrame Step(FightingMatch battle) => battle.IntroPending ? battle.StepIntro() : Next(battle);
            for (int tick = 0; tick < 14; tick++)
            {
                int before = match.RngState;
                var frame = Step(match);
                var events = frame.MusicCommands;
                if (tick == 7 && (events.Count != 0 || frame.RngState != before))
                    throw new Exception("ModifyBGM evaluated Random before the first successful music open.");
                if (tick >= 8 && (events.Single() as CombatMusicCommand.Play)?.Track.FileName != expected[tick - 8])
                    throw new Exception($"PlayBGM resolved the wrong source on tick {tick}.");
            }
            var restored = match.CaptureSnapshot().Restore();
            var commands = Step(match).MusicCommands;
            var lastTick = commands.ToArray();
            if (commands is not
                [CombatMusicCommand.Play { Track: { FileName: "direct-script.wav", Path: not null, Volume: 65,
                    StartPosition: 2000, Frequency: 2, LoopCount: 3 } }, CombatMusicCommand.SetVolume { Percent: 42 },
                    CombatMusicCommand.Modify { Volume: 60, LoopStart: null, LoopEnd: 2147483648, Position: -1, Frequency: 0 },
                    CombatMusicCommand.Stop] ||
                !commands.SequenceEqual(Step(restored).MusicCommands))
                throw new Exception("PlayBGM lost the tick's command order or snapshot state.");

            var afterStop = match.CaptureSnapshot().Restore();
            var afterStopCommands = Step(match).MusicCommands;
            if (afterStopCommands is not [CombatMusicCommand.Modify { Volume: not null }] ||
                !afterStopCommands.SequenceEqual(Step(afterStop).MusicCommands) ||
                match.RngState != afterStop.RngState || Step(match).MusicCommands.Count != 0 ||
                !commands.SequenceEqual(lastTick))
                throw new Exception("Stopping a track discarded the controller or changed the restored RNG draw.");

            var failedToOpen = definition.StartLive(783, 0, 0, null, 0, new(false, _ => false));
            for (int tick = 0; tick <= 15; tick++)
                if (Step(failedToOpen).MusicCommands.Any(command => command is CombatMusicCommand.Modify))
                    throw new Exception("ModifyBGM ran even though no decoder accepted a track.");

            var openedInMenu = definition.StartLive(783, 0, 0, null, 0, new(true, _ => false));
            CombatFrame? menuMusic = null;
            for (int tick = 0; tick <= 7; tick++) menuMusic = Step(openedInMenu);
            if (menuMusic?.MusicCommands is not [CombatMusicCommand.Modify { Volume: not null }])
                throw new Exception("The match lost the music controller already opened by the menu.");

            var versus = (scriptedSetup with
            {
                MusicOverrides = scriptedSetup.MusicOverrides! with { Stage = [], Launch = null, CharacterVictoryOnly = true },
            }).Load(game).StartLive(783);
            for (int tick = 0; tick <= 10; tick++)
            {
                var frame = Step(versus);
                if (tick is not (8 or 10)) continue;
                var expectedFile = tick == 8 ? "stage.wav" : "char.wav";
                if ((frame.MusicCommands.Single() as CombatMusicCommand.Play)?.Track.FileName != expectedFile)
                    throw new Exception("Versus must keep the character row available separately from automatic stage music.");
            }
            Console.WriteLine("PASS PlayBGM resolves six sources and ModifyBGM follows the controller lifecycle across snapshots");
        }
        finally
        {
            File.WriteAllText(stageFile, originalStage);
            File.WriteAllText(fighterFile, originalFighter);
            File.Delete(motifPath);
            File.Delete(trackPath);
        }
    }

    internal static void CheckScriptReadback(string game, MatchSetup setup)
    {
        string fighterFile = Path.Combine(game, Path.GetDirectoryName(setup.Player1)!, "body.cns");
        string original = File.ReadAllText(fighterFile);
        try
        {
            File.WriteAllText(fighterFile, original + """

                [Statedef -2]
                [State -2, calc transport sample and metadata without consulting the mixer]
                type = LifeSet
                triggerall = PlayerNo = 1
                trigger1 = BgmVar(filename) = "MUSIC/TEST.WAV"
                trigger1 = BgmVar(filename) != "music/other.wav"
                trigger1 = BgmVar(length) = 10000
                trigger1 = BgmVar(loop) = 1 && BgmVar(loopcount) = -1
                trigger1 = BgmVar(loopstart) = 500 && BgmVar(loopend) = 4000
                trigger1 = BgmVar(startposition) = 120 && BgmVar(volume) = 80
                value = BgmVar(position)

                [State -2, metadata remains readable when no transport is available]
                type = LifeSet
                trigger1 = PlayerNo = 1 && BgmVar(length) = 0 && BgmVar(position) = 0
                value = BgmVar(volume) + 5

                """);
            var definition = setup.Load(game);
            var match = definition.StartLive(783);
            var observed = new CombatMusicScriptState("music/test.wav", 1, 120, 80,
                new(10000, 123, 500, 4000, -1));
            match.ObserveMusicScriptState(observed);
            var restored = match.CaptureSnapshot().Restore();
            CombatFrame Step(FightingMatch fight) => fight.IntroPending ? fight.StepIntro() : Next(fight);
            if (Step(match).Player1.Life != 123 || Step(restored).Player1.Life != 123)
                throw new Exception("CNS readback failed or a snapshot did not rebind its music state.");

            match.ObserveMusicScriptState(observed with { Transport = observed.Transport!.Value with { Position = 71 } });
            if (Step(match).Player1.Life != 71 || Step(restored).Player1.Life != 123)
                throw new Exception("A new source position was not visible or altered an independent snapshot.");

            match.ObserveMusicScriptState(observed with { Transport = null, Volume = 39 });
            if (Step(match).Player1.Life != 44)
                throw new Exception("Unavailable source frames were not zero or lost transport-independent metadata.");

            var sync = definition.Start(783, 0, 0, null, 0, default, synchronizedInput: true);
            sync.ObserveMusicScriptState(observed);
            if (Step(sync).Player1.Life != 5)
                throw new Exception("Device-local transport changed synchronized script state.");
            Console.WriteLine("PASS BgmVar consumes source frames and metadata; fork isolates samples, synchronized play does not branch on device state");
        }
        finally
        {
            File.WriteAllText(fighterFile, original);
        }
    }

    private static CombatFrame Next(FightingMatch match) => match.Step(new(match.NextFrame, InputBits.None, InputBits.None));

    private static CombatFrame AdvanceToFirstLowSample(FightingMatch match, int round, int lowSlot)
    {
        for (int index = 0; index < 30; index++)
        {
            ExpectTrack(match, "round.wav");
            var frame = Next(match);
            if (frame.Round.Number == round && frame.FindPlayer(lowSlot)?.Life == 39)
            {
                ExpectTrack(match, "round.wav");
                return frame;
            }
        }
        throw new Exception($"Round {round}, slot {lowSlot}: life did not reach the threshold.");
    }

    private static void AdvanceToRound(FightingMatch match, int number)
    {
        for (int index = 0; index < 600; index++)
            if (Next(match).Round.Number == number) return;
        throw new Exception($"Match did not reach round {number}.");
    }

    private static void ExpectTrack(FightingMatch match, string expected)
    {
        if (match.StageMusic?.FileName != expected)
            throw new Exception($"Music at input frame {match.NextFrame}: expected {expected}, got {match.StageMusic?.FileName}.");
    }
}
