using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class OfflineRollbackAuditChecks
{
    internal static void Run(string game, string fighter)
    {
        RepeatWithoutDetailedDigest();
        RejectFirstDivergentFrame();
        RebaseAfterTrainingEdit();
        RepeatRealMatch(game, fighter);
        RepeatCombatThroughPostMatch(game, fighter);
    }

    private sealed class Counter
    {
        internal uint Value;
        internal Counter Copy() => new() { Value = Value };
    }

    private static void RepeatWithoutDetailedDigest()
    {
        var live = new Counter();
        var repeated = new List<int>();
        var audit = new OfflineRollbackAudit<Counter, int>(2, s => s.Copy(), (s, v) =>
        {
            repeated.Add(v);
            s.Value += (uint)v;
        });
        var results = new List<OfflineRollbackAuditWindow>();
        foreach (int value in new[] { 3, 5, 7, 11, 13 })
        {
            audit.BeginFrame(live);
            live.Value += (uint)value;
            if (audit.CompleteFrame(live, value) is { } result) results.Add(result);
        }
        if (audit.Detailed || audit.LiveFrames != 5 || live.Value != 39 ||
            !repeated.SequenceEqual(new[] { 3, 5, 7, 11 }) ||
            !results.SequenceEqual(new OfflineRollbackAuditWindow[] { new(0, 2), new(2, 2) }))
            throw new Exception("Offline audit must restore and recompute without detailed checks, excluding the unfinished window.");
        Console.WriteLine("PASS offline audit restores each full window with detailed checks off");
    }

    private static void RejectFirstDivergentFrame()
    {
        var live = new Counter();
        var audit = new OfflineRollbackAudit<Counter, uint>(2, s => s.Copy(),
            (s, input) => s.Value += input, s => s.Value);
        audit.BeginFrame(live);
        live.Value = 1;
        audit.CompleteFrame(live, 1);
        audit.BeginFrame(live);
        live.Value = 6;
        try
        {
            audit.CompleteFrame(live, 2);
            throw new Exception("The offline verifier accepted a fault in the restored pass.");
        }
        catch (OfflineRollbackMismatchException ex) when (ex.Frame == 2 && ex.Expected == 6 && ex.Actual == 3) { }
        if (live.Value != 6)
            throw new Exception("The offline verifier advanced the live match during recovery.");
        Console.WriteLine("PASS offline audit identifies the first divergent saved frame without mutating the live state");
    }

    private static void RebaseAfterTrainingEdit()
    {
        var live = new Counter();
        var replayed = new List<uint>();
        var audit = new OfflineRollbackAudit<Counter, uint>(2, state => state.Copy(), (state, input) =>
        {
            state.Value += input;
            replayed.Add(state.Value);
        }, state => state.Value);
        audit.BeginFrame(live);
        live.Value = 1;
        if (audit.CompleteFrame(live, 1) is not null)
            throw new Exception("The old window is not complete.");
        live.Value = 200;
        audit.DiscardPartialWindow();
        audit.BeginFrame(live);
        live.Value += 3;
        if (audit.CompleteFrame(live, 3) is not null)
            throw new Exception("The old incomplete window survived the Training edit.");
        audit.BeginFrame(live);
        live.Value += 5;
        var window = audit.CompleteFrame(live, 5);
        if (window != new OfflineRollbackAuditWindow(1, 2) || audit.LiveFrames != 3 ||
            !replayed.SequenceEqual(new uint[] { 203, 208 }) || live.Value != 208)
            throw new Exception("The audit did not rebase on the new live Training state.");
        Console.WriteLine("PASS offline audit rebases its partial window after a Training edit");
    }

    private static void RepeatRealMatch(string game, string fighter)
    {
        var definition = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini", roundTimeTicks: 720, matchWins: 1);
        foreach (bool detailed in new[] { false, true })
        {
            var original = new RollbackMatch(definition.StartRollback(783, preMatchTime: 0, connectionTime: 0), 60);
            var controlMatch = original.Fork();
            var audit = new OfflineRollbackMatch(original, frames: 2, detailed);
            int windows = 0;
            for (int i = 0; i < 65; i++)
            {
                var input = new TwoPlayerInputFrame(i, i % 7 == 1 ? InputBits.A : InputBits.Right, InputBits.None);
                var live = audit.Advance(input, out var window);
                if (window is { } result)
                {
                    if (result.RestoredFrame != i - 1 || result.RecomputedFrames != 2)
                        throw new Exception("The offline audit restored the wrong combat window.");
                    windows++;
                }
                var control = controlMatch.Advance(input);
                if (live.Checksum != control.Checksum || live.Combat?.Tick != control.Combat?.Tick ||
                    live.Combat?.Player1.Position != control.Combat?.Player1.Position ||
                    live.Combat?.Player2.State != control.Combat?.Player2.State ||
                    audit.Match.GameTime != controlMatch.Match.GameTime ||
                    audit.Match.RngState != controlMatch.Match.RngState)
                    throw new Exception("Local audit changed the confirmed live match.");
            }
            if (windows != 32 || audit.LivePasses != 65 || audit.Detailed != detailed)
                throw new Exception("The offline audit skipped a restore, checked a partial window, or changed mode.");
        }
        Console.WriteLine("PASS offline match repeats 64 of 65 real rollback passes in both digest modes");
    }
    private static void RepeatCombatThroughPostMatch(string game, string fighter)
    {
        var definition = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini", roundTimeTicks: 1, matchWins: 1);
        foreach (var width in new[] { 2, 3 })
        {
            var live = new RollbackMatch(definition.StartRollback(704, preMatchTime: 0, connectionTime: 0), 60);
            var independent = live.Fork();
            var audit = new OfflineRollbackMatch(live, width, detailed: true);
            var controls = new TwoPlayerInputFrame(-1, InputBits.None, InputBits.None);
            int windows = 0;
            for (int i = 0; !live.Match.Complete && i < 4000; ++i)
            {
                var measured = audit.Advance(controls, out var window);
                var expected = independent.Advance(controls);
                if (window.HasValue) windows++;
                if (measured.Checksum != expected.Checksum)
                    throw new Exception("Combat state diverged before the handoff.");
            }
            if (!live.Match.Complete) throw new Exception("The test match did not settle.");
            for (int i = 0; i < 5; ++i)
            {
                bool settlement = i == 0;
                bool sounds = i % 2 == 0;
                var actual = audit.BeginPostMatchPass(controls, settlement, sounds, musicOpened: true);
                var expected = settlement ? independent.Match.StepSettlement(controls)
                    : independent.Match.StepPostMatch(controls, sounds);
                if (actual.Tick != expected.Tick || actual.Player1.State != expected.Player1.State)
                    throw new Exception("The actor advanced twice or used the wrong post-match phase.");
                // Only the data-only motif operation is recomputed, not the live caller.
                audit.PostMatchChange(static battle => { battle.SetContinueScriptState(true); return true; });
                independent.Match.SetContinueScriptState(true);
                if (audit.CompletePostMatchPass() is { } window)
                {
                    if (window.RecomputedFrames != width || window.RestoredFrame + width != audit.LivePasses)
                        throw new Exception("Post-match replay did not respect the original full-window boundary.");
                    windows++;
                }
            }
            if (audit.HasPostMatchPass || windows != audit.LivePasses / width)
                throw new Exception("The post-match audit left an open pass or checked a partial window.");
            audit.DiscardPartialWindow();
            long divergentFrame = audit.LivePasses + 1;
            try
            {
                for (int i = 0; i < width; ++i)
                {
                    audit.BeginPostMatchPass(controls, settlement: false, characterSounds: true, musicOpened: true);
                    // This deliberately skips the journal. A script might not read
                    // the flag on this frame, but the restored state still differs.
                    if (i == 0) audit.Match.SetVictoryScriptState(true);
                    audit.CompletePostMatchPass();
                }
                throw new Exception("The audit missed an unrecorded motif change.");
            }
            catch (OfflineRollbackMismatchException ex) when (ex.Frame == divergentFrame) { }
        }
        Console.WriteLine("PASS offline audit replays real settlement and post-match steps without advancing the live actors twice");
    }

}
