using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class ScriptCheckpointChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/state-checkpoint-probe.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = state-checkpoint.cns\nst6 = state-checkpoint.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/state-checkpoint.cns"), """
            [Statedef -3]
            [State -3, load from second player]
            type = LoadState
            trigger1 = PlayerNo = 2 && InputTime(m) = 1

            [State -3, follow the request in the same pass]
            type = VarAdd
            trigger1 = PlayerNo = 2 && InputTime(m) = 1
            v = 30
            value = 7
            """);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/state-checkpoint.zss"), """
            [StateDef -4]
            if PlayerNo = 1 {
                if InputTime(w) = 1 {
                    SaveState {}
                    var(30) := var(30) + 100;
                    PlaySnd { value: 0, 0; channel: 1; loop: 1; }
                    LifebarAction { time: 60; text: "SAVED"; }
                }
                if InputTime(a) = 1 { LifebarAction { time: 60; text: "LIVE"; } }
                if InputTime(y) = 1 {
                    var(30) := var(30) + 200;
                    PlaySnd { value: 0, 0; channel: 2; loop: 1; }
                }
                if InputTime(z) = 1 { StopSnd { channel: 1; } }
                if InputTime(c) = 1 {
                    SaveState {}
                    MatchRestart {}
                }
                if InputTime(x) = 1 { var(31) := Random; }
                DisplayToClipboard { text: "%d %d %d"; params: var(30), var(31), InputTime(w); }
            } else {
                DisplayToClipboard { text: "%d"; params: var(30); }
            }
            """);
        var definition = (original with { Player1 = probe, Player2 = probe }).Load(game);
        CheckLocalAndDelay(definition.StartLive(783));
        CheckRoundRestart(definition.StartLive(783));
        CheckStoppedVoiceIsNotResurrected(definition.StartLive(783));
        CheckHudQueue(definition.StartLive(783));
        CheckLiveObservation(definition.StartLive(783));
        var delay = definition.StartLive(783);
        delay.UseSynchronizedMatchInput();
        CheckLocalAndDelay(delay);

        var rollback = new RollbackMatch(definition.StartLive(783), 60).Match;
        Begin(rollback);
        Step(rollback, InputBits.W, InputBits.M);
        Step(rollback, InputBits.Y);
        var request = Step(rollback, second: InputBits.M);
        var following = Step(rollback);
        if (following.Tick != request.Tick + 1 || !FirstTrace(following).StartsWith("300 0 ", StringComparison.Ordinal))
            throw new Exception("The rollback loop consumed a local script checkpoint.");
        Console.WriteLine("PASS script checkpoint requests share one match slot and restore the next simulation pass");
    }

    private static void CheckHudQueue(FightingMatch match)
    {
        Begin(match);
        Step(match, InputBits.W);
        Step(match);
        var added = Step(match, InputBits.A);
        var checkpoint = match.CaptureSnapshot();
        var requested = Step(match, second: InputBits.M);
        var restored = Step(match);
        var branch = Step(checkpoint.Restore());

        if (LiveAge(added) != 0 || LiveAge(requested) != 1 || LiveAge(restored) != 2)
            throw new Exception("The script checkpoint rewound the live HUD queue.");
        if (LiveAge(branch) != 1)
            throw new Exception("The detached snapshot did not keep its own HUD queue.");
        Console.WriteLine("PASS local script restore keeps live HUD progress and a detached snapshot owns its HUD queue");

        static int? LiveAge(CombatFrame frame) =>
            frame.LifebarActions?.SingleOrDefault(action => action.Caption == "LIVE")?.AnimationTick;
    }

    private static void CheckLiveObservation(FightingMatch match)
    {
        Begin(match);
        var counters = new CombatConsumption();
        match.ObserveConsumption(counters);
        Step(match, InputBits.W);
        var start = Counts();
        var saved = Step(match, InputBits.X);
        long drawCount = counters.RandomDraws - start.Draws;
        Step(match, second: InputBits.M);
        var fork = match.CaptureSnapshot().Restore();
        var before = Counts();
        var detached = Step(fork, InputBits.X);
        if (Counts() != before)
            throw new Exception("A detached checkpoint replay incremented live counters.");
        var replay = Step(match, InputBits.X);
        if (drawCount < 1 || Counts() != (before.First + 1, before.Second + 1, before.Draws + drawCount) ||
            replay.ScriptGameTime != saved.ScriptGameTime || replay.RngState != saved.RngState ||
            replay.Tick != detached.Tick || replay.RngState != detached.RngState)
            throw new Exception("A script restore lost the live actor or RNG observation.");
        match.ObserveConsumption(null);
        before = Counts();
        Step(match);
        if (Counts() != before) throw new Exception("The detached observer still received a command.");
        Console.WriteLine("PASS local checkpoint retains live call counts without attaching them to forks");

        (long First, long Second, long Draws) Counts() =>
            (counters.Player1.CommandSamples, counters.Player2.CommandSamples, counters.RandomDraws);
    }

    private static void CheckLocalAndDelay(FightingMatch match)
    {
        Begin(match);
        var empty = Step(match, second: InputBits.M);
        var following = Step(match);
        if (following.Tick != empty.Tick + 1 || SecondTrace(following) != "7")
            throw new Exception("Loading an empty slot interrupted the simulation.");

        // Both fighters request a checkpoint in the same frame. The saved state includes
        // the assignment after SaveState and the later fighter's assignment after LoadState.
        var request = Step(match, InputBits.W, InputBits.M);
        var pending = match.CaptureSnapshot();
        var expected = Step(match, InputBits.W | InputBits.X);
        if (expected.Tick != request.Tick + 1 || !FirstTrace(expected).StartsWith("100 ", StringComparison.Ordinal) ||
            !FirstTrace(expected).EndsWith(" 2", StringComparison.Ordinal) || SecondTrace(expected) != "14")
            throw new Exception("Checkpoint requests interrupted or reordered the current frame.");

        // Overwrite the slot in this branch. The pending snapshot must retain its own branch.
        Step(match, InputBits.None);
        Step(match, InputBits.W | InputBits.Y);
        Step(match, InputBits.None);
        var branch = pending.Restore();
        Step(branch, InputBits.Y);
        Step(branch, second: InputBits.M);
        CheckRestore(branch, expected);

        Step(branch, InputBits.Y);
        Step(branch, second: InputBits.M);
        CheckRestore(branch, expected);
    }

    private static void CheckStoppedVoiceIsNotResurrected(FightingMatch match)
    {
        Begin(match);
        Step(match, InputBits.W);
        var saved = Step(match);
        if (!saved.Player1.SoundChannels.Select(voice => voice.Channel).SequenceEqual([1]))
            throw new Exception("The live sound probe must save with voice 1 playing.");

        var stopped = Step(match, InputBits.Z);
        if (stopped.Player1.SoundChannels.Any(voice => voice.Channel == 1) ||
            !stopped.SoundEvents.Any(sound => sound is { Slot: 1, Channel: 1, Stopped: true }))
            throw new Exception("The live sound probe did not stop the saved voice.");
        var future = Step(match, InputBits.Y);
        if (!future.Player1.SoundChannels.Select(voice => voice.Channel).SequenceEqual([2]))
            throw new Exception("The live sound probe did not start a voice in the abandoned future.");

        Step(match, second: InputBits.M);
        var restored = Step(match);
        if (restored.ScriptGameTime != saved.ScriptGameTime ||
            restored.Player1.SoundChannels.Count != 0 ||
            !restored.SoundEvents.Any(sound => sound is { Slot: 1, Channel: 2, Stopped: true }) ||
            restored.SoundEvents.Any(sound => sound is { Slot: 1, Channel: 1 }))
            throw new Exception("Live restore must stop future voice 2 without replaying or re-stopping voice 1.");
        Console.WriteLine("PASS live script load does not resurrect or emit another stop for an already stopped saved voice");
    }

    private static void CheckRoundRestart(FightingMatch match)
    {
        Begin(match);
        Step(match, InputBits.W);
        var saved = Step(match, InputBits.W);
        var reset = Step(match, InputBits.C);
        if (!reset.RoundRestarted) throw new Exception("The mixed checkpoint fixture did not restart the round.");

        CombatFrame opening;
        int attempts = 0;
        do
        {
            opening = Step(match);
            if (++attempts > 1000) throw new Exception("The mixed checkpoint fixture did not finish its new opening.");
        } while (opening.RoundState != 2);
        if (!FirstTrace(opening).StartsWith("0 ", StringComparison.Ordinal))
            throw new Exception("The round restart did not reset player variables.");

        Step(match, second: InputBits.M);
        var restored = Step(match, InputBits.W);
        if (restored.Tick != saved.Tick || restored.ScriptGameTime != saved.ScriptGameTime ||
            FirstTrace(restored) != FirstTrace(saved))
            throw new Exception("The round restart consumed its same-pass save or displaced the old checkpoint.");
    }

    private static void CheckRestore(FightingMatch branch, CombatFrame expected)
    {
        long frameNumber = branch.NextFrame;
        var restored = Step(branch, InputBits.W | InputBits.X);
        if (restored.Frame != frameNumber || branch.NextFrame != frameNumber + 1 ||
            restored.Tick != expected.Tick || restored.RngState != expected.RngState ||
            restored.ScriptGameTime != expected.ScriptGameTime || restored.Time != expected.Time ||
            FirstTrace(restored) != FirstTrace(expected) || SecondTrace(restored) != SecondTrace(expected))
            throw new Exception("Loading did not restore the battle clock, RNG, characters and sampled input history.");
        if (!restored.Player1.SoundChannels.Select(channel => channel.Channel).SequenceEqual([1]) ||
            !restored.SoundEvents.Any(sound => sound is { Slot: 1, Channel: 2, Stopped: true }))
            throw new Exception("Loading did not retain the old voice and stop the abandoned future's voice.");
    }

    private static void Begin(FightingMatch match)
    {
        for (int i = 0; match.IntroPending && i < 1000; i++) match.StepIntro();
        if (match.IntroPending) throw new Exception("The checkpoint probe never reached numbered match input.");
    }

    private static CombatFrame Step(FightingMatch match, InputBits first = InputBits.None, InputBits second = InputBits.None)
        => match.Step(new(match.NextFrame, first, second));

    private static string FirstTrace(CombatFrame frame) => frame.Player1.DebugClipboard?.LastOrDefault() ?? "";
    private static string SecondTrace(CombatFrame frame) => frame.Player2.DebugClipboard?.LastOrDefault() ?? "";
}
