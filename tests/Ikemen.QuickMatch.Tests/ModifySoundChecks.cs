using System.Text;
using Ikemen.Core;
using Ikemen.Core.Audio;
using Ikemen.Core.Combat;

internal static class ModifySoundChecks
{
    private const string Script = """

    [Statedef -2]
    [State -2, Loop on both sides]
    type = PlaySnd
    trigger1 = GameTime = 8
    value = 3,0
    channel = 1
    volumescale = 100
    loop = 1

    [State -2, Player one second loop]
    type = PlaySnd
    trigger1 = PlayerNo = 1 && GameTime = 8
    value = 3,0
    channel = 2
    volumescale = 100
    loop = 1

    [State -2, Short one-shot]
    type = PlaySnd
    trigger1 = PlayerNo = 1 && GameTime = 8
    value = 3,0
    channel = 3

    [State -2, Change a playing voice on its first tick]
    type = ModifySnd
    trigger1 = PlayerNo = 1 && GameTime = 8
    channel = 1
    volumescale = 37.9

    [State -2, Read the change immediately from CNS]
    type = ModifySnd
    trigger1 = PlayerNo = 1 && GameTime = 8 && SoundVar(1,volumescale) = 29.296875
    channel = 2
    volumescale = 50

    [State -2, Mute every owned live voice]
    type = ModifySnd
    trigger1 = PlayerNo = 1 && GameTime = 9
    volumescale = -30

    [State -2, Clamp a large gain]
    type = ModifySnd
    trigger1 = PlayerNo = 1 && GameTime = 10
    channel = 2
    volumescale = 900

    [State -2, Expired channel]
    type = ModifySnd
    trigger1 = PlayerNo = 1 && GameTime = 11
    channel = 3
    volumescale = 100

    [State -2, Modify the opponent's channel when explicitly redirected]
    type = ModifySnd
    trigger1 = PlayerNo = 1 && GameTime = 11
    redirectid = Enemy, ID
    channel = 1
    volumescale = 50
    """;

    internal static void CheckPriority(string game, string fighter)
    {
        const string actor = "chars/hit-confirm/priority.def", config = "reference/priority.ini";
        string folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = priority.zss")
            .Replace("sound = trainingdummy.snd", "sound = priority.snd"));
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, "reference/config.ini"))
            + "\n[Sound]\nWavChannels = 1\n");
        WriteSound(Path.Combine(folder, "priority.snd"), samples: 1800);
        foreach (int channel in new[] { 1, -1 })
        {
            File.WriteAllText(Path.Combine(folder, "priority.zss"), $$"""
                [Statedef -4]
                if GameTime = 7 {
                    PlaySnd { value: S3,0; channel: {{channel}}; priority: 30; loop: 1; }
                }
                if GameTime = 8 || GameTime = 10 {
                    PlaySnd { value: S3,0; channel: 0; priority: 20; loop: 1; }
                }
                if GameTime = 9 {
                    ModifySnd { channel: -1; priority: -7; }
                }
                if GameTime = 11 {
                    StopSnd { channel: 0; }
                }
                if GameTime >= 7 && GameTime <= 11 {
                    DisplayToClipboard { text: "PRI50:%d:%d:%d:%d:%d:%d"; params: GameTime, SoundVar(-1,priority), SoundVar(0,priority), SoundVar(1,priority), SoundVar(0,isplaying), SoundVar(-1,isplaying); }
                }
                """);
            string[] expected = channel == 1
                ? ["30:0:0:0:1", "30:0:0:0:1", "-7:0:0:0:1", "20:20:0:1:1", "0:0:0:0:0"]
                : ["0:0:0:0:1", "20:20:0:1:1", "-7:-7:0:1:1", "20:20:0:1:1", "0:0:0:0:0"];
            var match = MatchDefinition.Load(game, actor, fighter, "stages/robot-duel.def", "reference/fight.def",
                config).StartLive(783);
            for (int tick = 0; tick <= 11; tick++)
            {
                var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
                if (tick < 7) continue;
                if (frame.Player1.DebugClipboard is not [var actual] || actual != $"PRI50:{tick}:{expected[tick - 7]}")
                    throw new Exception($"PlaySnd priority at tick {tick}, channel {channel}: {string.Join(", ", frame.Player1.DebugClipboard ?? Array.Empty<string>())}");
                if (tick == 9 && frame.SoundEvents.Any(e => e.Slot == 1))
                    throw new Exception("A priority-only edit must not restart or stop the voice.");
            }
        }
        Console.WriteLine("PASS SoundVar priority, anonymous allocation, live edits, replacement and stop");
    }

    internal static void Run(string game, string fighter)
    {
        CheckPriority(game, fighter);
        string definition = Path.Combine(game, fighter);
        string directory = Path.GetDirectoryName(definition)!;
        string commands = Path.Combine(directory, "fighter.cmd");
        string body = Path.Combine(directory, "body.cns");
        string character = File.ReadAllText(definition);
        string script = File.ReadAllText(commands);
        string constants = File.ReadAllText(body);
        try
        {
            File.WriteAllText(definition, character.Replace("sound = trainingdummy.snd", "sound = volume-probe.snd"));
            File.WriteAllText(body, constants.Replace("[Data]", "[Data]\nvolumescale = 80"));
            File.AppendAllText(commands, Script);
            WriteSound(Path.Combine(directory, "volume-probe.snd"));
            var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini").StartLive(783);
            for (int tick = 0; tick <= 11; tick++)
            {
                var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
                if (tick < 8) continue;
                var first = frame.Player1.SoundChannels;
                var second = frame.Player2.SoundChannels;
                if (tick == 8) Expect(first, [(1, 29.296875f), (2, 39.84375f), (3, 79.6875f)]);
                else if (tick == 9) Expect(first, [(1, 0), (2, 0)]);
                else Expect(first, [(1, 0), (2, 200)]);
                Expect(second, [(1, tick == 11 ? 39.84375f : 79.6875f)]);
            }
            Console.WriteLine("PASS ModifySnd changes live voices in place, honors immediate SoundVar, signed clamp, ownership, expiry and redirection");

            File.WriteAllText(body, constants);
            File.WriteAllText(commands, script + """

                [Statedef -2]
                [State -2, Loop without a panning parameter]
                type = PlaySnd
                trigger1 = PlayerNo = 1 && GameTime = 8
                value = 3,0
                channel = 1
                loop = 1

                [State -2, Move the playing sound]
                type = PosAdd
                trigger1 = PlayerNo = 1 && GameTime = 9
                x = 40
                """);
            CheckDefaultPanning(game, fighter);
            File.WriteAllText(commands, script + SndPanScript);
            CheckSndPan(game, fighter);
            File.WriteAllText(commands, script + ModifySoundPlacementScript);
            CheckModifySoundPlacement(game, fighter);
            File.WriteAllText(commands, script + LifecycleScript);
            CheckSoundLifecycle(game, fighter);
            File.WriteAllText(commands, script + FrequencyScript);
            WriteSound(Path.Combine(directory, "volume-probe.snd"), samples: 1800);
            CheckFrequencyChange(game, fighter);
            File.WriteAllText(commands, script + PositionScript);
            CheckPlaybackPosition(game, fighter);
            File.WriteAllText(commands, script + LoopRegionScript);
            CheckLoopRegion(game, fighter);
            File.WriteAllText(commands, script + FiniteLoopScript);
            CheckFiniteLoop(game, fighter);
            File.WriteAllText(commands, script + LiveLoopCountScript);
            CheckLiveLoopCount(game, fighter);
            File.WriteAllText(commands, script + LiveLoopBoundsScript);
            CheckLiveLoopBounds(game, fighter);
        }
        finally
        {
            File.WriteAllText(definition, character);
            File.WriteAllText(commands, script);
            File.WriteAllText(body, constants);
        }
    }

    private const string LiveLoopBoundsScript = """

        [Statedef -2]
        [State -2, Play with a bounded wrap and short intro]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 1
        startposition = 100
        loopstart = 400
        loopend = 1200
        loopcount = 3

        [State -2, Play a non-looping voice with loop metadata]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 2
        loopstart = 400
        loopend = 1200

        [State -2, Setting only a changed start assigns zero to the omitted end]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        channel = 2
        loopstart = 350

        [State -2, Change both endpoints, retaining the active cursor and count]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 9
        channel = 1
        loopstart = 200
        loopend = 1000

        [State -2, Supplying the same existing start leaves the end in place]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 10
        channel = 1
        loopstart = 200

        [State -2, Inspect the source metadata and the first shortened wrap]
        type = PowerAdd
        triggerall = PlayerNo = 1
        trigger1 = GameTime = 8 && SoundVar(2,loopstart) = 350 && SoundVar(2,loopend) = 0
        trigger2 = GameTime = 9 && SoundVar(1,position) = 900 && SoundVar(1,loopcount) = 2
        trigger2 = SoundVar(1,loopstart) = 200 && SoundVar(1,loopend) = 1000
        trigger3 = GameTime = 10 && SoundVar(1,position) = 900 && SoundVar(1,loopcount) = 1
        trigger3 = SoundVar(1,loopstart) = 200 && SoundVar(1,loopend) = 1000
        value = 10

        [State -2, Change only the end so the next wrap starts at zero]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 10
        channel = 1
        loopend = 1300

        [State -2, Verify the new bounds and final pass after the second wrap]
        type = PowerAdd
        triggerall = PlayerNo = 1
        trigger1 = GameTime = 10 && SoundVar(1,loopstart) = 0 && SoundVar(1,loopend) = 1300
        trigger2 = GameTime = 11 && SoundVar(1,position) = 400 && SoundVar(1,loopcount) = 0
        value = 10
        """;

    private static void CheckLiveLoopBounds(string game, string fighter)
    {
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").StartLive(783);
        int[] expectedPower = [10, 20, 40, 50];
        for (int tick = 0; tick <= 11; tick++)
        {
            var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            if (tick >= 8 && frame.Player1.PowerMeter.Points != expectedPower[tick - 8])
                throw new Exception($"Unexpected loop point, cursor or count after ModifySnd on tick {tick}.");
        }
        Console.WriteLine("PASS ModifySnd changes live loop points and preserves an already consumed wrap");
    }

    private const string LiveLoopCountScript = """

        [Statedef -2]
        [State -2, Finite voice]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 1
        startposition = 100
        loopstart = 400
        loopend = 1200
        loopcount = 3

        [State -2, Originally infinite voice]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 2
        loop = 1

        [State -2, One-shot voice with an authored region]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 3
        loopstart = 400
        loopend = 1200

        [State -2, Enable looping on the one-shot]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 9
        channel = 3
        loop = 1

        [State -2, End the finite loop on its current pass]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 10 && SoundVar(1,loopcount) = 1
        channel = 1
        loopcount = 1

        [State -2, Disable the originally infinite loop]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 10
        channel = 2
        loop = 0

        [State -2, An explicit count overrides the flag]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 10 && SoundVar(3,position) = 800
        channel = 3
        loop = 1
        loopcount = 0

        [State -2, Observe the controls without resetting the playhead]
        type = PowerAdd
        triggerall = PlayerNo = 1
        trigger1 = GameTime = 9 && SoundVar(3,loopcount) = -1 && SoundVar(3,position) = 800
        trigger2 = GameTime = 10 && SoundVar(1,loopcount) = 0 && SoundVar(1,position) = 900
        trigger2 = SoundVar(2,loopcount) = 0 && SoundVar(2,position) = 1600 && SoundVar(3,loopcount) = 0
        trigger3 = GameTime = 11 && SoundVar(1,position) = 1700 && SoundVar(3,position) = 1600
        trigger4 = GameTime = 12 && !SoundVar(1,isplaying) && !SoundVar(3,isplaying)
        trigger4 = SoundVar(2,isplaying) && SoundVar(2,position) = 1800
        value = 10
        """;

    private static void CheckLiveLoopCount(string game, string fighter)
    {
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").StartLive(783);
        int[] expectedPower = [0, 10, 20, 30, 40];
        for (int tick = 0; tick <= 12; tick++)
        {
            var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            if (tick >= 8 && frame.Player1.PowerMeter.Points != expectedPower[tick - 8])
                throw new Exception($"Unexpected sound loop state or playhead after ModifySnd on tick {tick}.");
        }
        Console.WriteLine("PASS ModifySnd changes finite and infinite loop counts in place and preserves the playhead");
    }

    private const string FiniteLoopScript = """

        [Statedef -2]
        [State -2, Count includes the first pass]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 1
        startposition = 100
        loopstart = 400
        loopend = 1200
        loopcount = 3

        [State -2, One means play to EOF even with a loop flag]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 2
        loopstart = 400
        loopend = 1200
        loop = 1
        loopcount = 1

        [State -2, Negative count selects a continuous loop]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 3
        loop = 0
        loopcount = -3

        [State -2, Seek backwards without restoring the spent wrap]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 10 && SoundVar(1,position) = 900 && SoundVar(1,loopcount) = 1
        channel = 1
        position = 800

        [State -2, Inspect the remaining wraps and source position]
        type = PowerAdd
        triggerall = PlayerNo = 1
        trigger1 = GameTime = 8 && SoundVar(1,loopcount) = 2 && SoundVar(2,loopcount) = 0 && SoundVar(3,loopcount) = -1
        trigger2 = GameTime = 10 && SoundVar(1,position) = 800 && SoundVar(1,loopcount) = 1 && SoundVar(2,position) = 1600
        trigger3 = GameTime = 11 && SoundVar(1,position) = 800 && SoundVar(1,loopcount) = 0 && !SoundVar(2,isplaying)
        trigger4 = GameTime = 12 && SoundVar(1,position) = 1600 && SoundVar(1,isplaying)
        trigger5 = GameTime = 13 && !SoundVar(1,isplaying) && SoundVar(3,isplaying)
        value = 10
        """;

    private static void CheckFiniteLoop(string game, string fighter)
    {
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").StartLive(783);
        int[] expectedPower = [10, 10, 20, 30, 40, 50];
        for (int tick = 0; tick <= 13; tick++)
        {
            var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            if (tick >= 8 && frame.Player1.PowerMeter.Points != expectedPower[tick - 8])
                throw new Exception($"Unexpected finite sound loop count, cursor or tail on tick {tick}.");
        }
        Console.WriteLine("PASS PlaySnd honors finite and negative loop counts and keeps the unlooped tail");
    }

    private const string LoopRegionScript = """

        [Statedef -2]
        [State -2, Intro followed by an infinite subrange]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 1
        loop = 1
        startposition = 100
        loopstart = 400
        loopend = 1400

        [State -2, Invalid points fall back to the full sample]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 2
        loopstart = -1
        loopend = 9000

        [State -2, Read the authored and fallback ranges]
        type = PowerAdd
        trigger1 = PlayerNo = 1 && GameTime = 8
        trigger1 = SoundVar(1,loopstart) = 400 && SoundVar(1,loopend) = 1400 && SoundVar(1,loopcount) = -1
        trigger1 = SoundVar(2,loopstart) = 0 && SoundVar(2,loopend) = 1800 && SoundVar(2,loopcount) = 0
        trigger1 = SoundVar(1,position) = 100
        value = 10

        [State -2, Read through the intro and then the first wrap]
        type = PowerAdd
        triggerall = PlayerNo = 1
        trigger1 = GameTime = 9 && SoundVar(1,position) = 900
        trigger2 = GameTime = 10 && SoundVar(1,position) = 700
        value = 10

        [State -2, Seed the cursor after the loop end]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 10
        channel = 1
        position = 1700

        [State -2, The next playback step wraps without consuming the tail]
        type = PowerAdd
        triggerall = PlayerNo = 1
        trigger1 = GameTime = 10 && SoundVar(1,position) = 1700
        trigger2 = GameTime = 11 && SoundVar(1,position) = 1200
        value = 10
        """;

    private static void CheckLoopRegion(string game, string fighter)
    {
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").StartLive(783);
        int[] expectedPower = [10, 20, 40, 50];
        for (int tick = 0; tick <= 11; tick++)
        {
            var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            if (tick >= 8 && frame.Player1.PowerMeter.Points != expectedPower[tick - 8])
                throw new Exception($"Unexpected character sound loop boundary on tick {tick}.");
        }
        Console.WriteLine("PASS PlaySnd wraps inside a sample range and exposes the loop points to SoundVar");
    }

    private const string PositionScript = """

        [Statedef -2]
        [State -2, Start in the middle of the sample]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 1
        freqmul = 0.5
        startposition = 1200

        [State -2, Preserve an invalid start value but play from zero]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 2
        startposition = -5

        [State -2, Loop the entire clip once per tick]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 3
        loop = 1
        freqmul = 2.25

        [State -2, Ignore a seek past the last sample]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        channel = 1
        position = 1801

        [State -2, Inspect raw and effective start positions]
        type = PowerAdd
        trigger1 = PlayerNo = 1 && GameTime = 8 && SoundVar(1,position) = 1200 && SoundVar(1,startposition) = 1200
        trigger1 = SoundVar(2,position) = 0 && SoundVar(2,startposition) = -5
        value = 20

        [State -2, Seek backwards after consuming 400 samples]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 9 && SoundVar(1,position) = 1600
        channel = 1
        position = 200
        freqmul = 2

        [State -2, Seek exactly to the end]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 9
        channel = 2
        position = 1800

        [State -2, Change speed exactly at the loop boundary]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 9 && SoundVar(3,position) = 0
        channel = 3
        freqmul = 0.5

        [State -2, Inspect current and authored positions after the seek]
        type = PowerAdd
        trigger1 = PlayerNo = 1 && GameTime = 9 && SoundVar(1,position) = 200 && SoundVar(1,startposition) = 1200
        trigger1 = SoundVar(2,position) = 1800 && SoundVar(2,startposition) = -5
        trigger1 = SoundVar(3,position) = 0 && SoundVar(3,freqmul) = 0.5
        value = 30

        [State -2, Stop the loop]
        type = StopSnd
        trigger1 = PlayerNo = 1 && GameTime = 9
        channel = 3
        """;

    private static void CheckPlaybackPosition(string game, string fighter)
    {
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").StartLive(783);
        for (int tick = 0; tick <= 10; tick++)
        {
            var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            if (tick < 8) continue;
            if (frame.Player1.PowerMeter.Points != (tick == 8 ? 20 : 50))
                throw new Exception($"Unexpected SoundVar position on tick {tick}.");
            int expectedVoices = tick switch { 8 => 3, 9 => 2, _ => 0 };
            if (frame.Player1.SoundChannels.Count != expectedVoices)
                throw new Exception($"Unexpected lifetime for a voice with a sample offset on tick {tick}.");
        }
        Console.WriteLine("PASS PlaySnd startposition and ModifySnd position seek in source samples and preserve the authored start");
    }

    private const string FrequencyScript = """

        [Statedef -2]
        [State -2, Start a short sound at half speed]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 1
        freqmul = 0.5

        [State -2, Read the playing and empty channel multipliers]
        type = PowerAdd
        trigger1 = PlayerNo = 1 && GameTime = 8 && SoundVar(1,freqmul) = 0.5 && SoundVar(2,freqmul) = 1
        value = 20

        [State -2, Speed up the playing voice]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 9
        channel = 1
        freqmul = 2

        [State -2, Read the new multiplier immediately]
        type = PowerAdd
        trigger1 = PlayerNo = 1 && GameTime = 9 && SoundVar(1,freqmul) = 2
        value = 30
        """;

    private static void CheckFrequencyChange(string game, string fighter)
    {
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").StartLive(783);
        for (int tick = 0; tick <= 10; tick++)
        {
            var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            if (tick < 8) continue;
            if (frame.Player1.PowerMeter.Points != (tick == 8 ? 20 : 50))
                throw new Exception($"SoundVar did not report the expected multiplier on tick {tick}.");
            // One tick at half speed consumes 400 samples, then one at double speed consumes 1,600.
            // The 1,800-sample voice would still be active on tick 10 if the change had restarted it.
            if (frame.Player1.SoundChannels.Any(sound => sound.Channel == 1) != (tick < 10))
                throw new Exception($"Unexpected lifetime for the sound with a live frequency change on tick {tick}.");
        }
        Console.WriteLine("PASS PlaySnd and ModifySnd expose frequency to SoundVar and preserve elapsed playback");
    }

    private const string LifecycleScript = """

        [Statedef -2]
        [State -2, Channel zero defaults to stopping on a hit]
        type = PlaySnd
        trigger1 = PlayerNo = 2 && GameTime = 4
        value = 3,0
        channel = 0
        loop = 1

        [State -2, Opt another channel into stopping on a hit]
        type = PlaySnd
        trigger1 = PlayerNo = 2 && GameTime = 4
        value = 3,0
        channel = 1
        loop = 1
        stopongethit = 1

        [State -2, Another flagged channel can opt out during playback]
        type = PlaySnd
        trigger1 = PlayerNo = 2 && GameTime = 4
        value = 3,0
        channel = 2
        loop = 1
        stopongethit = 1

        [State -2, Clear only the hit flag]
        type = ModifySnd
        trigger1 = PlayerNo = 2 && GameTime = 4
        channel = 2
        stopongethit = 0

        [State -2, Stop the first player's voice at state entry]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 4
        value = 3,0
        channel = 4
        loop = 1
        stoponchangestate = 1

        [State -2, A live voice gains a state-entry flag]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 4
        value = 3,0
        channel = 5
        loop = 1

        [State -2, Set the flag on the existing voice]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 4
        channel = 5
        stoponchangestate = 1

        [State -2, Re-enter the current state]
        type = ChangeState
        trigger1 = PlayerNo = 1 && GameTime = 5
        value = 0
        ctrl = 1
        """;

    private static void CheckSoundLifecycle(string game, string fighter)
    {
        const string stage = "stages/sound-lifecycle.def";
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        var definition = MatchDefinition.Load(game, fighter, fighter, stage, "reference/fight.def",
            "reference/config.ini");
        foreach (bool guarded in new[] { false, true })
        {
            var match = definition.Start(783);
            bool contact = false;
            for (int frame = 0; frame < 12; frame++)
            {
                var output = match.Step(new(frame, frame == 2 ? InputBits.C : InputBits.None,
                    guarded ? InputBits.Right : InputBits.None));
                var stops = output.SoundEvents.Where(sound => sound.Stopped).ToArray();
                if (frame == 0 && (stops.Length != 0 || output.Player1.SoundChannels.Count != 2 ||
                    output.Player2.SoundChannels.Count != 3))
                    throw new Exception("The original voices must survive until a hit or state entry.");
                if (frame == 1 && (stops is not [{ Slot: 1, Channel: 4 }, { Slot: 1, Channel: 5 }] ||
                    output.Player1.State != 0))
                    throw new Exception("The current state's re-entry must stop both voices flagged for it.");
                if (output.Contacts is not [{ Attacker: 1, Target: 2 } strike]) continue;
                if (strike.Guarded != guarded || (guarded ? stops.Length != 0 :
                    stops is not [{ Slot: 2, Channel: 0 }, { Slot: 2, Channel: 1 }]) ||
                    output.Player2.SoundChannels.Count != (guarded ? 3 : 1))
                    throw new Exception($"Sound stops differ for contact at tick {output.Tick}, guarded={guarded}.");
                contact = true;
                break;
            }
            if (!contact) throw new Exception("The sound lifecycle fixture did not reach contact.");
        }
        Console.WriteLine("PASS PlaySnd and ModifySnd stop the owning voices on state entry and hits, while guarding preserves them");
    }

    private const string ModifySoundPlacementScript = """

        [Statedef -2]
        [State -2, Start the voice on each side]
        type = PlaySnd
        trigger1 = GameTime = 8
        value = 3,0
        channel = 1
        loop = 1

        [State -2, Change the playing sound]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 9
        channel = 1
        pan = -120
        abspan = 120
        volume = -384
        priority = 5

        [State -2, Protect the sound from lower priority replacement]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 9
        value = 3,0
        channel = 1
        priority = 4

        [State -2, Volumescale overrides volume while leaving the position intact]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 10 && SoundVar(1,pan) = 120
        volume = 0
        volumescale = 25

        [State -2, Offset the redirected actor's voice]
        type = ModifySnd
        trigger1 = PlayerNo = 1 && GameTime = 10
        redirectid = Enemy, ID
        channel = 1
        pan = 12

        [State -2, Equal priority can replace the first voice]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 11
        value = 3,0
        channel = 1
        priority = 5
        """;

    private static void CheckModifySoundPlacement(string game, string fighter)
    {
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").StartLive(783);
        for (int tick = 0; tick <= 11; tick++)
        {
            var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            if (tick < 9) continue;
            var sound = frame.SoundEvents.Single();
            bool inPlace = tick != 11;
            float scale = tick switch { 9 => 50, 10 => 25, _ => 100 };
            if (sound.Slot != 1 || sound.VolumeChanged != inPlace || sound.Stopped || sound.VolumeScale != scale)
                throw new Exception($"ModifySnd replacement or volume mismatch at tick {tick}: {sound}.");
            ExpectChannels(frame, 1, tick switch
            {
                9 => (.3875f, .6125f),
                10 => (.19375f, .30625f),
                _ => (1.0975f, .9025f),
            });
            ExpectChannels(frame, 2, tick == 9 ? (.9025f, 1.0975f) : (.925f, 1.075f));
        }
        Console.WriteLine("PASS ModifySnd modifies pan, volume and replacement priority without replaying the sound");

        static void ExpectChannels(CombatFrame frame, int slot, (float Left, float Right) expected)
        {
            var actual = frame.SoundStereoGains!.Single(gain => gain.Slot == slot);
            if (Math.Abs(actual.Left - expected.Left) > .00001f || Math.Abs(actual.Right - expected.Right) > .00001f)
                throw new Exception($"ModifySnd gains at tick {frame.Tick}, slot {slot}: expected {expected}, got {actual}.");
        }
    }

    private const string SndPanScript = """

        [Statedef -2]
        [State -2, Each fighter starts one loop]
        type = PlaySnd
        trigger1 = GameTime = 8
        value = 3,0
        channel = 1
        loop = 1

        [State -2, Second channel on the first fighter]
        type = PlaySnd
        trigger1 = PlayerNo = 1 && GameTime = 8
        value = 3,0
        channel = 2
        loop = 1

        [State -2, Change only one playing channel]
        type = SndPan
        trigger1 = PlayerNo = 1 && GameTime = 9
        channel = 1
        pan = -120
        abspan = 120

        [State -2, Apply a relative offset to all owned channels]
        type = SndPan
        trigger1 = PlayerNo = 1 && GameTime = 10 && SoundVar(1,pan) = 120
        channel = -2
        pan = 40

        [State -2, Redirect and mirror the absolute offset]
        type = SndPan
        trigger1 = PlayerNo = 1 && GameTime = 10
        redirectid = Enemy, ID
        channel = 1
        abspan = 120

        [State -2, Relative sounds follow their fighter]
        type = PosAdd
        trigger1 = PlayerNo = 1 && GameTime = 11
        x = 32

        [State -2, Missing channel stays absent]
        type = SndPan
        trigger1 = PlayerNo = 1 && GameTime = 11
        channel = 19
        abspan = 120

        [State -2, Omitted offsets restore relative zero]
        type = SndPan
        trigger1 = PlayerNo = 1 && GameTime = 12
        channel = 1
        """;

    private static void CheckSndPan(string game, string fighter)
    {
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").StartLive(783);
        FightingMatch? restored = null;
        // Steady gains for a 320-wide viewport, range 30%, and the fixture's scripted positions.
        float[] first = [1.0975f, .775f, 1.0225f, .9625f, 1.0375f];
        float[] second = [1.0975f, 1.0975f, 1.0225f, .9625f, .9625f];
        float[] opponent = [.9025f, .9025f, 1.225f, 1.225f, 1.225f];
        for (int tick = 0; tick <= 12; tick++)
        {
            var frame = Step(match);
            if (tick < 8) continue;
            ExpectFrame(frame, tick);
            if (restored is not null) ExpectFrame(Step(restored), tick);
            if (tick == 9) restored = match.CaptureSnapshot().Restore();
        }
        Console.WriteLine("PASS SndPan updates live stereo gains without restarting voices and survives snapshot restoration");

        void ExpectFrame(CombatFrame frame, int tick)
        {
            int i = tick - 8;
            ExpectGain(frame, 1, frame.Player1.SoundChannels.Single(sound => sound.Channel == 1).Voice, first[i]);
            ExpectGain(frame, 1, frame.Player1.SoundChannels.Single(sound => sound.Channel == 2).Voice, second[i]);
            ExpectGain(frame, 2, frame.Player2.SoundChannels.Single(sound => sound.Channel == 1).Voice, opponent[i]);
            if (tick > 8 && frame.SoundEvents.Count != 0)
                throw new Exception($"SndPan restarted or stopped a voice at tick {tick}.");
        }

        static CombatFrame Step(FightingMatch battle) =>
            battle.IntroPending ? battle.StepIntro() : battle.Step(new(battle.NextFrame, default, default));

        static void ExpectGain(CombatFrame frame, int slot, int voice, float left)
        {
            var gain = frame.SoundStereoGains?.SingleOrDefault(item => item.Slot == slot && item.Voice == voice);
            if (gain is not { } actual || Math.Abs(actual.Left - left) > .00001f ||
                Math.Abs(actual.Right - (2 - left)) > .00001f)
                throw new Exception($"SndPan at tick {frame.Tick}, slot {slot}, voice {voice}: expected left {left}, got {gain}.");
        }
    }

    private static void CheckDefaultPanning(string game, string fighter)
    {
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").StartLive(783);
        for (int tick = 0; tick <= 9; tick++)
        {
            var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
            if (tick < 8) continue;
            // Ikemen GO v1.0.0 SoundEffect.Stream, 320-wide viewport and default panning range 30.
            // The left fighter moves from -52 to -12 without issuing a second PlaySnd.
            (float Left, float Right) expected = tick == 8 ? (1.0975f, .9025f) : (1.0225f, .9775f);
            var voice = frame.Player1.SoundChannels.Single(sound => sound.Channel == 1);
            var stereo = frame.SoundStereoGains?.SingleOrDefault(gain => gain.Slot == 1 && gain.Voice == voice.Voice);
            if (stereo is not { } actual || Math.Abs(actual.Left - expected.Left) > .00001f ||
                Math.Abs(actual.Right - expected.Right) > .00001f || (tick == 9 && frame.SoundEvents.Count != 0))
                throw new Exception($"PlaySnd without pan at tick {tick}: expected {expected}, got {stereo}.");
        }
        Console.WriteLine("PASS PlaySnd without pan follows its performer at the default stereo panning range");
    }

    private static void Expect(IReadOnlyList<SoundChannelFrame> voices, (int Channel, float Scale)[] expected)
    {
        if (!voices.Select(sound => (sound.Channel, sound.VolumeScale)).SequenceEqual(expected))
            throw new Exception($"Unexpected sound modifications: {string.Join(", ", voices)}.");
    }

    internal static void CheckPanIdentity(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/compare-pan.def";
        const string scaled = "chars/hit-confirm/compare-pan-scaled.def";
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("sound = trainingdummy.snd", "sound = compare-pan.snd")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = compare-pan.zss");
        File.WriteAllText(Path.Combine(game, probe), definition);
        File.WriteAllText(Path.Combine(game, scaled), definition.Replace("localcoord = 320,240", "localcoord = 640,480"));
        WriteSound(Path.ChangeExtension(Path.Combine(game, probe), ".snd"));
        File.WriteAllText(Path.ChangeExtension(Path.Combine(game, probe), ".zss"), """
            [Statedef -4]
            if GameTime = 8 {
                PlaySnd { value: 3,0; channel: 1; abspan: 10; loop: 1; }
                if PlayerNo = 2 { PlaySnd { value: 3,0; channel: 2; abspan: 35; loop: 1; } }
            }
            if PlayerNo = 1 && GameTime = 10 {
                ModifySnd { redirectid: (P2, ID); channel: 1; abspan: -11; }
            }
            if PlayerNo = 2 {
                if GameTime = 9 { ModifySnd { channel: 1; abspan: -10; volumescale: 50; } }
                if GameTime = 11 { ModifySnd { channel: 1; pan: 11; } }
                if GameTime = 12 { ModifySnd { channel: 1; pan: SoundVar(1,pan); } }
                if GameTime = 13 { ModifySnd { channel: 1; abspan: SoundVar(1,pan); } }
                if GameTime = 14 { ModifySnd { channel: -1; abspan: SoundVar(1,pan); } }
                if GameTime = 15 { SndPan { channel: 1; abspan: SoundVar(1,pan); } }
                if GameTime = 16 { ModifySnd { channel: 1; abspan: SoundVar(1,pan); } }
            }
            """);
        Check(probe, 1);
        Check(scaled, .5f);
        Console.WriteLine("PASS ModifySnd compares each raw pan, coordinate scale and anchor before applying receiver facing");

        void Check(string opponent, float scale)
        {
            var match = MatchDefinition.Load(game, probe, opponent, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini").StartLive(783);
            for (int tick = 0; tick <= 16; tick++)
            {
                var frame = match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));
                if (tick < 8) continue;
                var self = frame.Player1.SoundChannels.Single(sound => sound.Channel == 1);
                var channel = frame.Player2.SoundChannels.Single(sound => sound.Channel == 1);
                var other = frame.Player2.SoundChannels.Single(sound => sound.Channel == 2);
                float expected = tick switch
                {
                    8 or 9 => -10,
                    10 => 11,
                    11 or 12 => -11 * scale,
                    13 or 14 => 11 * scale,
                    15 => -11 * scale * scale,
                    _ => scale == 1 ? -11 : 11 * scale * scale
                };
                if (frame.Player2.Facing != -1 || channel.Pan != expected || self.Pan != 10 ||
                    other.Pan != (tick < 14 ? -35 : -11 * scale) ||
                    channel.VolumeScale != (tick == 8 ? 100 : 50) || other.VolumeScale != 100)
                    throw new Exception($"Pan {opponent} GT{tick}: expected {expected}; P1={self}, P2={channel} / {other}.");
            }
        }
    }

    internal static void WriteSound(string path, int samples = 480)
    {
        const int rate = 48000;
        int dataSize = samples * sizeof(short), waveSize = 44 + dataSize;
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write(Encoding.ASCII.GetBytes("ElecbyteSnd\0"));
        writer.Write(0);
        writer.Write(1);
        writer.Write(24);
        writer.Write(0);
        writer.Write(waveSize);
        writer.Write(3);
        writer.Write(0);
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(waveSize - 8);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(rate);
        writer.Write(rate * sizeof(short));
        writer.Write((short)sizeof(short));
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataSize);
        for (int i = 0; i < samples; i++) writer.Write((short)(12000 * Math.Sin(2 * Math.PI * i / 100)));
    }
}
