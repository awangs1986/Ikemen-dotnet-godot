using System.Text.Json;
using System.Text.Json.Nodes;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class CombatParameterChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        CheckRoundTiming(game, setup);
        CheckCommandBuffer(game, setup);
        CheckCommandWindows(game, setup);
        CheckHitPause(game, setup);
        DrawAngleChecks.Run(game, setup);
        ScopedMoveTimingChecks.Run(game, setup);
        CheckDesktopSetup(game, setup);
        CheckReplayAndSnapshot(game, setup);
        CheckInvalidParameters(game, setup);
    }

    private static void CheckRoundTiming(string game, MatchSetup setup)
    {
        const string authoredFight = "reference/fight-control-time.def";
        File.WriteAllText(Path.Combine(game, authoredFight),
            File.ReadAllText(Path.Combine(game, setup.Fight)).Replace("ctrl.time = 2", "ctrl.time = 7", StringComparison.Ordinal));
        int expected = FirstActionableTick((setup with { Fight = authoredFight }).Load(game));
        var baseline = setup.Load(game);
        int original = FirstActionableTick(baseline);
        if (expected == original)
            throw new InvalidOperationException("The authored change must move the first actionable frame.");

        var tuned = WithParameters(setup, """{"Round":{"ControlTime":7}}""").Load(game);
        int actual = FirstActionableTick(tuned);
        if (actual != expected)
            throw new InvalidOperationException($"Expected control on tick {expected}, got {actual} with the configured clock.");
        if (FirstActionableTick(baseline) != original)
            throw new InvalidOperationException("Loading the tuned match changed the original match's clock.");
        Console.WriteLine($"PASS combat parameters move control from tick {original} to the authored tick {actual}");
    }

    private static void CheckCommandBuffer(string game, MatchSetup setup)
    {
        var tuned = WithParameters(setup, """{"Commands":{"BufferTime":4}}""").Load(game);
        var match = tuned.Start(783);
        var buffered = new List<int>();
        for (int tick = 0; tick < 6; tick++)
        {
            InputBits buttons = tick == 0 ? InputBits.B : InputBits.None;
            var frame = match.Step(new(tick, buttons, InputBits.None));
            if (frame.Player1.Commands.Contains("neutral_followup")) buffered.Add(tick);
        }
        if (!buffered.SequenceEqual(new[] { 0, 1, 2, 3 }))
            throw new InvalidOperationException($"Expected a four-frame command buffer, observed [{string.Join(", ", buffered)}].");
        Console.WriteLine("PASS combat parameters keep the command active on frames 0–3 and expire it on frame 4");
    }

    private static void CheckCommandWindows(string game, MatchSetup setup)
    {
        // The quarter-circle finishes at frame 8. Its longest gap between steps is five frames.
        if (!Recognizes(new() { Time = 9, StepTime = 5 }) ||
            Recognizes(new() { Time = 6, StepTime = 5 }) ||
            Recognizes(new() { Time = 9, StepTime = 4 }) ||
            !Recognizes(new() { Time = 9, StepTime = 0 }))
            throw new InvalidOperationException("The command must honor both its total and per-step timing windows.");
        Console.WriteLine("PASS command time and step time independently expire a motion");

        bool Recognizes(CommandTimingParameters commands)
        {
            var configured = setup with { CombatParameters = new() { Commands = commands } };
            var match = configured.Load(game).Start(783);
            for (int tick = 0; tick < 8; tick++)
            {
                var buttons = tick switch
                {
                    0 => InputBits.Down,
                    3 => InputBits.Down | InputBits.Right,
                    _ => InputBits.None
                };
                match.Step(new(tick, buttons, InputBits.None));
            }
            return match.Step(new(8, InputBits.Right | InputBits.X, InputBits.None)).Player1.Commands.Contains("qcf_x");
        }
    }

    private static void CheckHitPause(string game, MatchSetup setup)
    {
        const string closeStage = "stages/pause-probe.def";
        File.WriteAllText(Path.Combine(game, closeStage), File.ReadAllText(Path.Combine(game, setup.Stage))
            .Replace("p1startx = -52", "p1startx = -20", StringComparison.Ordinal)
            .Replace("p2startx = 52", "p2startx = 20", StringComparison.Ordinal));
        setup = setup with { Stage = closeStage };
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string authoredFighter = Path.Combine(folder, "pause-probe.def");
        File.WriteAllText(Path.Combine(game, authoredFighter),
            File.ReadAllText(Path.Combine(game, setup.Player1)).Replace("st = moves.cns", "st = pause-probe.cns", StringComparison.Ordinal));
        string moveFile = Path.Combine(game, folder, "pause-probe.cns");
        string moves = File.ReadAllText(Path.Combine(game, folder, "moves.cns"));
        File.WriteAllText(moveFile, moves.Replace("pausetime = 3,5", "pausetime = 6,8", StringComparison.Ordinal)
            .Replace("guard.pausetime = 2,3", "guard.pausetime = 5,7", StringComparison.Ordinal));
        var authored = (setup with { Player1 = authoredFighter }).Load(game);
        var tuned = WithParameters(setup, """
            {"HitPause":{"AttackerOnHit":6,"DefenderOnHit":8,"AttackerOnGuard":5,"DefenderOnGuard":7}}
            """).Load(game);
        foreach (bool guarded in new[] { false, true })
        {
            var expected = ObservePause(authored, guarded);
            var actual = ObservePause(tuned, guarded);
            if (actual != expected)
                throw new InvalidOperationException($"Expected configured pause to match authored data, guarded={guarded}: {expected}, got {actual}.");
        }
        Console.WriteLine("PASS combat parameters match the authored attacker pause and defender shake for hits and guards");

        // A random draw in the raw pause expression is observable even with an explicit override.
        File.WriteAllText(moveFile, moves.Replace("pausetime = 3,5", "pausetime = 3 + Random % 1,5", StringComparison.Ordinal)
            .Replace("guard.pausetime = 2,3", "; guard pause inherits the hit pause", StringComparison.Ordinal));
        var inherited = setup with { Player1 = authoredFighter };
        var baseline = ObservePause(inherited.Load(game), guarded: true);
        var inheritance = inherited with
        {
            CombatParameters = new() { HitPause = new() { AttackerOnHit = 6, DefenderOnHit = 0 } },
        };
        var adjusted = ObservePause(inheritance.Load(game), guarded: true);
        if (adjusted != (baseline.Contact, 6, 0, baseline.Random))
            throw new InvalidOperationException($"Missing guard pause must inherit the configured hit pause and retain RNG: {adjusted}.");
        Console.WriteLine("PASS missing guard pause inherits the configured hit pause and preserves the authored random draw");
    }

    private static (long Contact, int AttackerPause, int DefenderShake, int Random) ObservePause(
        MatchDefinition definition, bool guarded)
    {
        var match = definition.StartTraining(783);
        while (match.IntroPending) match.StepIntro();
        if (guarded) match.SetTrainingDummy(new(Guard: TrainingDummyGuard.All));
        for (int tick = 0; tick < 32; tick++)
        {
            var frame = match.Step(new(tick, tick == 6 ? InputBits.A : InputBits.None, InputBits.None));
            if (frame.Contacts.FirstOrDefault(contact => contact.Attacker == 1 && contact.Target == 2) is not { } contact)
                continue;
            if (contact.Guarded != guarded || frame.Player1.State != 200)
                throw new InvalidOperationException("The pause probe must exercise a blocked or clean standing strike.");
            return (frame.Frame, frame.Player1.HitPauseTime, frame.Player2.Hit.Shake, frame.RngState);
        }
        throw new InvalidOperationException("The pause probe never reached the opponent.");
    }

    private static void CheckDesktopSetup(string game, MatchSetup setup)
    {
        var parameters = new CombatParameters { Round = new() { ControlTime = 7, FramesPerCount = 30 } };
        var modes = new DesktopGameModes<QuickVersusMatch>();
        modes.Register("reference/match.lua", startup => QuickVersusMatch.Load(startup, startup.CommandLine, default,
            modeContext: null, combatParameters: parameters));
        var definition = modes.Open(game, ["-config", setup.Config!, "-p1", setup.Player1, "-p2", setup.Player2,
            "-s", setup.Stage, "-time", "5"], persist: false).Definition;
        int openTick = FirstActionableTick(definition);
        int firstTimer = definition.Start(783).Step(new(0, InputBits.None, InputBits.None)).Time;
        // The first actionable tick already consumed one frame of the five 30-frame counts.
        if (openTick != 9 || firstTimer != 149)
            throw new InvalidOperationException($"Expected desktop control at tick 9 and timer 149, got {openTick} and {firstTimer}.");
        Console.WriteLine("PASS a registered desktop game applies its own clock to a five-count match");
    }

    private static void CheckReplayAndSnapshot(string game, MatchSetup setup)
    {
        var parameters = new CombatParameters
        {
            Round = new() { ControlTime = 7 },
            Commands = new() { BufferTime = 4 },
            HitPause = new() { DefenderOnGuard = 0 },
        };
        var definition = (setup with { CombatParameters = parameters }).Load(game);
        var inputs = Enumerable.Range(0, 5).Select(tick => new TwoPlayerInputFrame(tick,
            tick == 0 ? InputBits.B : InputBits.None, InputBits.None)).ToArray();
        string recording = Path.Combine(game, "tuned-replay.json");
        DiagnosticReplay.Write(recording, definition, 783, inputs);
        using (var json = JsonDocument.Parse(File.ReadAllText(recording)))
            if (json.RootElement.GetProperty("simulationVersion").GetInt32() != 3)
                throw new InvalidOperationException("A tuned replay needs a distinct simulation version.");

        var replay = DiagnosticReplay.Read(recording);
        var replayed = replay.LoadDefinition(game);
        if (replay.Match.CombatParameters != parameters || FirstActionableTick(replayed) != 9)
            throw new InvalidOperationException("The replay must restore its recorded combat parameters.");

        var original = setup.Load(game).Start(783);
        var tuned = definition.Start(783);
        var playback = replayed.Start(replay.Tape.Seed);
        var first = tuned.Step(inputs[0]);
        var restored = tuned.CaptureSnapshot().Restore();
        original.Step(inputs[0]);
        playback.Step(replay.Tape.Frames[0]);
        foreach (var input in inputs.Skip(1))
        {
            var defaultFrame = original.Step(input);
            var tunedFrame = tuned.Step(input);
            var replayedFrame = playback.Step(replay.Tape.Frames[(int)input.Tick]);
            var restoredFrame = restored.Step(input);
            bool expected = input.Tick < 4;
            if (defaultFrame.Player1.Commands.Contains("neutral_followup") ||
                tunedFrame.Player1.Commands.Contains("neutral_followup") != expected ||
                replayedFrame.Player1.Commands.Contains("neutral_followup") != expected ||
                restoredFrame.Player1.Commands.Contains("neutral_followup") != expected)
                throw new InvalidOperationException($"The original, replay or snapshot changed the command window on tick {input.Tick}.");
        }
        if (!first.Player1.Commands.Contains("neutral_followup"))
            throw new InvalidOperationException("The first press must complete the command before the snapshot.");
        try
        {
            replay.LoadDefinition(game, definition.Setup with { CombatParameters = null });
            throw new InvalidOperationException("Playback accepted a conflicting set of combat parameters.");
        }
        catch (InvalidDataException error) when (error.Message.Contains("combat parameters", StringComparison.Ordinal)) { }
        Console.WriteLine("PASS tuned combat parameters survive replay and snapshot while the original match runs independently");
    }

    private static void CheckInvalidParameters(string game, MatchSetup setup)
    {
        var configured = setup with { CombatParameters = new() { Commands = new() { BufferTime = 0 } } };
        try
        {
            configured.Load(game);
            throw new InvalidOperationException("A zero-frame command buffer was accepted.");
        }
        catch (ArgumentOutOfRangeException error) when (error.ParamName == nameof(CommandTimingParameters.BufferTime)) { }
        Console.WriteLine("PASS invalid timing reports the configured field before starting the match");
    }

    private static MatchSetup WithParameters(MatchSetup setup, string parameters)
    {
        var json = JsonSerializer.SerializeToNode(setup)!.AsObject();
        json["CombatParameters"] = JsonNode.Parse(parameters);
        return json.Deserialize<MatchSetup>()!;
    }

    private static int FirstActionableTick(MatchDefinition definition)
    {
        var match = definition.StartLive(783);
        for (int tick = 0; tick < 180; tick++)
        {
            var frame = match.IntroPending
                ? match.StepIntro()
                : match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            if (frame.RoundState == 2 && frame.Player1.Control) return tick;
        }
        throw new InvalidOperationException("The opening never granted control.");
    }
}
