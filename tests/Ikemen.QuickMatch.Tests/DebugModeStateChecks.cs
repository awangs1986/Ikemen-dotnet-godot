using Ikemen.Core;
using Ikemen.Core.Combat;

/// <summary>Read the same global switches from both roots and from a redirection, including after restore.</summary>
internal static class DebugModeStateChecks
{
    private const string Probe = "chars/hit-confirm/debug-live.def";
    private static readonly (float Multiplier, int Base, int Rate)[] Rates =
    [
        (1, 60, 60), (0.25f, 60, 15), (1.25f, 60, 75), (0.5f, 61, 30), (0.01f, 60, 1),
        (4, 60, 240), (1.01f, 60, 60), (1, -4, 1), (1, int.MaxValue, 1)
    ];

    internal static void Run(string game, string fighter)
    {
        var setup = new MatchSetup(fighter, fighter, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini");
        File.WriteAllText(Path.Combine(game, Probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = debug-live.zss"));
        const string read = """
            [Statedef -4]
            AssertSpecial { flag: NoBarDisplay; }
            DisplayToClipboard {
                text: "%.3f:%d:%d%d%d%d:%d";
                params: DebugMode(Accel), TicksPerSecond, DebugMode(ClsnDisplay), DebugMode(DebugDisplay),
                    DebugMode(LifeBarHide), DebugMode(WireframeDisplay), DebugMode(RoundReset);
            }
            AppendToClipboard {
                text: "\n%.3f:%d:%d%d%d%d:%d";
                params: (P2, DebugMode(Accel)), (P2, TicksPerSecond), (P2, DebugMode(ClsnDisplay)),
                    (P2, DebugMode(DebugDisplay)), (P2, DebugMode(LifeBarHide)), (P2, DebugMode(WireframeDisplay)),
                    (P2, DebugMode(RoundReset));
            }
            """;
        string path = Path.ChangeExtension(Path.Combine(game, Probe), ".zss");
        File.WriteAllText(path, read);
        var definition = (setup with { Player1 = Probe, Player2 = Probe }).Load(game);
        var match = definition.Start(783);
        Check(match, 0, 0);
        for (int i = 0; i < 16; i++)
        {
            int switches = i ^ (i >> 1); // one flag changes at each successive step
            int speed = i % Rates.Length;
            Apply(match, switches, speed);
            Check(match, switches, speed);
            var saved = match.CaptureSnapshot();
            var fork = saved.Restore();
            Apply(fork, switches ^ 15, 1);
            Check(fork, switches ^ 15, 1);
            Check(match, switches, speed);
            Apply(match, 0, 2);
            Check(saved.Restore(), switches, speed);
            Check(match, 0, 2);
        }
        foreach (float invalid in new[] { 0, -1, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            try
            {
                match.SetDebugAcceleration(invalid, 60);
                throw new Exception($"Accepted invalid multiplier: {invalid}");
            }
            catch (ArgumentOutOfRangeException) { }
            Check(match, 0, 2);
        }

        // Trigger the flag on P1, then read it again in this state, not only at end-of-frame.
        const string restart = """
            [Statedef -4]
            if PlayerNo = 1 && GameTime = 11 { MatchRestart { } }
            """;
        File.WriteAllText(path, read.Replace("[Statedef -4]", restart));
        var restartDef = (setup with { Player1 = Probe, Player2 = Probe }).Load(game);
        foreach (bool synchronized in new[] { false, true })
        {
            var local = restartDef.StartLive(783);
            if (synchronized) local.UseSynchronizedMatchInput();
            Apply(local, 11, 3);
            bool observed = false;
            for (int n = 0; n < 32; n++)
            {
                var sample = Next(local);
                if (sample.ScriptGameTime < 10) continue;
                if (sample.ScriptGameTime != 10) throw new Exception("Missed the reset boundary");
                var saved = local.CaptureSnapshot();
                foreach (var branch in new[] { local, saved.Restore() })
                {
                    var request = Check(branch, 11, 3, reset: !synchronized);
                    var after = Check(branch, 11, 3);
                    if (request.ScriptGameTime != 11 || request.RoundRestarted == synchronized ||
                        after.ScriptGameTime != 12 || after.RoundRestarted ||
                        after.Tick != (synchronized ? request.Tick + 1 : 0))
                        throw new InvalidOperationException("MatchRestart flag did not clear at the correct next tick");
                }
                observed = true;
                break;
            }
            if (!observed) throw new Exception("Reset trigger not observed");
        }
        MatchRestartChecks.Run(game, setup);
        Console.WriteLine("PASS debug masks, live rates, snapshot isolation, local and synchronized reset boundary");
    }

    private static void Apply(FightingMatch match, int flags, int speed)
    {
        match.DebugCollisionDisplay = (flags & 8) != 0;
        match.SetDebugDisplayVisible((flags & 4) != 0);
        match.SetDebugLifebarHidden((flags & 2) != 0);
        match.DebugWireframeDisplay = (flags & 1) != 0;
        var (multiplier, source, expected) = Rates[speed];
        if (match.SetDebugAcceleration(multiplier, source) != expected)
            throw new InvalidOperationException($"Incorrect rate for {source} x {multiplier}.");
    }

    private static CombatFrame Next(FightingMatch match) => match.IntroPending
        ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));

    private static CombatFrame Check(FightingMatch match, int flags, int speed, bool reset = false)
    {
        var frame = Next(match);
        string bits = Convert.ToString(flags, 2).PadLeft(4, '0');
        var (multiplier, _, rate) = Rates[speed];
        string expected = FormattableString.Invariant($"{multiplier:F3}:{rate}:{bits}:{(reset ? 1 : 0)}");
        if (!frame.HideBars) throw new InvalidOperationException("NoBarDisplay negative control did not execute");
        foreach (var actor in new[] { frame.Player1, frame.Player2 })
        {
            if (actor.DebugClipboard is not [var self, var redirected] || self != expected || redirected != expected)
                throw new InvalidOperationException($"GT={frame.ScriptGameTime} P{actor.Slot} expected {expected}, got " +
                    string.Join("|", actor.DebugClipboard ?? []));
        }
        Console.WriteLine($"GT={frame.ScriptGameTime} tick={frame.Tick} restart={frame.RoundRestarted} " +
            $"P1={string.Join('|', frame.Player1.DebugClipboard!)} P2={string.Join('|', frame.Player2.DebugClipboard!)}");
        return frame;
    }
}
