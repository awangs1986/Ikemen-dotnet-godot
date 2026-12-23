using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class TrainingDummyChecks
{
    public static void Run(string game, MatchDefinition definition, CombatInputTape keyboard)
    {
        CheckSharedTrainingRules(game, definition.Setup, keyboard.Seed);
        var options = new TrainingDummySettings(AiLevel: 5);
        var ordinary = FirstContact(definition, keyboard, options);
        var blocking = FirstContact(definition, keyboard, options with { Guard = TrainingDummyGuard.All });
        var manual = FirstContact(definition, keyboard,
            options with { Guard = TrainingDummyGuard.All, Control = TrainingDummyControl.Manual });
        Check(!ordinary.Guarded && blocking.Guarded && !manual.Guarded,
            "Guard All must block a neutral dummy's first attack, but only in cooperative control.");
        CheckAutoGuard(definition, keyboard, options);

        var randomGuard = Open(definition, keyboard.Seed, options with { Guard = TrainingDummyGuard.Random });
        var randomAgain = Open(definition, keyboard.Seed, options with { Guard = TrainingDummyGuard.Random });
        int guardFrames = 0;
        for (int frame = 0; frame < 64; frame++)
        {
            var input = new TwoPlayerInputFrame(frame, InputBits.None, InputBits.None);
            bool guard = randomGuard.Step(input).Player2.Hit.Guarding;
            Check(guard == randomAgain.Step(input).Player2.Hit.Guarding,
                "Seeded Random guard must replay on the same frames.");
            if (guard) guardFrames++;
        }
        Check(guardFrames is > 0 and < 64, "Random guard must exercise both outcomes.");

        var match = Open(definition, keyboard.Seed, options with { Posture = TrainingDummyPosture.Crouch });
        bool crouched = false;
        for (int frame = 0; frame < 18; frame++)
            crouched |= match.Step(new(frame, InputBits.None, InputBits.None)).Player2.State is 10 or 11;
        Check(crouched, "Cooperative Crouch must hold the dummy down.");

        match = Open(definition, keyboard.Seed, options with { ButtonJam = InputBits.A });
        var jamFrames = new List<int>();
        for (int tick = 0; tick < 48; tick++)
        {
            var frame = match.Step(new(tick, InputBits.None, InputBits.None));
            if (frame.Player2.ScriptStart!.CompletedCommands.Contains("tap_a")) jamFrames.Add(tick);
        }
        Check(jamFrames.SequenceEqual(new[] { 1, 13, 25, 37 }),
            $"The original Training button jam makes the P2 command visible every 12 ticks: [{string.Join(", ", jamFrames)}].");

        match = Open(definition, keyboard.Seed, options with
        {
            Control = TrainingDummyControl.Ai,
            AiLevel = 8
        });
        bool cpuMoved = false;
        for (int frame = 0; frame < 120; frame++)
            cpuMoved |= match.Step(new(frame, InputBits.None, InputBits.None)).Input.Player2 != InputBits.None;
        Check(cpuMoved, "AI mode must supply real input without a physical P2 command.");

        match.SetTrainingDummy(options with { Control = TrainingDummyControl.Manual, AiLevel = 8 });
        var human = match.Step(new(120, InputBits.None, InputBits.Right));
        Check(human.Input.Player2 == InputBits.Right && match.DummySettings!.AiLevel == 8,
            "Manual mode must pass the physical P2 input and keep the pending AI level.");
        Check(definition.StartTraining(keyboard.Seed, difficulty: 3).DummySettings == options with { AiLevel = 3 },
            "A fresh training match must use the configured difficulty and reset the other values.");
        Console.WriteLine("PASS Training dummy control, AI/manual input, cooperative crouching, all guard modes, 12-tick button jam and match-local defaults");
    }

    private static void CheckAutoGuard(MatchDefinition definition, CombatInputTape keyboard, TrainingDummySettings settings)
    {
        var match = Open(definition, keyboard.Seed, settings with { Guard = TrainingDummyGuard.Auto });
        bool firstHit = false, guardedAfterHit = false;
        foreach (var input in keyboard.Frames)
        {
            var frame = match.Step(input with { Player2 = InputBits.None });
            if (firstHit) guardedAfterHit |= frame.Player2.Hit.Guarding;
            else if (frame.Contacts.FirstOrDefault(hit => hit.Attacker == 1 && hit.Target == 2) is { } contact)
            {
                Check(!contact.Guarded, "Auto must allow the first hit against an untouched dummy.");
                firstHit = true;
            }
        }
        Check(firstHit && guardedAfterHit, "Auto must guard during the recovery window after taking a hit.");
    }

    private static HitContact FirstContact(MatchDefinition definition, CombatInputTape keyboard, TrainingDummySettings settings)
    {
        var match = Open(definition, keyboard.Seed, settings);
        foreach (var input in keyboard.Frames)
        {
            var frame = match.Step(input with { Player2 = InputBits.None });
            if (frame.Contacts.FirstOrDefault(hit => hit.Attacker == 1 && hit.Target == 2) is { } contact)
                return contact;
        }
        throw new Exception("The recorded keyboard attack did not reach the training dummy.");
    }

    private static void CheckSharedTrainingRules(string game, MatchSetup setup, int seed)
    {
        const string config = "reference/training-authored.ini";
        const string region = "reference/authored-training.zss";
        File.WriteAllText(Path.Combine(game, config),
            File.ReadAllText(Path.Combine(game, setup.Config!)).Replace("States =", "States = " + region));
        File.WriteAllText(Path.Combine(game, region), """
            [StateDef -4]
            if gameMode = "training" && roundState = 2 && var(56) = 0 {
                var(56) := 1;
                lifeSet{value:57;}
                powerSet{value:317;}
            }
            """);
        var custom = (setup with { Config = config }).Load(game);
        var match = Open(custom, seed, new TrainingDummySettings { Posture = TrainingDummyPosture.Crouch });
        FightingMatch? fork = null;
        for (int tick = 0; tick < 135; tick++)
        {
            if (tick == 52) fork = match.CaptureSnapshot().Restore();
            var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
            Verify(frame, tick);
            if (fork is not null)
                Verify(fork.Step(new(fork.NextFrame, InputBits.None, InputBits.None)), tick);
        }

        static void Verify(CombatFrame frame, int tick)
        {
            if (tick < 5) return;
            Check(frame.Player1.Life == 57 && frame.Player1.Hit.Power == 317 &&
                frame.Player2.Life == 57 && frame.Player2.Hit.Power == 317,
                $"Training fallback overwrote the configured state program at tick {tick}.");
            Check(frame.Player2.State == 0,
                $"Training fallback injected a crouch despite the configured state program at tick {tick}.");
        }
        Console.WriteLine("PASS An authored Training script owns recovery and dummy input across a snapshot");
    }

    private static FightingMatch Open(MatchDefinition definition, int seed, TrainingDummySettings settings)
    {
        var match = definition.StartTraining(seed);
        while (match.IntroPending) match.StepIntro();
        match.SetTrainingDummy(settings);
        return match;
    }

    private static void Check(bool pass, string message)
    {
        if (!pass) throw new Exception(message);
    }
}
