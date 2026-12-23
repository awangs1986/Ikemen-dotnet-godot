using Ikemen.Core.Combat;

internal static class EnvironmentColorChecks
{
    internal static void CheckStageDrawFlags(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string first = Path.Combine(folder, "stage-draw-flags.def");
        string source = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, first),
            source.Replace("st4 = round.cns", "st4 = round.cns\nst5 = stage-draw-flags.zss"));
        File.WriteAllText(Path.Combine(game, folder, "stage-draw-flags.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                VarAdd { v: 58; value: 1; }
            }
            if var(58) = 1 || var(58) = 3 {
                AssertSpecial { flag: nobg; }
            }
            if var(58) = 2 || var(58) = 3 {
                AssertSpecial { flag: nofg; }
            }
            if var(58) = 3 {
                AssertSpecial { flag: nobg; enabled: 0; }
            }
            DisplayToClipboard {
                text: "%d %d";
                params: IsAsserted(nobg), IsAsserted(nofg);
            }
            """);

        var match = (setup with { Player1 = first }).Load(game).Start(783);
        var firstFrame = Step(match, true, false);
        var saved = match.CaptureSnapshot();
        var secondFrame = Step(match, false, true);
        var thirdFrame = Step(match, false, true);
        var fourthFrame = Step(match, false, false);
        if (secondFrame.StageAnimationTicks != firstFrame.StageAnimationTicks + 1 ||
            thirdFrame.StageAnimationTicks != secondFrame.StageAnimationTicks + 1 ||
            fourthFrame.StageAnimationTicks != thirdFrame.StageAnimationTicks + 1)
            throw new InvalidOperationException("A draw assertion must not stop the stage animation clock.");
        var restored = saved.Restore();
        _ = Step(restored, false, true);
        _ = Step(restored, false, true);
        _ = Step(restored, false, false);
        Console.WriteLine("PASS global NoBG/NoFG flags are independently queryable, clear per tick, and leave the stage clock running");

        static CombatFrame Step(FightingMatch session, bool background, bool foreground)
        {
            var frame = session.Step(new(session.NextFrame, default, default));
            string expected = $"{(background ? 1 : 0)} {(foreground ? 1 : 0)}";
            if (frame.HideStageBackground != background || frame.HideStageForeground != foreground ||
                frame.HideShadows || frame.Player1.DebugClipboard is not [var text] || text != expected)
                throw new InvalidOperationException($"Stage draw flags at {frame.Tick} differ: {frame.HideStageBackground}/{frame.HideStageForeground}; {string.Join(" ", frame.Player1.DebugClipboard ?? [])}.");
            return frame;
        }
    }

    internal static void CheckTimerFreeze(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string first = Path.Combine(folder, "timer-freeze.def");
        string source = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, first),
            source.Replace("st4 = round.cns", "st4 = round.cns\nst5 = timer-freeze.zss"));
        File.WriteAllText(Path.Combine(game, folder, "timer-freeze.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                VarAdd { v: 58; value: 1; }
            }
            if var(58) = 2 || var(58) = 3 || var(58) = 5 {
                AssertSpecial { flag: timerfreeze; }
            }
            if var(58) = 5 {
                AssertSpecial { flag: timerfreeze; enabled: 0; }
            }
            DisplayToClipboard { text: "%d %d"; params: var(58), IsAsserted(timerfreeze); }
            """);
        var match = (setup with { Player1 = first }).Load(game).Start(783);
        var frame = Next(match);
        var startTime = frame.Time;
        // Original System.action runs stepRoundState before charList.action, so
        // the asserted bit is visible to scripts immediately but controls the next tick's clock.
        _ = Check(match, 2, true, startTime - 1);
        var save = match.CaptureSnapshot();
        _ = Check(match, 3, true, startTime - 1);
        _ = Check(match, 4, false, startTime - 1);
        _ = Check(match, 5, false, startTime - 2);
        _ = Check(match, 6, false, startTime - 3);
        var branch = save.Restore();
        _ = Check(branch, 3, true, startTime - 1);
        _ = Check(branch, 4, false, startTime - 1);
        _ = Check(branch, 5, false, startTime - 2);
        _ = Check(branch, 6, false, startTime - 3);
        Console.WriteLine("PASS TimerFreeze holds the round clock while character logic advances and resumes on expiry or explicit clear");

        static CombatFrame Next(FightingMatch m) => m.Step(new(m.NextFrame, default, default));
        static CombatFrame Check(FightingMatch m, int tick, bool frozen, int expected)
        {
            var actual = Next(m);
            if (actual.Time != expected || actual.Player1.DebugClipboard is not [var line] ||
                line != $"{tick} {(frozen ? 1 : 0)}")
                throw new InvalidOperationException($"TimerFreeze at {tick}: expected time {expected} got {actual.Time}, with clipboard {string.Join(" ", actual.Player1.DebugClipboard ?? [])}.");
            return actual;
        }
    }

    internal static void CheckNoIntroReset(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string source = File.ReadAllText(Path.Combine(game, setup.Player1));
        foreach (bool keep in new[] { false, true })
        {
            string suffix = keep ? "keep" : "reset";
            string first = Path.Combine(folder, $"intro-position-{suffix}.def");
            File.WriteAllText(Path.Combine(game, first),
                source.Replace("st4 = round.cns", $"st4 = round.cns\nst5 = intro-position-{suffix}.zss"));
            File.WriteAllText(Path.Combine(game, folder, $"intro-position-{suffix}.zss"), $$"""
                [Statedef -4]
                if RoundState < 2 {
                    {{(keep ? "AssertSpecial { flag: nointroreset; }" : "")}}
                    DisplayToClipboard { text: "%d"; params: IsAsserted(nointroreset); }
                    if StateNo != 201 {
                        PosSet { x: -96; y: -8; }
                        ChangeState { value: 201; ctrl: 0; }
                    }
                }
                [Statedef 201; type: S; movetype: I; physics: N; anim: 0; velset: 0,0;]
                """);
            var definition = (setup with { Player1 = first }).Load(game);
            var match = definition.StartLive(783);
            CombatFrame? intro = null;
            for (int i = 0; i < 960 && match.IntroPending; i++) intro = match.StepIntro();
            if (intro is null || intro.Player1.State != 201 ||
                intro.Player1.DebugClipboard is not [var flag] || flag != (keep ? "1" : "0") || match.IntroPending)
                throw new InvalidOperationException("The test must reach the fight from an authored introduction.");
            var fork = match.CaptureSnapshot().Restore();
            Check(match);
            Check(fork);

            void Check(FightingMatch session)
            {
                var frame = session.Step(new(session.NextFrame, default, default)).Player1;
                var x = keep ? -96 : definition.Stage.Player1.Position.X;
                if (!frame.Control || frame.State != (keep ? 201 : 0) || Math.Abs(frame.Position.X - x) > .001)
                    throw new InvalidOperationException($"NoIntroReset={keep} did not preserve the authored transition: {frame.State}/{frame.Position.X}/{frame.Control}.");
            }
        }
        Console.WriteLine("PASS NoIntroReset preserves authored position and state when the fight starts without withholding control");
    }

    internal static void Run(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string first = Path.Combine(folder, "env-color-cns.def");
        string second = Path.Combine(folder, "env-color-zss.def");
        string source = File.ReadAllText(Path.Combine(game, setup.Player1));
        File.WriteAllText(Path.Combine(game, first),
            source.Replace("st4 = round.cns", "st4 = round.cns\nst5 = env-color.cns"));
        File.WriteAllText(Path.Combine(game, second),
            source.Replace("st4 = round.cns", "st4 = round.cns\nst5 = env-color.zss"));
        File.WriteAllText(Path.Combine(game, folder, "env-color.cns"), """
            [Statedef -4]
            [State -4, Count fight ticks]
            type = VarAdd
            trigger1 = RoundState = 2
            v = 58
            value = 1

            [State -4, A one-tick default fill]
            type = EnvColor
            trigger1 = var(58) = 1

            [State -4, A persistent fill]
            type = EnvColor
            trigger1 = var(58) = 6
            time = -2
            value = 10, 20, 30

            [State -4, Clear the active fill]
            type = EnvColor
            trigger1 = var(58) = 8
            time = 0
            """);
        File.WriteAllText(Path.Combine(game, folder, "env-color.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                VarAdd { v: 58; value: 1; }
            }
            if var(58) = 3 {
                EnvColor { value: 1, 2, 3; time: -1; }
                EnvColor { under: 1; time: 2; value: 250 + var(58), 44, 120; }
            }
            """);

        var match = (setup with { Player1 = first, Player2 = second }).Load(game).Start(783);
        EnvironmentColorFrame?[] expected =
        [
            new(new(255, 255, 255), 1, false),
            null,
            new(new(253, 44, 120), 2, true),
            new(new(253, 44, 120), 1, true),
            null,
            new(new(10, 20, 30), -2, false),
            new(new(10, 20, 30), -2, false),
            null,
        ];
        FightingMatchSnapshot? saved = null;
        for (int i = 0; i < expected.Length; i++)
        {
            Check(match, i);
            if (i == 2) saved = match.CaptureSnapshot();
        }
        var restored = saved!.Restore();
        for (int i = 3; i < expected.Length; i++) Check(restored, i);
        Console.WriteLine("PASS CNS and ZSS EnvColor defaults, last write, expiry, persistent fill and snapshot restoration");

        void Check(FightingMatch session, int index)
        {
            var actual = session.Step(new(session.NextFrame, default, default)).EnvironmentColor;
            if (actual != expected[index])
                throw new InvalidOperationException($"EnvColor tick {index}: expected {expected[index]}, got {actual}.");
        }
    }
}
