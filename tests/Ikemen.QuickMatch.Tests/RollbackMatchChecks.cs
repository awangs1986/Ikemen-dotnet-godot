using System.IO.Compression;
using System.Security.Cryptography;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class RollbackMatchChecks
{
    internal static void Run(string testRoot)
    {
        string game = Path.Combine(testRoot, "rollback-match");
        ZipFile.ExtractToDirectory(Path.Combine(AppContext.BaseDirectory, "duel.zip"), game);
        string config = Path.Combine(game, "reference/config.ini");
        File.WriteAllText(config, File.ReadAllText(config).Replace("[Options]", "[Options]\nRedLife = 1"));
        string fight = Path.Combine(game, "reference/fight.def");
        File.WriteAllText(fight, File.ReadAllText(fight).Replace("slow.time = 0", "slow.time = 12\nslow.speed = 0.25\nslow.fadetime = 4"));
        File.AppendAllText(Path.Combine(game, "chars/hit-confirm/common.cns"), """


            [Statedef -2]
            [State -2, Verify fractional scoring]
            type = ScoreAdd
            trigger1 = StateNo = 200 && Time = 1 && PlayerNo = 1
            value = ifelse(TeamSide = 1, 12.75, -1.25)
            """);

        const string fighter = "chars/hit-confirm/robot.def";
        var definition = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini", roundTimeTicks: 720, matchWins: 1);
        var online = new RollbackMatch(definition.StartRollback(783, preMatchTime: 849, connectionTime: 306), 60);
        // The TCP phase retains 306, and the first completed collision tick adds one.
        if (online.Advance(Sample(0)).Checksum != 0x480e0ee6)
            throw new Exception("The checksum must include the synchronized connection time without adding the screenpack time.");

        var match = new RollbackMatch(definition.StartRollback(783, preMatchTime: 0, connectionTime: 0), 60);
        const int passes = 159, rewindPass = 85, branchPass = 12;
        RollbackMatch? checkpoint = null, branchPoint = null;
        var observed = new RollbackMatchFrame[passes];
        using var trace = new MemoryStream();
        using var writer = new BinaryWriter(trace);
        for (int pass = 0; pass < observed.Length; pass++)
        {
            if (pass == rewindPass) checkpoint = match.Fork();
            if (pass == branchPass) branchPoint = match.Fork();
            observed[pass] = match.Advance(Sample(pass));
            writer.Write(observed[pass].Checksum);
        }

        // Ikemen GO 81c6da71, captured at the call to GGPO AdvanceFrame after each simulation pass.
        const string original = "EBBC1A6A90E10F3AA251DB91519A428C31FCF998CE4784941F0FC4D8D702D4F2";
        string digest = Convert.ToHexString(SHA256.HashData(trace.ToArray()));
        if (digest != original || !match.Match.Complete || match.Match.WinnerTeam != 1)
            throw new Exception($"Original rollback match checksum sequence or KO result differs: {digest}.");
        if (observed[rewindPass].Combat is not null || observed[rewindPass - 2].Combat is null ||
            observed[rewindPass].Checksum != observed[rewindPass - 1].Checksum)
            throw new Exception("The slowdown fixture must include intermediate checks without a new combat tick.");

        var restored = checkpoint!.Fork();
        for (int pass = rewindPass; pass < passes; pass++)
        {
            var repeat = restored.Advance(Sample(pass));
            var expected = observed[pass];
            if (repeat.Checksum != expected.Checksum || repeat.Combat?.Tick != expected.Combat?.Tick ||
                repeat.AtPresentationBoundary != expected.AtPresentationBoundary || !repeat.Announcements.SequenceEqual(expected.Announcements))
                throw new Exception($"Rollback resumed at a different phase after the checkpoint, at pass {pass}.");
        }
        Console.WriteLine("PASS original GGPO match checksums through fractional score, hitstop, KO slowdown and checkpoint restoration");

        RepeatSameCheckpoint();

        const string musicDefinition = "reference/rollback-results-music.def";
        File.WriteAllText(Path.Combine(game, musicDefinition), "[Music]\ncontinue.bgm = continue.wav\n");
        var music = BackgroundMusic.ForStage(game, musicDefinition);
        int musicSeed = match.Match.RngState;
        var track = match.Match.SelectPostMatchMusic(music, "continue");
        // common.go RandI(0, 0) still consumes one sample for a single authored cue.
        if (musicSeed != 783 || track?.FileName != "continue.wav" || match.Match.RngState != 13159881)
            throw new Exception("Continue music must consume one sample of the confirmed match RNG.");
        Console.WriteLine("PASS Continue music advances the original RNG even with a single cue");

        var startup = DesktopStartup.Load(game, ["-config", "reference/config.ini"], persist: false);
        var continueLayout = ScreenpackContinue.Load(startup) with { Legacy = false, EndMarker = new(1733, new(-1, 0)) };
        var countdown = new ContinuePlayback(continueLayout, 1);
        for (int tick = 0; tick < 1733; tick++) countdown.Advance(ContinueInput.None, animationLength: 0);
        if (!countdown.Advance(ContinueInput.None, animationLength: 0) || !countdown.EndMusic || countdown.Accepted != false)
            throw new Exception("The neutral Continue timer must end at the stock terminal cue.");
        var endMusic = match.Match.SelectPostMatchMusic(BackgroundMusic.ForMotif(startup), "continue.end");
        // GO uses an empty default Music candidate and advances 13159881 to 2134787973.
        if (endMusic is not null || match.Match.RngState != 2134787973)
            throw new Exception($"The silent Continue expiry cue must advance the match RNG once, got {match.Match.RngState}.");
        Console.WriteLine("PASS the silent Continue expiry advances the confirmed match RNG");

        var resultsMusic = match.Match.SelectPostMatchMusic(BackgroundMusic.ForMotif(startup), "results");
        if (resultsMusic is not null || match.Match.RngState != 1372171782)
            throw new Exception("Fallback Results music must consume one sample from the confirmed match RNG.");
        Console.WriteLine("PASS silent Results music consumes the original RNG draw");

        CheckSimulSharedPower(game, definition.Setup);
        CheckCpuTimeoutCommand(game, definition.Setup);
        CheckStageAttachment(game, definition.Setup);

        void RepeatSameCheckpoint()
        {
            var saved = branchPoint!;
            long tick = saved.Match.NextFrame;
            int rng = saved.Match.RngState;
            int time = saved.Match.GameTime;
            var alternative = saved.Fork();
            bool changedMotion = false;
            for (int pass = branchPass; pass < passes && !alternative.Match.Complete; pass++)
            {
                var frame = alternative.Advance(new(pass, InputBits.Left, InputBits.None));
                if (frame.Combat is { } actual && observed[pass].Combat is { } expected &&
                    (actual.Player1.State != expected.Player1.State || actual.Player1.Position != expected.Player1.Position))
                    changedMotion = true;
            }
            if (!changedMotion || alternative.Match.WinnerTeam == 1)
                throw new Exception("The alternative branch must change fighter motion and must not reproduce the P1 win.");

            for (int replay = 0; replay < 2; replay++)
            {
                var copy = saved.Fork();
                if (copy.Match.NextFrame != tick || copy.Match.GameTime != time || copy.Match.RngState != rng)
                    throw new Exception("The repeated restore started at a different frame or RNG state.");
                int outcomes = 0;
                for (int pass = branchPass; pass < passes; pass++)
                {
                    var actual = copy.Advance(Sample(pass));
                    var expected = observed[pass];
                    if (actual.Checksum != expected.Checksum ||
                        actual.AtPresentationBoundary != expected.AtPresentationBoundary ||
                        !actual.Announcements.SequenceEqual(expected.Announcements) ||
                        actual.Combat?.Tick != expected.Combat?.Tick ||
                        actual.Combat?.Player1.Position != expected.Combat?.Player1.Position ||
                        actual.Combat?.Player2.Life != expected.Combat?.Player2.Life ||
                        actual.Combat?.Round.MatchOver != expected.Combat?.Round.MatchOver)
                        throw new Exception($"Repeated restore {replay + 1} diverged at pass {pass}.");
                    if (copy.Match.Complete) outcomes++;
                }
                if (outcomes != 1 || copy.Match.WinnerTeam != 1 || copy.Match.RecordedScores != match.Match.RecordedScores)
                    throw new Exception("The restored sequence must reach the golden winner and recorded scores on one terminal pass.");
            }
            if (saved.Match.NextFrame != tick || saved.Match.GameTime != time || saved.Match.RngState != rng || saved.Match.Complete)
                throw new Exception("A detached replay mutated the original checkpoint.");
            Console.WriteLine($"PASS T56 repeated same-checkpoint B→A→A: pass {branchPass}, {passes - branchPass} matching passes per restore");
        }

        static TwoPlayerInputFrame Sample(int pass)
        {
            bool attack = pass % 26 < 4;
            return new(pass, InputBits.Right | (attack ? InputBits.A : InputBits.None), InputBits.None)
            {
                RoundSkipRequested = attack,
            };
        }
    }

    private static void CheckSimulSharedPower(string game, MatchSetup original)
    {
        File.AppendAllText(Path.Combine(game, "chars/hit-confirm/common.cns"), """


            [State -2, a Simul partner earns meter]
            type = PowerAdd
            trigger1 = RoundState = 2 && RoundNo = 1 && PlayerNo = 3 && Map(meterawarded) = 0
            value = 35

            [State -2, award meter only once]
            type = MapSet
            trigger1 = RoundState = 2 && RoundNo = 1 && PlayerNo = 3
            map = "meterawarded"
            value = 1
            """);
        const string individualConfig = "reference/simul-individual-power.ini";
        string config = File.ReadAllText(Path.Combine(game, original.Config!));
        File.WriteAllText(Path.Combine(game, individualConfig), config.Replace("[Options]", "[Options]\nTeam.PowerShare = 0"));
        var simul = original with
        {
            RoundTimeTicks = 45, MatchWins = 2, MaxDraws = 2,
            Player1SimulPartners = [new(original.Player1, 1)],
            Player2SimulPartners = [new(original.Player2, 2)],
        };
        var shared = new RollbackMatch(simul.Load(game).StartRollback(783, preMatchTime: 0, connectionTime: 0), 60);
        var individual = new RollbackMatch((simul with { Config = individualConfig }).Load(game)
            .StartRollback(783, preMatchTime: 0, connectionTime: 0), 60);
        int checkedRound = 0;
        for (int pass = 0; pass < 1000; pass++)
        {
            var input = new TwoPlayerInputFrame(pass, InputBits.None, InputBits.None);
            var sharedFrame = shared.Advance(input);
            var individualFrame = individual.Advance(input);
            if (sharedFrame.Combat is not { RoundState: 2, Player1.PowerMeter.Points: > 0 } withSharedPower ||
                withSharedPower.Round.Number <= checkedRound) continue;
            if (withSharedPower.Player1.PowerMeter.Points != 35 || withSharedPower.FindPlayer(3)?.PowerMeter.Points != 35 ||
                individualFrame.Combat is not { Player1.PowerMeter.Points: 0 } withIndividualPower ||
                withIndividualPower.FindPlayer(3)?.PowerMeter.Points != 35)
                throw new Exception("The partner should award 35 power to the shared team meter or its individual meter.");

            // In the original CRC payload, the raw 35 moves from P3's power field to P1's when sharing is on.
            // The checksum difference for those two four-byte fields is independent of the rest of the frame.
            const uint originalSharedPowerDifference = 0x600404df;
            uint difference = sharedFrame.Checksum ^ individualFrame.Checksum;
            if (difference != originalSharedPowerDifference)
                throw new Exception($"Simul round {withSharedPower.Round.Number} GGPO power fields differ from the original: {difference:x8}.");
            checkedRound = withSharedPower.Round.Number;
            if (checkedRound == 2)
            {
                Console.WriteLine("PASS Simul GGPO uses each fighter's stored power and keeps its owner through the round change");
                return;
            }
        }
        throw new Exception("The Simul fixture must award power and carry it into the next round.");
    }

    private static void CheckCpuTimeoutCommand(string game, MatchSetup original)
    {
        const string fighter = "chars/hit-confirm/timeout-cpu.def";
        string folder = Path.Combine(game, Path.GetDirectoryName(fighter)!);
        File.WriteAllText(Path.Combine(game, fighter), SingleCommandFixture.DetachUnusedMoves(game, original.Player2, "timeout-cpu")
            .Replace("cmd = fighter.cmd", "cmd = timeout-cpu.cmd"));
        const string motion = "timeout-motion";
        File.WriteAllText(Path.Combine(folder, "timeout-cpu.cmd"), """
            [Command]
            name = "timeout-motion"
            command = F,F,F,F,F,a
            time = 1
            """);
        var definition = (original with { Player2 = fighter, RoundTimeTicks = 24 }).Load(game);
        var match = definition.Start(7, player1Ai: 0, player2Ai: 8);
        CombatFrame? previous = null;
        for (int tick = 0; !match.Complete && tick < 60; tick++)
        {
            var frame = match.Step(new(tick, InputBits.None, InputBits.None));
            if (frame is { RoundState: 3, Time: 0 })
            {
                if (previous is null || !previous.Player2.Commands.Contains(motion)) break;
                if (!frame.Player2.Commands.Contains(motion))
                    throw new Exception("The CPU's selected command must survive the time-over input gate.");
                Console.WriteLine("PASS a selected CPU command survives the time-over input gate");
                return;
            }
            previous = frame;
        }
        throw new Exception("The timeout fixture did not select its CPU command on the final playable frame.");
    }

    private static void CheckStageAttachment(string game, MatchSetup original)
    {
        const string stage = "stages/attached-slot.def";
        const string definition = "chars/hit-confirm/stage-actor.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Attached slot
            attachedchar = chars/hit-confirm/stage-actor.def
            [StageInfo]
            localcoord = 320, 240
            """);
        File.WriteAllText(Path.Combine(folder, "stage-actor.def"), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("stcommon = common.cns", "stcommon = stage-actor.cns"));
        File.WriteAllText(Path.Combine(folder, "stage-actor.cns"), File.ReadAllText(Path.Combine(folder, "common.cns")) + """


            [Statedef -4]
            [State -4, create a neutral helper]
            type = Helper
            trigger1 = TeamSide = 0 && IsHelper = 0 && NumHelper(22) = 0
            helpertype = normal
            name = "stage effect"
            id = 22
            stateno = 1777
            pos = 10, 0

            [Statedef 1777]
            type = S
            movetype = I
            physics = N
            anim = 0

            [State 1777, consume the authored draw]
            type = MapSet
            trigger1 = 1
            map = "stage-effect-rng"
            value = RandomRange(1, 3000)
            """);
        const string fight = "reference/attached-opening-fight.def";
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, original.Fight))
            .Replace("start.waittime = 1", "start.waittime = 30"));
        var setup = (original with { Stage = stage, Fight = fight, RoundTimeTicks = 240 }).Load(game);
        if (setup.StageAttachments is not [{ Slot: 9, CompileDiagnostic: null }])
            throw new Exception($"The test attachment must compile: {string.Join(", ", setup.StageAttachments)}.");
        var source = setup.GetFighterSource(9);
        if (source.DefinitionPath != definition ||
            source.Palette != 1 || !setup.ActivePlayerSlots.SequenceEqual([1, 2]))
            throw new Exception("The stage DEF should attach its character at slot 9 independently of the player lineup.");
        var match = new RollbackMatch(setup.StartRollback(2068038763, preMatchTime: 0, connectionTime: 4434), 60);
        var first = match.Advance(new(0, InputBits.None, InputBits.None));
        if (first.Checksum != 413391606 || first.Combat?.FindPlayer(9) is not { Slot: 9 } ||
            first.Combat.Helpers is not [{ HelperId: 22, Fighter.Slot: 9 }] || first.Combat.RngState != 504663046)
            throw new Exception($"Expected the first frame to run the stage helper and draw once, got CRC {first.Checksum}, RNG {first.Combat?.RngState}, {first.Combat?.Helpers?.Count ?? 0} helpers.");
        var restored = match.Fork();
        for (int pass = 1; pass <= 3; pass++)
        {
            var input = new TwoPlayerInputFrame(pass, InputBits.None, InputBits.None);
            var uninterrupted = match.Advance(input);
            var replayed = restored.Advance(input);
            if (uninterrupted.Checksum != replayed.Checksum || uninterrupted.Combat?.RngState != replayed.Combat?.RngState ||
                replayed.Combat?.Helpers is not [{ HelperId: 22, Fighter.Slot: 9 }])
                throw new Exception("Rewinding the fight must restore the attachment and its helper without spawning an extra copy.");
        }
        Console.WriteLine("PASS the attached stage root and its helper advance the real RNG and restore with the rollback snapshot");

        string stageCharacter = Path.Combine(game, definition);
        File.WriteAllText(stageCharacter, File.ReadAllText(stageCharacter).Replace("cns = body.cns", ""));
        var withoutData = (setup.Setup with { GuardBreak = true, Dizzy = true }).Load(game);
        var stageMatch = new RollbackMatch(withoutData.StartRollback(2068038763, preMatchTime: 0, connectionTime: 4434), 60);
        var opening = stageMatch.Advance(new(0, InputBits.None, InputBits.None));
        if (opening.Combat?.FindPlayer(9) is not
            { Life: 1000, StunMeter: { Points: 0, Maximum: 0 }, GuardMeter: { Points: 0, Maximum: 0 } })
            throw new Exception("An attached stage character without a CNS [Data] section starts with zero stun and guard points.");
        if (opening.Combat.Player1 is not
            { StunMeter: { Points: 130, Maximum: 130 }, GuardMeter: { Points: 130, Maximum: 130 } })
            throw new Exception("A character with CNS [Data] retains the stun and guard defaults from its authored life.");
        Console.WriteLine("PASS character stun and guard defaults follow the authored CNS data for the rollback lineup");

        CheckStageAttachmentVictory(game, setup.Setup);
    }

    private static void CheckStageAttachmentVictory(string game, MatchSetup setup)
    {
        File.WriteAllText(Path.Combine(game, "attached-victory.def"), """
            [Victory Screen]
            enabled = 1
            p1.state = -1
            p2.state = -1
            p3.state =
            p4.state = -1
            """);
        File.WriteAllText(Path.Combine(game, "attached-victory.ini"),
            "[Config]\nSystem=native\nMotif=attached-victory.def\n");
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("native", plan => plan);
        var startup = modes.Open(game, ["-config", "attached-victory.ini"], persist: false);
        var victory = ScreenpackVictory.Load(startup);

        var definition = (setup with
        {
            MatchWins = 1, RoundTimeTicks = 2,
            ModeContext = new(1, 1) { Player1StartingLife = 1 },
        }).Load(game);
        var match = new RollbackMatch(definition.StartRollback(783, preMatchTime: 0, connectionTime: 0), 60);
        var neutral = new TwoPlayerInputFrame(-1, InputBits.None, InputBits.None);
        for (int pass = 0; pass < 1000 && !match.Match.Complete; pass++) match.Advance(neutral);
        if (match.Match.WinnerTeam != 2)
            throw new Exception("The Victory fixture requires the second team to win on time.");

        var handoff = match.Settle(neutral, null, () => match.Match.PresentVictoryStates(victory));
        var result = match.AdvanceResults(neutral, null, characterSounds: false, () => { });
        if (handoff.Combat?.Helpers is not [{ HelperId: 22, Fighter.Invisible: false }] ||
            result.Combat?.FindPlayer(9) is not { Invisible: true } ||
            result.Combat.Helpers is not [{ HelperId: 22, Fighter.Invisible: true }] ||
            result.Combat.RngState != handoff.Combat.RngState)
            throw new Exception("Victory must apply the next losing-side state list to the stage actor and stop its helper's random draws.");
        Console.WriteLine("PASS the attached stage slot consumes the next losing-side Victory state list and disables its helpers");
    }
}
