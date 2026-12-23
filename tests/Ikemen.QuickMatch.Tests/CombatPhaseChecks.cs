using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class CombatPhaseChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        var definition = (setup with { RoundTimeTicks = 8, MatchWins = 1, MaxDraws = 0 }).Load(game);
        var samples = new List<CombatPhaseObservation>();
        var match = definition.Start(783);
        match.PhaseObserved += samples.Add;
        var input = new TwoPlayerInputFrame(0, InputBits.M, InputBits.None);
        var fork = match.Fork().Step(input);
        var restored = match.CaptureSnapshot().Restore().Step(input);
        if (samples.Count != 0) throw new Exception("A branch inherited the live observer.");
        var first = match.Step(input);
        CheckStep(samples, first);
        if (first.RngState != fork.RngState || first.RngState != restored.RngState ||
            samples[0].Input1 != (int)InputBits.M || samples[0].Input2 != 0)
            throw new Exception("Observed controls or RNG changed.");
        match.PhaseObserved -= samples.Add;
        samples.Clear();
        match.Step(new(1, default, default));
        if (samples.Count != 0) throw new Exception("A removed observer received a second tick.");

        var live = definition.StartLive(783);
        live.PhaseObserved += samples.Add;
        var frames = new List<CombatFrame>();
        while (!live.Complete && frames.Count < 1000)
        {
            samples.Clear();
            var frame = live.IntroPending ? live.StepIntro() : live.Step(new(live.NextFrame, default, default));
            CheckStep(samples, frame);
            frames.Add(frame);
        }
        if (!live.Complete) throw new Exception("Timeout fixture did not reach settlement.");
        samples.Clear();
        var settlement = live.StepSettlement(new(-1, default, default));
        CheckStep(samples, settlement);
        frames.Add(settlement);

        // Preserve every input, including opening and the terminal pass, in both recordings.
        var scene = Path.Combine(game, "phase-stream.json");
        File.WriteAllText(scene, JsonSerializer.Serialize(new
        {
            schema = 1, id = "phase-stream", entry = "game", limits = new { ui = 0, battle = frames.Count },
            input = Array.Empty<object>(), stop = new { domain = "battle", tick = frames.Count - 1 }
        }));
        byte[] Trace(bool enabled)
        {
            var plain = definition.StartLive(783);
            string output = Path.Combine(game, $"phase-stream-{enabled}.json");
            var run = BehaviorAcceptanceRun.Open(scene, output);
            foreach (var expected in frames)
            {
                var actual = enabled ? expected : plain.Complete ? plain.StepSettlement(new(-1, default, default)) :
                    plain.IntroPending ? plain.StepIntro() : plain.Step(new(plain.NextFrame, default, default));
                run.ObserveBattle(actual, winnerTeam: null);
            }
            if (!run.Passed) throw new Exception("Incomplete phase parity trace.");
            return File.ReadAllBytes(output);
        }
        if (!Trace(true).SequenceEqual(Trace(false))) throw new Exception("Phase observation changed the main trace.");

        var clock = new DesktopMatchClock(60, 60);
        clock.EndPass(.25f);
        if (clock.ReadTiming() != (1, 1f, .25f)) throw new Exception("Unexpected quarter-speed timing.");
        for (int pass = 0; pass < 4; pass++)
        {
            if (clock.LogicPending != (pass == 0) || clock.CompletesLogicTick != (pass == 3))
                throw new Exception($"Unexpected scheduler state at quarter pass {pass}.");
            clock.EndPass(.25f);
        }
        Console.WriteLine($"PASS phase stream, fork isolation, settlement, quarter clock and trace parity: {frames.Count} frames");
    }

    private static void CheckStep(List<CombatPhaseObservation> samples, CombatFrame frame)
    {
        CombatPhase[] expected = [CombatPhase.Input, CombatPhase.RootsActionEnd,
            CombatPhase.CollisionBegin, CombatPhase.Collision, CombatPhase.PrePush, CombatPhase.HitCheck,
            CombatPhase.CollisionEnd, CombatPhase.Commit, CombatPhase.Speed];
        if (!samples.Select(s => s.Phase).SequenceEqual(expected) ||
            samples.Any(s => s.EngineTick != frame.Tick) || samples[^1].MatchTime != samples[0].MatchTime + 1 ||
            samples[^2].MatchTime != samples[^1].MatchTime || samples[^2].GameTime != samples[0].GameTime + 1 ||
            samples[^2].GameTime != samples[^1].GameTime || samples[^2].ContactCount != frame.Contacts.Count)
            throw new Exception($"Phase mismatch at {frame.Tick}: {string.Join(",", samples.Select(s => s.Phase))}");
    }
}
