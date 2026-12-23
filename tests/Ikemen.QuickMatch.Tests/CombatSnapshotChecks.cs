using System.Text.Json;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;
using Ikemen.Core.States;

internal static class CombatSnapshotChecks
{
    internal static void Run(string game, MatchDefinition rounds, CombatInputTape roundInputs)
    {
        CheckHitConfirm(game);
        CheckIndependentCommandBuffers(game);
        CheckRoundProgress(rounds, roundInputs);
        CheckCpuRandom(rounds);
        CheckLinkedCharacters(game);
        CheckProjectileExpiry(game);
        CheckHelperHitTargets(game);
    }

    internal static void CheckIndependentCommandBuffers(string game)
    {
        const string fighter = "chars/hit-confirm/robot.def";
        const string probe = "chars/hit-confirm/dual-buffer.def";
        File.WriteAllText(Path.Combine(game, probe), SingleCommandFixture.DetachUnusedMoves(game, fighter, "dual-buffer")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = dual-buffer.zss")
            .Replace("cmd = fighter.cmd", "cmd = dual-buffer.cmd"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/dual-buffer.cmd"), """
            [Command]
            name = "charge_probe"
            command = ~3x, a
            time = 8
            buffer.time = 4
            """);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/dual-buffer.zss"), """
            [Statedef -4]
            DisplayToClipboard { text: "%d %d %d"; params: InputTime(x), InputTime(a), Command = "charge_probe"; }
            """);

        var definition = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini");
        var match = definition.Start(783);
        var inputs = Enumerable.Range(0, 12).Select(tick => new TwoPlayerInputFrame(tick,
            tick <= 2 ? InputBits.X : tick == 4 ? InputBits.A : InputBits.None,
            tick is >= 2 and <= 4 ? InputBits.X : tick == 6 ? InputBits.A : InputBits.None)).ToArray();
        var observed = new List<(string P1, string P2)>();
        var snapshots = new Dictionary<int, FightingMatchSnapshot>();
        foreach (var sample in inputs)
        {
            observed.Add(Observe(match, sample));
            if (sample.Tick is 3 or 5 or 7) snapshots.Add((int)sample.Tick + 1, match.CaptureSnapshot());
        }

        CheckActive(0, [4, 5, 6, 7]);
        CheckActive(1, [6, 7, 8, 9]);
        if (observed[2].P1.Split(' ')[0] != "3" || observed[2].P2.Split(' ')[0] != "1" ||
            observed[3].P1.Split(' ')[0] != "-1" || observed[3].P2.Split(' ')[0] != "2")
            throw new InvalidOperationException("Players did not build and release independent X holds.");

        foreach (var (resume, captured) in snapshots)
        {
            var branch = captured.Restore();
            foreach (var sample in inputs.Skip(resume))
                if (Observe(branch, sample) != observed[(int)sample.Tick])
                    throw new InvalidOperationException($"Command counter or buffer changed after restoring at tick {resume}, resumed tick {sample.Tick}.");
        }

        // Remove just the first player's final press, then replay both players.
        var alternate = snapshots[4].Restore();
        foreach (var sample in inputs.Skip(4))
        {
            var result = Observe(alternate, sample.Tick == 4 ? sample with { Player1 = InputBits.None } : sample);
            if (result.P1.EndsWith(" 1", StringComparison.Ordinal) || result.P2 != observed[(int)sample.Tick].P2)
                throw new InvalidOperationException($"The alternate first-player branch changed player two or kept the first player's command at {sample.Tick}.");
        }
        if (!inputs.Skip(4).Select(snapshots[4].Restore().Step).All(frame =>
            (frame.Player1.DebugClipboard!.Single(), frame.Player2.DebugClipboard!.Single()) == observed[(int)frame.Frame]))
            throw new InvalidOperationException("A divergent branch mutated the original snapshot.");
        Console.WriteLine("PASS dual commands restore signed button history, partial charge, buffer expiration and isolated branches");

        static (string P1, string P2) Observe(FightingMatch session, TwoPlayerInputFrame input)
        {
            var frame = session.Step(input);
            return (frame.Player1.DebugClipboard!.Single(), frame.Player2.DebugClipboard!.Single());
        }

        void CheckActive(int slot, int[] expected)
        {
            var actual = observed.Select((value, index) => (value, index))
                .Where(row => (slot == 0 ? row.value.P1 : row.value.P2).EndsWith(" 1", StringComparison.Ordinal))
                .Select(row => row.index).ToArray();
            if (!actual.SequenceEqual(expected))
                throw new InvalidOperationException($"Player {slot+1} command active at [{string.Join(",", actual)}], expected [{string.Join(",", expected)}].");
        }
    }

    internal static void CheckTicksPerSecond(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/tick-rate.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = tick-rate.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/tick-rate.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                DisplayToClipboard { text: "%d:%d"; params: TicksPerSecond, (P2, TicksPerSecond) }
            }
            """);
        string config = File.ReadAllText(Path.Combine(game, "reference/config.ini"));
        foreach (var (speed, step, render, expected, hostOverride) in new[]
        {
            (0, 5, 120, 60, 0),
            (2, 7, 30, 74, 83),
            (-9, 60, 120, 1, 0),
        })
        {
            const string settings = "reference/tick-rate.ini";
            File.WriteAllText(Path.Combine(game, settings), config
                .Replace("GameSpeed = 0", $"GameSpeed = {speed}\nGameSpeedStep = {step}")
                .Replace("Framerate = 60", $"Framerate = {render}"));
            var definition = MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def",
                "reference/fight.def", settings);
            Check(definition, expected);
            if (hostOverride != 0)
            {
                Check(definition.WithLogicTicksPerSecond(hostOverride), hostOverride);
                Check(definition, expected);
            }

            static void Check(MatchDefinition definition, int expected)
            {
                if (definition.LogicTicksPerSecond != expected)
                    throw new InvalidOperationException($"Configuration expected {expected} logic ticks.");
                var match = definition.Start(347);
                var fork = match.CaptureSnapshot().Restore();
                var input = new TwoPlayerInputFrame(0, InputBits.None, InputBits.None);
                string? first = match.Step(input).Player1.DebugClipboard?.SingleOrDefault();
                string? restored = fork.Step(input).Player1.DebugClipboard?.SingleOrDefault();
                if (first != $"{expected}:{expected}" || restored != first)
                    throw new InvalidOperationException($"TicksPerSecond {first} / {restored}, expected {expected}:{expected}.");
            }
        }
        Console.WriteLine("PASS TicksPerSecond uses configured logic rate, ignores video FPS, respects host override and survives snapshots");
    }

    internal static void CheckFightTime(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/fight-time.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = fight-time.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/fight-time.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                Var(55) := Var(55) + 1;
                if Var(55) = 2 { RoundTimeSet { value: 80; } }
                DisplayToClipboard { text: "%d %d %d %d"; params: FightTime, GameTime, TimeTotal, (P2, FightTime) }
            }
            """);
        var def = MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini");
        const int preMatch = 127;
        var match = def.StartLive(783, 0, 0, null, preMatch);
        int openingTicks = 0;
        while (match.IntroPending && openingTicks < 600)
        {
            match.StepIntro();
            openingTicks++;
        }
        if (openingTicks == 0 || match.IntroPending)
            throw new InvalidOperationException("FightTime probe needs a completed, non-empty introduction.");
        var fork = match.CaptureSnapshot().Restore();
        int initialTimer = Read(match.Step(new(0, InputBits.None, InputBits.None)), openingTicks);
        if (Read(fork.Step(new(0, InputBits.None, InputBits.None)), openingTicks) != initialTimer)
            throw new InvalidOperationException("The restored first playable tick disagreed.");
        for (int tick = 1; tick < 5; tick++)
        {
            int actual = Read(match.Step(new(tick, InputBits.None, InputBits.None)), openingTicks + tick);
            if (Read(fork.Step(new(tick, InputBits.None, InputBits.None)), openingTicks + tick) != actual)
                throw new InvalidOperationException("The restored FightTime branch disagreed.");
            if (tick == 1 && Math.Abs(actual - initialTimer) < 10)
                throw new InvalidOperationException("The authored clock edit did not distinguish FightTime from TimeTotal.");
        }

        Console.WriteLine("PASS FightTime includes introduction ticks, excludes prematch offset and follows snapshots after a timer edit");

        static int Read(CombatFrame frame, int expected)
        {
            var result = frame.Player1.DebugClipboard?.SingleOrDefault()?.Split(' ').Select(int.Parse).ToArray();
            if (result is not [var time, var gameTime, var total, var redirected]
                || time != expected || gameTime != preMatch + expected || redirected != expected)
                throw new InvalidOperationException($"Unexpected FightTime at global tick {expected}: {string.Join(", ", result ?? [])}.");
            return total;
        }
    }

    internal static void CheckAncestorDistance(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/ancestor-distance.def";
        const string observer = "chars/hit-confirm/ancestor-observer.def";
        const string arena = "stages/ancestor-depth.def";
        File.WriteAllText(Path.Combine(game, arena), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("[PlayerInfo]", "[PlayerInfo]\ntopbound = -200\nbotbound = 200"));
        const string folder = "chars/hit-confirm/";
        string character = File.ReadAllText(Path.Combine(game, fighter));
        File.WriteAllText(Path.Combine(game, observer), character
            .Replace("localcoord = 320,240", "localcoord = 640,480")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = ancestor-observer.zss"));
        File.WriteAllText(Path.Combine(game, folder + "ancestor-observer.zss"), """
            [StateDef -4]
            if RoundState = 2 && (P2, NumHelper(78)) > 0 {
                DisplayToClipboard { text: "%v:%v:%v"; params:
                    (P2, Helper(78), RootDist X), (P2, Helper(78), RootDist Y), (P2, Helper(78), RootDist Z) }
            }
            """);
        File.WriteAllText(Path.Combine(game, folder + "ancestor-distance.zss"), """
            [StateDef -4]
            if !IsHelper && RoundState = 2 && Var(54) = 0 {
                Var(54) := 1;
                PosSet { x: 20.25; y: 0; z: 3.25; }
                DisplayToClipboard { text: "%v:%v"; params: ParentDist X, RootDist Z }
                Helper { id: 77; stateno: 1770; }
            }
            [StateDef 1770; type: S; movetype: I; physics: N; anim: 0;]
            if Time = 0 {
                PosSet { x: 40.5; y: -15.5; z: 11.5; }
                Helper { id: 78; stateno: 1771; facing: -1; }
            }
            if Time = 2 { DestroySelf {} }
            [StateDef 1771; type: S; movetype: I; physics: N; anim: 0;]
            if Time = 0 { PosSet { x: 62.75; y: -28.75; z: 19.75; } }
            DisplayToClipboard { text: "%v:%v:%v:%v:%v:%v"; params:
                ParentDist X, ParentDist Y, ParentDist Z, RootDist X, RootDist Y, RootDist Z }
            """);
        foreach (bool legacy in new[] { false, true })
        {
            string definition = legacy ? character.Replace("mugenversion = 1.0", "mugenversion = 11,26,2001") : character;
            File.WriteAllText(Path.Combine(game, probe),
                definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = ancestor-distance.zss"));
            var match = MatchDefinition.Load(game, probe, observer, arena,
                "reference/fight.def", "reference/config.ini").Start(781);
            var frame = match.Step(new(0, InputBits.None, InputBits.None));
            if (frame.Player1.DebugClipboard is not ["(Undefined):(Undefined)"])
                throw new InvalidOperationException("A root character cannot query a parent or its own root.");
            string present = legacy ? "22:13:-8.25:42:28:-16.5" : "22.25:13.25:-8.25:42.5:28.75:-16.5";
            string missing = legacy ? "(Undefined):(Undefined):(Undefined):42:28:-16.5"
                : "(Undefined):(Undefined):(Undefined):42.5:28.75:-16.5";
            string cross = legacy ? "85:57:-33" : "85:57.5:-33";
            ReadChild(frame, present);
            var fork = match.CaptureSnapshot().Restore();
            for (int tick = 1; tick <= 4; tick++)
            {
                var input = new TwoPlayerInputFrame(tick, InputBits.None, InputBits.None);
                var left = match.Step(input);
                var right = fork.Step(input);
                string expected = tick < 3 ? present : missing;
                ReadChild(left, expected);
                ReadChild(right, expected);
                if (left.Player2.DebugClipboard is not [var view] || view != cross || right.Player2.DebugClipboard is not [var forkView] || forkView != cross)
                    throw new InvalidOperationException($"Unexpected redirected ancestor distance: {left.Player2.DebugClipboard?.SingleOrDefault()}, expected {cross}.");
            }
        }
        Console.WriteLine("PASS ParentDist and RootDist respect helper lineage, facing, caller scale and legacy truncation");

        static void ReadChild(CombatFrame frame, string expected)
        {
            var readings = frame.Helpers?.SingleOrDefault(helper => helper.HelperId == 78)?.Fighter.DebugClipboard;
            if (readings is not [var value] || value != expected)
                throw new InvalidOperationException($"Unexpected child distance at {frame.Frame}: {readings?.SingleOrDefault()}, expected {expected}.");
        }
    }

    internal static void CheckLastPlayerId(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/last-player-id.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = last-player-id.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/last-player-id.zss"), """
            [Statedef -4]
            if !IsHelper && RoundState = 2 {
                Var(53) := Var(53) + 1;
                if Var(53) = 2 && Command = "holdfwd" {
                    Helper { id: 77; stateno: 1770; pos: 0, 0; }
                }
                DisplayToClipboard { text: "%d %d %d"; params: LastPlayerID, (P2, LastPlayerID), NumHelper(77) }
            }
            [Statedef 1770; type: S; movetype: I; physics: N; anim: 0;]
            if Time = 0 { DestroySelf {} }
            """);
        var def = MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini");
        var match = def.Start(783);
        var opening = match.Step(new(0, InputBits.None, InputBits.None));
        var initial = int.Parse(opening.Player1.DebugClipboard![0].Split(' ')[0]);
        if (opening.Player1.DebugClipboard is not [var read] || read != $"{initial} {initial} 0")
            throw new InvalidOperationException("Both subjects must observe the same initial character ID tracker.");
        var fork = match.CaptureSnapshot().Restore();
        for (int tick = 1; tick < 7; tick++)
        {
            // Drive one extra allocation on only one branch. DestroySelf must not rewind the counter.
            var grown = match.Step(new(tick, tick == 1 ? InputBits.Right : InputBits.None, InputBits.None));
            var untouched = fork.Step(new(tick, InputBits.None, InputBits.None));
            if (untouched.Player1.DebugClipboard is not [var branch] || branch != $"{initial} {initial} 0")
                throw new InvalidOperationException("The restored branch observed allocations in another match.");
            if (tick >= 3 && (grown.Player1.DebugClipboard is not [var current] || current != $"{initial + 1} {initial + 1} 0"))
                throw new InvalidOperationException($"LastPlayerID lost the destroyed helper's allocation at tick {tick}: {string.Join(", ", grown.Player1.DebugClipboard ?? [])}.");
        }
        Console.WriteLine("PASS LastPlayerID follows helper allocation through removal, redirection and independent snapshot branches");
    }

    internal static void CheckCreationIndex(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/creation-index.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = creation-index.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/creation-index.zss"), """
            [Statedef -4]
            if !IsHelper && RoundState = 2 {
                Var(50) := Var(50) + 1;
                Var(54) := (P2, ID);
                if Var(50) = 1 {
                    Helper { id: 81; stateno: 1781; pos: 0, 0; }
                    Helper { id: 82; stateno: 1782; pos: 0, 0; }
                }
                if Var(50) = 7 { Helper { id: 83; stateno: 1782; pos: 0, 0; } }
                Var(51) := -1;
                Var(52) := -1;
                Var(53) := -1;
                if NumHelper(81) = 1 { Var(51) := (Helper(81), Index); }
                if NumHelper(82) = 1 { Var(52) := (Helper(82), Index); }
                if NumHelper(83) = 1 { Var(53) := (Helper(83), Index); }
                DisplayToClipboard { text: "%d %d %d %d %d %d"; params: Var(50), Index, (P2, Index),
                    Var(51), Var(52), Var(53); }
            }
            [Statedef 1781; type: S; movetype: I; physics: N; anim: 0;]
            if Time >= 2 { DestroySelf {} }
            [Statedef 1782; type: S; movetype: I; physics: N; anim: 0;]
            AssertSpecial { flag: RunFirst; }
            [Statedef 1783; type: S; movetype: I; physics: N; anim: 0;]
            TargetAdd { playerid: Var(54); }
            DisplayToClipboard { text: "%d %d %d %d %d %d"; params: Index, (PlayerIndex(0), PlayerNo), PlayerIndexExist(1),
                PlayerIDExist(Var(54)), PlayerIDExist(ID), NumTarget; }
            """);
        var definition = MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini");
        var match = definition.Start(783);
        var timeline = new Dictionary<int, string>();
        FightingMatch? restored = null;
        for (int i = 0; i < 10; i++)
        {
            string? row = match.Step(new(i, default, default)).Player1.DebugClipboard?.SingleOrDefault();
            if (row is null) continue;
            var split = row.IndexOf(' ');
            int tick = int.Parse(row[..split], System.Globalization.CultureInfo.InvariantCulture);
            timeline.Add(tick, row[(split + 1)..]);
            if (restored is not null)
            {
                var result = restored.Step(new(i, default, default)).Player1.DebugClipboard?.SingleOrDefault();
                if (result != row) throw new InvalidOperationException($"Index snapshot diverged: {result} != {row}.");
            }
            if (tick == 2) restored = match.CaptureSnapshot().Restore();
        }
        if (timeline.GetValueOrDefault(2) != "0 1 2 3 -1" ||
            timeline.GetValueOrDefault(6) != "0 1 -1 2 -1" ||
            timeline.GetValueOrDefault(8) != "0 1 -1 2 3")
            throw new InvalidOperationException("Creation Index did not compact or preserve order: " +
                string.Join("; ", timeline.Select(entry => $"{entry.Key}={entry.Value}")));
        var postMatch = MatchDefinition.Load(game, fighter, probe, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", roundTimeTicks: 30, matchWins: 1, maxDraws: 0).Start(783);
        for (int i = 0; i < 2000 && !postMatch.Complete; i++) postMatch.Step(new(i, default, default));
        if (!postMatch.Complete) throw new InvalidOperationException("Index fixture did not reach post-match.");
        postMatch.StepSettlement(new(-1, default, default));
        postMatch.PresentPostMatchBySide([], [1783]);
        var hidden = postMatch.StepPostMatch(characterSounds: false);
        if (!hidden.Player1.Invisible || hidden.Player2.DebugClipboard is not ["1 2 0 0 1 0"])
            throw new InvalidOperationException("Index counts a parked root, but PlayerIndex, PlayerID and TargetAdd must skip it: " +
                string.Join(", ", hidden.Player2.DebugClipboard ?? []));
        Console.WriteLine("PASS Index uses creation order through helper removal, snapshots, and disabled post-match roots");
    }

    private static void CheckHitConfirm(string game)
    {
        const string fighter = "chars/hit-confirm/fighter.def";
        var definition = MatchDefinition.Load(game, fighter, fighter, "stages/hit-confirm.def",
            "reference/fight.def", "reference/config.ini");
        var match = definition.Start(783);
        // Pinned Go cancels case hit-8. The initial down input is sampled in hitpause.
        var inputs = Enumerable.Range(0, 35).Select(frame => new TwoPlayerInputFrame(frame, frame switch
        {
            3 => InputBits.A,
            6 => InputBits.Down,
            7 => InputBits.Down | InputBits.Right,
            8 => InputBits.Right | InputBits.X,
            _ => InputBits.None
        }, InputBits.None)).ToArray();
        var snapshots = new Dictionary<int, FightingMatchSnapshot>();
        var frames = new CombatFrame[inputs.Length];
        for (int frame = 0; frame < inputs.Length; frame++)
        {
            frames[frame] = match.Step(inputs[frame]);
            if (frame is 0 or 4 or 6 or 8) snapshots.Add(frame, match.CaptureSnapshot());
        }
        if (frames[6].Player1 is not { HitPauseTime: > 0, State: 200 } ||
            frames[6].Player1.Commands.Contains("qcf_x"))
            throw new Exception("The snapshot probe must end with an unfinished command in normal-attack hitpause.");

        var snapshot = snapshots[6];
        if (snapshot.NextFrame != 7) throw new Exception("A completed frame must save the next input index.");
        if (frames[9].Player1.State != 220)
            throw new Exception("The pinned command prefix must enable a cancel at frame 9.");
        var different = snapshot.Restore();
        var changed = inputs.Skip(7).Select(input => input.Tick == 8 ? input with { Player1 = InputBits.Right } : input)
            .Select(different.Step).ToArray();
        if (changed[2].Player1.State == 220)
            throw new Exception("The alternate branch must keep the normal when the last command button is missing.");
        foreach (var (frame, saved) in snapshots)
            Compare(frames.Skip(frame + 1), saved.Restore(), inputs.Skip(frame + 1));
        Compare(frames.Skip(7), snapshot.Restore(), inputs.Skip(7));
        Console.WriteLine("PASS four completed-frame checkpoints across the hit and cancel preserve command progress, hitpause and divergent branches");
        CheckRollbackInputTimeline(definition, inputs, frames);
    }

    private static void CheckRollbackInputTimeline(MatchDefinition definition, TwoPlayerInputFrame[] inputs,
        CombatFrame[] expected)
    {
        var timeline = new RollbackTimeline(isHost: false);
        for (int frame = 2; frame < inputs.Length; frame++)
            timeline.AddLocalInput(frame, new(inputs[frame].Player2, inputs[frame].Analog2));
        var match = definition.Start(783);
        var checkpoints = new Dictionary<int, FightingMatchSnapshot>();
        CombatFrame? predicted = null;
        for (int frame = 0; frame < RollbackPeer.PredictionLimit; frame++)
        {
            checkpoints.Add(frame, match.CaptureSnapshot());
            predicted = match.Step(NextInput());
        }
        if (timeline.TryAdvance(out _) || timeline.TryGetConfirmed(0, out _) ||
            predicted?.Player2.Life == expected[RollbackPeer.PredictionLimit - 1].Player2.Life)
            throw new Exception("An unconfirmed attack must exercise prediction and stop at the original eight-frame barrier.");

        for (int frame = 0; frame <= RollbackPeer.PredictionLimit; frame++)
            Receive(frame);
        if (!timeline.TryGetConfirmed(2, out _) || timeline.TryGetConfirmed(3, out _) || timeline.FirstIncorrectFrame != 3)
            throw new Exception("Confirmation must stop before the first incorrect attack until it has been re-simulated.");
        int restored = timeline.Rewind();
        match = checkpoints[restored].Restore();
        for (int frame = restored; frame <= RollbackPeer.PredictionLimit; frame++)
            CompareFrame(expected[frame], match.Step(NextInput()));

        checkpoints.Clear();
        for (int frame = 9; frame <= 12; frame++)
        {
            checkpoints.Add(frame, match.CaptureSnapshot());
            _ = match.Step(NextInput());
            Receive(frame);
            if (timeline.FirstIncorrectFrame is not null)
            {
                restored = timeline.Rewind();
                match = checkpoints[restored].Restore();
                CompareFrame(expected[frame], match.Step(NextInput()));
            }
        }
        for (int frame = 0; frame <= 12; frame++)
        {
            if (!timeline.TryGetConfirmed(frame, out var confirmed) || confirmed.ForSlot(1).Buttons != inputs[frame].Player1 ||
                confirmed.ForSlot(2).Buttons != inputs[frame].Player2)
                throw new Exception($"Confirmed frame {frame} did not keep its original controller assignment.");
        }
        timeline.DiscardBefore(13);
        if (timeline.TryGetConfirmed(12, out _))
            throw new Exception("An already published frame must no longer be retained.");
        for (int frame = 13; frame < inputs.Length; frame++)
        {
            Receive(frame);
            CompareFrame(expected[frame], match.Step(NextInput()));
        }
        Console.WriteLine("PASS late rollback input rewinds the real match and reproduces hitpause, cancel and confirmed audio events");

        void Receive(int frame) => timeline.AddRemoteInput(frame, new(inputs[frame].Player1, inputs[frame].Analog1));
        TwoPlayerInputFrame NextInput()
        {
            if (!timeline.TryAdvance(out var frame)) throw new Exception("Expected a simulation input.");
            var left = frame.ForSlot(1);
            var right = frame.ForSlot(2);
            return new(frame.Tick, left.Buttons, right.Buttons) { Analog1 = left.Analog, Analog2 = right.Analog };
        }
    }

    private static void CheckRoundProgress(MatchDefinition definition, CombatInputTape tape)
    {
        var match = definition.StartLive(tape.Seed);
        match.StepIntro();
        var opening = match.CaptureSnapshot().Restore();
        while (match.IntroPending && opening.IntroPending)
            CompareFrame(match.StepIntro(), opening.StepIntro());
        if (match.IntroPending || opening.IntroPending || opening.NextFrame != 0)
            throw new Exception("The live opening must unlock frame zero on the same tick after restoration.");

        foreach (var input in tape.Frames.Take(159)) match.Step(input);
        var fork = match.Fork();
        var continuation = tape.Frames.Skip(159).ToArray();
        var expected = continuation.Select(match.Step).ToArray();
        Compare(expected, fork, continuation);
        if (expected.All(frame => frame.Round.Number < 2) || !match.Complete || !fork.Complete ||
            match.WinnerTeam != fork.WinnerTeam || match.RecordedScores != fork.RecordedScores)
            throw new Exception("The round fork must go through the next round and settle the same match.");
        Console.WriteLine("PASS a live opening restoration and a fork from the first KO preserve round clocks and settlement");
        CheckSettlement(match, expected[^1]);
    }

    private static void CheckSettlement(FightingMatch match, CombatFrame lastCombat)
    {
        long nextCombatFrame = match.NextFrame;
        var handoffInput = new TwoPlayerInputFrame(-1, InputBits.A, InputBits.Right) { Analog1 = new(17, 0, 0, 0, 0, 0) };
        var handoff = match.StepSettlement(handoffInput);
        if (handoff.Input != handoffInput || handoff.Frame != -1 || handoff.Tick != lastCombat.Tick + 1 ||
            handoff.Round.Intro != lastCombat.Round.Intro - 1 || handoff.RoundState != 0 || !handoff.Round.MatchOver)
            throw new Exception("The replay handoff must advance the settled match once with its actual input.");

        match.PresentPostMatchBySide([], []);
        var restored = match.CaptureSnapshot().Restore();
        var victoryInput = new TwoPlayerInputFrame(-1, InputBits.None, InputBits.X);
        var victory = match.StepPostMatch(victoryInput, characterSounds: false);
        if (victory.Input != victoryInput || victory.Tick != handoff.Tick + 1 || victory.Round.Intro != handoff.Round.Intro - 1 ||
            !victory.Player1.Invisible || !victory.Player2.Invisible || victory.Player1.StateTime != handoff.Player1.StateTime ||
            victory.Player2.StateTime != handoff.Player2.StateTime || match.NextFrame != nextCombatFrame)
            throw new Exception("The results clock must advance while disabled fighters and the numbered combat tape remain settled.");
        CompareFrame(victory, restored.StepPostMatch(victoryInput, characterSounds: false));

        try
        {
            restored.StepSettlement(handoffInput);
            throw new Exception("A restored results screen replayed the one-time match handoff.");
        }
        catch (InvalidOperationException) { }
        Console.WriteLine("PASS the replay settlement and results samples preserve the combat tape and restore independently");
    }

    private static void CheckCpuRandom(MatchDefinition definition)
    {
        var match = definition.Start(783, 8, 8);
        var inputs = Enumerable.Range(0, 140).Select(frame => new TwoPlayerInputFrame(frame, default, default)).ToArray();
        foreach (var input in inputs.Take(99)) match.Step(input);
        var before = match.Step(inputs[99]);
        var saved = match.CaptureSnapshot();
        var expected = inputs.Skip(100).Select(match.Step).ToArray();
        if (expected[0].RngState == before.RngState || expected.All(frame => frame.RngState == expected[0].RngState))
            throw new Exception("The CPU snapshot must observe the advancing match random stream.");
        Compare(expected, saved.Restore(), inputs.Skip(100));
        Compare(expected, saved.Restore(), inputs.Skip(100));
        Console.WriteLine("PASS restored CPU command histories consume the same subsequent shared RNG stream");
    }

    private static void CheckLinkedCharacters(string game)
    {
        const string original = "chars/hit-confirm/fighter.def";
        const string fighter = "chars/hit-confirm/snapshot-probe.def";
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, original))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = snapshot-probe.cns"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/snapshot-probe.cns"), """
            [Statedef -2]
            [State -2, Summon a helper sharing its parent's colors]
            type = Helper
            trigger1 = !IsHelper && RoundState = 2 && NumHelper(72) = 0
            id = 72
            stateno = 720
            postype = p1
            pos = 0,0
            ownpal = 0

            [State -2, Keep the struck opponent bound]
            type = TargetBind
            trigger1 = !IsHelper && NumTarget > 0 && RoundTime = 10
            time = 6
            pos = 22,-4
            ignorehitpause = 1

            [State -2, Change the shared palette on the chosen branch]
            type = PalFX
            trigger1 = !IsHelper && Command = "holdfwd"
            time = 10
            add = 60,0,0

            [Statedef 720]
            type = S
            movetype = I
            physics = N
            anim = 0

            [State 720, Follow the copied parent]
            type = PosSet
            trigger1 = 1
            x = (Parent, Pos X) + 4

            [State 720, Persistent effect bound to the helper]
            type = Explod
            trigger1 = Time = 0
            anim = 0
            id = 72
            postype = p1
            bindtime = -1
            removetime = -1
            """);
        MatchDefinition definition;
        try
        {
            definition = MatchDefinition.Load(game, fighter, original, "stages/hit-confirm.def",
                "reference/fight.def", "reference/config.ini");
        }
        catch (StateCompileException error)
        {
            throw new Exception($"Invalid linked-character fixture: {error.Diagnostic}", error);
        }
        var match = definition.Start(783);
        CombatFrame? checkpoint = null;
        for (int frame = 0; frame < 14; frame++)
        {
            var current = match.Step(new(frame, frame == 3 ? InputBits.A : InputBits.None, InputBits.None));
            if (current.Player2.TargetBinding is { Remaining: > 0 } && current.Helpers is [{ HelperId: 72 }] &&
                current.Explods.Count > 0)
            {
                checkpoint = current;
                break;
            }
        }
        if (checkpoint is null)
            throw new Exception("The graph probe must contain a bound target, its attacker, a helper and an active Explod.");
        var saved = match.CaptureSnapshot();
        var continuation = Enumerable.Range((int)saved.NextFrame, 16)
            .Select(frame => new TwoPlayerInputFrame(frame, InputBits.Right, InputBits.None)).ToArray();
        var expected = continuation.Select(match.Step).ToArray();
        if (expected.All(frame => frame.Player1.PaletteEffect is null || frame.Helpers is not [{ Fighter.PaletteEffect: not null }]))
            throw new Exception("The branch must apply the changed palette to both parent and helper.");
        var idle = saved.Restore();
        foreach (var input in continuation)
        {
            var frame = idle.Step(input with { Player1 = InputBits.None });
            if (frame.Player1.PaletteEffect is not null || frame.Helpers is [{ Fighter.PaletteEffect: not null }])
                throw new Exception("One branch's shared palette or actor callbacks changed a different branch.");
        }
        Compare(expected, saved.Restore(), continuation);
        Console.WriteLine("PASS rollback keeps target, parent and bound Explod links and preserves the branch-local shared palette");
    }

    internal static void CheckProjectileExpiry(string game)
    {
        const string baseFighter = "chars/hit-confirm/robot.def";
        const string fixture = "chars/hit-confirm/snapshot-shot.def";
        File.WriteAllText(Path.Combine(game, fixture), File.ReadAllText(Path.Combine(game, baseFighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = snapshot-shot.zss")
            .Replace("anim = robot.air", "anim = snapshot-shot.air"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/snapshot-shot.air"),
            File.ReadAllText(Path.Combine(game, "chars/hit-confirm/robot.air")) + """


            [Begin Action 930]
            0,0,0,0,-1

            [Begin Action 931]
            0,0,0,0,3
            """);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/snapshot-shot.zss"), """
            [Statedef -4]
            if RoundState = 2 && Var(50) = 0 {
                Var(50) := 1;
                Projectile { projid: 0; projanim: 930; projremanim: 931; offset: 0, -90; projremovetime: 5 }
                Projectile { projid: 56; projanim: 930; projremanim: 931; offset: 0, -90; projremovetime: 12 }
            }
            if RoundState = 2 && InputTime(x) = 1 && Var(51) = 0 {
                Var(51) := 1;
                Projectile { projid: 77; projanim: 930; projremanim: 931; offset: 0, -90; projremovetime: 12 }
            }
            """);
        var definition = MatchDefinition.Load(game, fixture, baseFighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini");
        var match = definition.Start(783);
        var a = Enumerable.Range(0, 18).Select(frame =>
            new TwoPlayerInputFrame(frame, InputBits.None, InputBits.None)).ToArray();
        const int boundary = 5;
        var b = a.ToArray();
        b[boundary] = b[boundary] with { Player1 = InputBits.X };
        var prefix = a.Take(boundary).Select(match.Step).ToArray();
        var shots = prefix[^1].Projectiles;
        if (shots.Single(p => p.Id == 0) is not { Status: ProjectileStatus.Active, Action: 930 } ||
            shots.Single(p => p.Id == 56) is not { Status: ProjectileStatus.Active, Action: 930 })
            throw new Exception("Both projectiles must be active before the first unconsumed input.");
        var saved = match.CaptureSnapshot();
        if (saved.NextFrame != boundary)
            throw new Exception("Projectile snapshot must point to the first unconsumed input.");
        var expectedA = a.Skip(boundary).Select(match.Step).ToArray();
        if (expectedA[0].Projectiles.Single(p => p.Id == 0) is not { Status: ProjectileStatus.Removed, Action: 931 } ||
            expectedA[^1].Projectiles.Any(p => p.Id == 0))
            throw new Exception("Projectile ID 0 must enter its removal animation then leave the match.");
        var expectedB = b.Select(definition.Start(783).Step).ToArray()[boundary..];
        if (expectedA.Any(frame => frame.Projectiles.Any(p => p.Id == 77)) ||
            !expectedB.Any(frame => frame.Projectiles.Any(p => p.Id == 77 && p.Status == ProjectileStatus.Active)))
            throw new Exception("Only the alternate branch should introduce a third active projectile.");
        foreach (var branch in new[] { (expectedB, b), (expectedA, a), (expectedA, a) })
            Compare(branch.Item1, saved.Restore(), branch.Item2.Skip(boundary));
        Console.WriteLine("PASS projectile snapshot preserves active/removing order and independent A/B/A futures");
    }

    private static void CheckHelperHitTargets(string game)
    {
        const string directory = "chars/hit-confirm";
        const string fighter = directory + "/snapshot-helper-hit.def";
        var original = File.ReadAllText(Path.Combine(game, directory, "robot.def"));
        File.WriteAllText(Path.Combine(game, fighter), original
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = snapshot-helper-hit.cns")
            .Replace("anim = robot.air", "anim = snapshot-helper-hit.air"));
        File.WriteAllText(Path.Combine(game, directory, "snapshot-helper-hit.air"),
            File.ReadAllText(Path.Combine(game, directory, "robot.air")) + """


            [Begin Action 410]
            Clsn1Default: 1
            Clsn1[0] = -20,-22,20,0
            0,0,0,0,-1
            """);
        File.WriteAllText(Path.Combine(game, directory, "snapshot-helper-hit.cns"), """
            [Statedef -4]
            [State -4, Attacking helper]
            type = Helper
            triggerall = RoundState = 2 && !IsHelper
            trigger1 = TeamSide = 1 && NumHelper(410) = 0
            id = 410
            stateno = 410
            postype = p2
            pos = 37,0

            [State -4, First defending helper]
            type = Helper
            triggerall = RoundState = 2 && !IsHelper
            trigger1 = TeamSide = 2 && NumHelper(421) = 0
            id = 421
            stateno = 420
            postype = p1
            pos = 37,0

            [State -4, Second defending helper]
            type = Helper
            triggerall = RoundState = 2 && !IsHelper
            trigger1 = TeamSide = 2 && NumHelper(422) = 0
            id = 422
            stateno = 420
            postype = p1
            pos = -20,0

            [Statedef 410]
            type = S
            movetype = A
            physics = N
            anim = 410

            [State 410, Keep the HitDef active after the first contact]
            type = HitDef
            trigger1 = Time = 0
            attr = S, NA
            damage = 30,0
            hitflag = MAF
            pausetime = 0,0
            hitonce = 0
            ground.type = High
            ground.hittime = 8
            ground.velocity = 0,0
            sparkno = -1
            hitsound = -1

            [Statedef 420]
            type = S
            movetype = I
            physics = N
            anim = 0

            [State 420, Enter the active hitbox later]
            type = PosSet
            trigger1 = IsHelper(422) && Time = 2
            x = 15
            """);
        var match = MatchDefinition.Load(game, fighter, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini").Start(1729);
        var first = match.Step(new(0, InputBits.None, InputBits.None));
        if (first.Contacts is not [{ Attacker: 1, Target: 2 }])
            throw new Exception("The first defending helper must be hit at tick zero.");
        var snapshot = match.CaptureSnapshot();
        var inputs = Enumerable.Range(1, 8).Select(tick => new TwoPlayerInputFrame(tick, InputBits.None, InputBits.None)).ToArray();
        var expected = inputs.Select(match.Step).ToArray();
        if (expected[1].Contacts is not [{ Attacker: 1, Target: 2 }] || expected.Sum(frame => frame.Contacts.Count) != 1)
            throw new Exception("The same HitDef must hit the second helper on tick two and remember both character IDs.");
        var last = expected[^1];
        if (last.Player2.Life != first.Player2.Life || last.Helpers is not { } helpers ||
            helpers.Single(h => h.HelperId == 421).Fighter.Life >= first.Helpers!.Single(h => h.HelperId == 421).Fighter.Life ||
            helpers.Single(h => h.HelperId == 422).Fighter.Life >= first.Helpers!.Single(h => h.HelperId == 422).Fighter.Life)
            throw new Exception("Both helpers must take damage independently of their root.");
        if (last.Player2.Hit.Power != first.Player2.Hit.Power)
            throw new Exception("A normal defending helper must not award its root power when hit.");
        Compare(expected, snapshot.Restore(), inputs);
        Compare(expected, snapshot.Restore(), inputs);
        Console.WriteLine("PASS a restored active HitDef remembers the first helper and can still hit a sibling in the same slot");
    }

    private static void Compare(IEnumerable<CombatFrame> expected, FightingMatch branch, IEnumerable<TwoPlayerInputFrame> inputs)
    {
        foreach (var (frame, input) in expected.Zip(inputs))
            CompareFrame(frame, branch.Step(input));
    }

    private static void CompareFrame(CombatFrame expected, CombatFrame actual)
    {
        byte[] before = FrameBytes(expected), after = FrameBytes(actual);
        if (before.AsSpan().SequenceEqual(after)) return;
        using var left = JsonDocument.Parse(before);
        using var right = JsonDocument.Parse(after);
        throw new Exception($"Restored combat first differs at frame {expected.Frame}: " +
            DescribeDifference(left.RootElement, right.RootElement, "frame"));
    }

    private static string DescribeDifference(JsonElement expected, JsonElement actual, string path)
    {
        if (expected.ValueKind == JsonValueKind.Object && actual.ValueKind == JsonValueKind.Object)
        {
            foreach (var field in expected.EnumerateObject())
            {
                string child = $"{path}.{field.Name}";
                if (!actual.TryGetProperty(field.Name, out var value)) return $"{child} is missing";
                if (field.Value.GetRawText() != value.GetRawText())
                    return DescribeDifference(field.Value, value, child);
            }
        }
        else if (expected.ValueKind == JsonValueKind.Array && actual.ValueKind == JsonValueKind.Array)
        {
            if (expected.GetArrayLength() != actual.GetArrayLength())
                return $"{path} has {expected.GetArrayLength()}/{actual.GetArrayLength()} entries";
            for (int i = 0; i < expected.GetArrayLength(); i++)
                if (expected[i].GetRawText() != actual[i].GetRawText())
                    return DescribeDifference(expected[i], actual[i], $"{path}[{i}]");
        }
        return $"{path} expected {expected.GetRawText()}, got {actual.GetRawText()}";
    }

    private static byte[] FrameBytes(CombatFrame frame) => JsonSerializer.SerializeToUtf8Bytes(new
    {
        Combat = frame,
        frame.Round.Announcements,
        frame.Round.WinIcons,
        First = new { frame.Player1.PowerMeter, frame.Player1.AiLevel, frame.Player1.ScoreTotal },
        Second = new { frame.Player2.PowerMeter, frame.Player2.AiLevel, frame.Player2.ScoreTotal }
    });
}
