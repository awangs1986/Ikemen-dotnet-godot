using System.Globalization;
using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class TurnsRosterChecks
{
    internal static void Run(string game, string fighter)
    {
        var setup = BuildFixture(game, fighter);
        var definition = setup.Load(game);
        if (definition.GetHudFighter(2, 1).Name != "turns-2")
            throw new Exception("The reserve's name and portrait source must follow roster order.");
        var match = definition.Start(783);
        string[] expected = ReadExpected("knockout");
        var inputs = new List<TwoPlayerInputFrame>();
        FightingMatchSnapshot? beforeReplacement = null;
        foreach (var row in expected)
        {
            if (match.Complete) throw new Exception($"The Turns match settled early at frame {match.NextFrame}.");
            long tick = match.NextFrame;
            var input = new TwoPlayerInputFrame(tick, tick % 2 == 0 ? InputBits.A : InputBits.None, InputBits.None);
            inputs.Add(input);
            var frame = match.Step(input);
            CheckFrame(row, frame);
            if (frame.Round is { Number: 1, Over: true }) beforeReplacement = match.CaptureSnapshot();
        }
        if (!match.Complete || match.WinnerTeam != 1 || beforeReplacement is null)
            throw new Exception("The Single fighter must win the match after the third Turns knockout.");

        var restored = beforeReplacement.Restore();
        for (int i = (int)restored.NextFrame; i < expected.Length; i++)
            CheckFrame(expected[i], restored.Step(inputs[i]));
        if (!restored.Complete || restored.WinnerTeam != 1)
            throw new Exception("Restoring the outgoing character did not reproduce the Turns settlement.");

        string recording = Path.Combine(game, "turns-diagnostic.json");
        DiagnosticReplay.Write(recording, definition, 783, inputs);
        var replay = DiagnosticReplay.Read(recording);
        var replayMatch = replay.LoadDefinition(game, setup).Start(replay.Tape.Seed);
        foreach (var input in replay.Tape.Frames)
            CheckFrame(expected[(int)input.Tick], replayMatch.Step(input));
        var reserves = setup.Player2TurnsReserves!;
        var reordered = setup with { Player2TurnsReserves = reserves.Reverse().ToArray() };
        try
        {
            replay.LoadDefinition(game, reordered);
            throw new Exception("Reordering the recorded Turns reserves should be rejected.");
        }
        catch (InvalidDataException) { }

        var timeout = setup with
        {
            Player1 = setup.Player2,
            Player2 = setup.Player1,
            Player1TurnsReserves = reserves,
            Player2TurnsReserves = null,
            RoundTimeTicks = 12,
        };
        var timedMatch = timeout.Load(game).Start(783);
        string[] timedFrames = ReadExpected("timeout");
        foreach (var row in timedFrames)
            CheckFrame(row, timedMatch.Step(new(timedMatch.NextFrame, InputBits.None, InputBits.None)));
        if (!timedMatch.Complete || timedMatch.WinnerTeam != 2)
            throw new Exception("The still-living Turns members must be eliminated by time over.");

        Console.WriteLine($"PASS pinned Go Turns: {expected.Length} knockout frames, {timedFrames.Length} timeout frames, snapshot and diagnostic replay");
        CheckSynchronizedReplacement(game, setup, inputs);
        CheckDesktopReserveLoading(game, setup, inputs);
        CheckPreloadedIds(game, fighter);
    }

    private static void CheckPreloadedIds(string game, string fighter)
    {
        const string config = "reference/turns-ids.ini";
        var folder = Path.Combine(game, "chars/hit-confirm");
        string original = File.ReadAllText(Path.Combine(game, fighter));
        File.WriteAllText(Path.Combine(folder, "turns-ids.zss"), """
            [StateDef -4]
            if PlayerNo = 1 { DisplayToClipboard { text: "%d"; params: LastPlayerID; } }
            if PlayerNo = 2 && RoundState = 2 { LifeSet { value: 0; } }
            """);
        for (int slot = 1; slot <= 6; slot++)
            File.WriteAllText(Path.Combine(folder, $"turns-id{slot}.def"),
                original.Replace("Robot Duelist", "Unit" + slot)
                    .Replace("st4 = round.cns", "st4 = round.cns\nst5 = turns-ids.zss"));
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", plan => plan);
        foreach (bool loading in new[] { false, true })
        {
            string settings = File.ReadAllText(Path.Combine(game, "reference/config.ini"))
                .Replace("[Config]", $"[Config]\nTurnsLoading = {(loading ? 1 : 0)}");
            File.WriteAllText(Path.Combine(game, config), settings);
            var plan = modes.Open(game, ["-config", config, "-p1", "hit-confirm/turns-id1.def",
                "-p2", "hit-confirm/turns-id2.def", "-s", "stages/robot-duel.def"], persist: false);
            var def = QuickVersusMatch.LoadSelected(plan, plan.CommandLine, default, new(1, 1) { Name = "versus" },
                [new("chars/hit-confirm/turns-id3.def")],
                [new("chars/hit-confirm/turns-id4.def"), new("chars/hit-confirm/turns-id6.def")]).Definition;
            var match = def.Start(783);
            var actual = new List<(int Member, int Id, string Last)>();
            while (!match.Complete && match.NextFrame < 400)
            {
                if (match.TurnsMemberChangePending) match = match.CaptureSnapshot().Restore();
                var frame = match.Step(new(match.NextFrame, InputBits.None, InputBits.None));
                if (frame.Round.Number == actual.Count + 1 && frame.Round.Intro == 0)
                {
                    var team = frame.Player2.Team ?? throw new Exception("Missing Turns player");
                    actual.Add((team.MemberIndex, team.CharacterId, frame.Player1.DebugClipboard!.Single()));
                    match.CaptureTurnsPreload()?.Invoke();
                }
            }
            // With preloading, P1's hidden member gets 59 while P2's second is
            // active. The next fresh P2 entrant must skip 59, not reuse 57.
            (int, int, string)[] expected = loading
                ? [(0, 57, "57"), (1, 58, "59"), (2, 60, "60")]
                : [(0, 57, "57"), (1, 58, "58"), (2, 57, "57")];
            if (!match.Complete || match.WinnerTeam != 1 || !actual.SequenceEqual(expected))
                throw new Exception($"Unexpected Turns ID history (preload={loading}): {string.Join(", ", actual)}");
        }
        Console.WriteLine("PASS Turns preloaded slots reserve script IDs without changing the legacy loader");
    }

    private static void CheckDesktopReserveLoading(string game, MatchSetup setup, IReadOnlyList<TwoPlayerInputFrame> inputs)
    {
        var authored = setup.Player2TurnsReserves!;
        const string broken = "chars/hit-confirm/turns-broken.def";
        File.WriteAllText(Path.Combine(game, broken), File.ReadAllText(Path.Combine(game, authored[1].Character))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = turns-broken.cns", StringComparison.Ordinal));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/turns-broken.cns"), """
            [Statedef -2]
            [State -2, Invalid reserve controller]
            type = InvalidTurnsReserveController
            trigger1 = 1
            """);
        var reserves = new[] { authored[0] with { Palette = 2 }, authored[1] with { Character = broken } };
        foreach (bool enabled in new[] { false, true })
        {
            string config = $"reference/turns-stage-{enabled}.ini";
            File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, setup.Config!))
                .Replace("[Config]", $"[Config]\nTurnsLoading = {(enabled ? 1 : 0)}", StringComparison.Ordinal));
            string[] arguments = ["-config", config, "-p1", setup.Player1, "-p2", setup.Player2, "-s", setup.Stage];
            var modes = new DesktopGameModes<DesktopStartupPlan>();
            modes.Register("reference/match.lua", plan => plan);
            var startup = modes.Open(game, arguments, persist: false);
            var definition = QuickVersusMatch.LoadSelected(startup, startup.CommandLine, default,
                new(1, 1) { Name = "freebattle", SuppressDialogue = true }, null, reserves).Definition;
            if (definition.GetHudFighter(2, 2).Name != "turns-3" || definition.GetHudFighter(2, 2).Sprites is null)
                throw new Exception("The HUD must still be able to display a deferred reserve's name and sprite.");
            const int preMatchTime = 1146;
            var match = definition.Start(783, 0, 0, null, preMatchTime);
            var prepare = match.CaptureTurnsPreload();
            if ((prepare is not null) != enabled)
                throw new Exception("Turns Loading must control background preparation.");
            prepare?.Invoke();

            while (!match.TurnsMemberChangePending) match.Step(inputs[(int)match.NextFrame]);
            long handoff = match.NextFrame;
            int seed = match.RngState;
            match.PrepareTurnsReplacement();
            if (match.NextFrame != handoff || match.RngState != seed || match.ActiveLineup.Second != 0)
                throw new Exception("Preparing a replacement must leave the outgoing input, fighter and RNG in place.");
            var promoted = match.Step(inputs[(int)match.NextFrame]);
            if (promoted.Round is not { Number: 2, FirstWins: 1 } || promoted.Player2.Team?.MemberIndex != 1)
                throw new Exception("Loading must promote the selected reserve and retain the score.");
            if (promoted.ScriptGameTime != preMatchTime)
                throw new Exception($"The reserve's first GameTime must return to {preMatchTime}, got {promoted.ScriptGameTime}.");
            if (enabled)
                ExpectBrokenReserve(match.CaptureTurnsPreload() ?? throw new Exception("The third member must now be on deck."));
            while (!match.TurnsMemberChangePending) match.Step(inputs[(int)match.NextFrame]);
            long boundary = match.NextFrame;
            ExpectBrokenReserve(match.PrepareTurnsReplacement);
            ExpectBrokenReserve(() => match.Step(inputs[(int)boundary]));
            if (match.NextFrame != boundary || !match.TurnsMemberChangePending || match.ActiveLineup.Second != 1)
                throw new Exception("A failed replacement must preserve the live round boundary.");
        }
        Console.WriteLine("PASS Turns Loading prepares only the next reserve and disabled loading waits until promotion");

        static void ExpectBrokenReserve(Action prepare)
        {
            try { prepare(); }
            catch (Ikemen.Core.States.StateCompileException error) when (error.Diagnostic.Source.EndsWith("turns-broken.cns"))
            {
                return;
            }
            throw new Exception("The broken third member must report its state file when its battle program is loaded.");
        }
    }

    private static void CheckSynchronizedReplacement(string game, MatchSetup setup, IReadOnlyList<TwoPlayerInputFrame> inputs)
    {
        const string probe = "chars/hit-confirm/turns-synchronized.def";
        const string caption = "Reserve clock synchronized";
        string folder = Path.Combine(game, Path.GetDirectoryName(probe)!);
        var reserves = setup.Player2TurnsReserves!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, reserves[0].Character))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = turns-synchronized.cns"));
        File.WriteAllText(Path.Combine(folder, "turns-synchronized.cns"), $$"""
            [Statedef -4]
            [State -4, display the synchronized clock]
            type = Text
            trigger1 = GameTime = 4868
            text = "{{caption}}"
            font = -1
            removetime = 2
            """);
        var match = (setup with { Player2TurnsReserves = [reserves[0] with { Character = probe }, reserves[1]] })
            .Load(game).Start(783);
        foreach (var input in inputs)
        {
            if (match.TurnsMemberChangePending) break;
            match.Step(input);
        }
        if (!match.TurnsMemberChangePending)
            throw new Exception("The synchronized Turns session must wait for its reserve between rounds.");

        // Use the independently recorded seed and clock for a new Turns fighter.
        match.SynchronizeNextTurnsRound(93750682, 4868);
        var resumed = match.CaptureSnapshot().Restore().Step(inputs[(int)match.NextFrame]);
        if (resumed.Round is not { Number: 2, FirstWins: 1, SecondWins: 0 } || resumed.Player2.Team?.MemberIndex != 1 ||
            resumed.RngState != 93750682 || resumed.Texts?.Any(text => text.Text == caption) != true)
            throw new Exception("The first frame of the Turns reserve must use the synchronized random seed and clock and preserve the score.");
        Console.WriteLine("PASS the synchronized Turns reserve sees the new clock and seed on its first frame");
    }

    // Observer for 81c6da71, one row per tick. See CheckFrame for column order.
    private static string[] ReadExpected(string finish) =>
        File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, $"turns-{finish}-expected.txt"));

    private static void CheckFrame(string expected, CombatFrame frame)
    {
        var round = frame.Round;
        string actual = string.Join(' ', new[] { frame.Frame, frame.Tick, round.Number, round.Intro, (int)round.Finish,
            round.Winner, round.FirstWins, round.SecondWins, round.Draws, round.Over ? 1 : 0, round.MatchOver ? 1 : 0 }
            .Select(value => value.ToString(CultureInfo.InvariantCulture))) +
            $" {Fighter(frame.Player1)} {Fighter(frame.Player2)}";
        if (actual != expected)
            throw new Exception($"Turns frame {frame.Frame}. Expected {expected}. Got {actual}.");

        static string Fighter(FighterFrame player)
        {
            var member = player.Team ?? throw new Exception("The Turns frame is missing its active member.");
            return FormattableString.Invariant($"{member.CharacterId} {member.MemberIndex} {member.RoundsExisted} {player.Life} {player.MaximumLife} {player.Hit.RedLife} {player.Hit.Power}");
        }
    }

    private static MatchSetup BuildFixture(string game, string fighter)
    {
        string chars = Path.Combine(game, "chars", "hit-confirm");
        string original = File.ReadAllText(Path.Combine(game, fighter));
        string body = File.ReadAllText(Path.Combine(chars, "body.cns"));
        string moves = File.ReadAllText(Path.Combine(chars, "moves.cns"));
        (int Life, int Power)[] meters = [(130, 3000), (101, 3000), (126, 60), (143, 3000)];
        for (int i = 0; i < meters.Length; i++)
        {
            string name = $"turns-{i}";
            File.WriteAllText(Path.Combine(chars, name + ".def"), original.Replace("Robot Duelist", name)
                .Replace("cns = body.cns", $"cns = {name}.cns").Replace("st1 = body.cns", $"st1 = {name}.cns")
                .Replace("st = moves.cns", $"st = {name}-moves.cns"));
            File.WriteAllText(Path.Combine(chars, name + ".cns"), body.Replace("life = 130", $"life = {meters[i].Life}")
                .Replace("power = 3000", $"power = {meters[i].Power}"));
            string authored = i switch
            {
                0 => moves.Replace("damage = 45,7", "damage = 300,7") + """

                    [Statedef -2]
                    [State -2, Controlled life loss]
                    type = LifeSet
                    trigger1 = RoundNo = 1 && RoundState = 2 && Life = LifeMax
                    value = 100

                    """,
                1 => moves + """

                    [Statedef -2]
                    [State -2, Charge outgoing power]
                    type = PowerSet
                    trigger1 = RoundState = 2 && Power < 95
                    value = 95

                    """,
                _ => moves
            };
            if (i > 0)
            {
                if (i != 1) authored += "\n[Statedef -2]\n";
                authored += """

                    [State -2, Controlled timeout loss]
                    type = LifeSet
                    trigger1 = RoundState = 2 && TimeRemaining <= 12 && Life = LifeMax
                    value = 10

                    """;
            }
            File.WriteAllText(Path.Combine(chars, name + "-moves.cns"), authored);
        }
        const string config = "reference/turns-config.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, "reference/config.ini"))
            .Replace("States =", "States = data/turns-recovery.zss")
            .Replace("Time = 99", """
                Time = 99
                Life = 120
                RedLife = 1
                Team.SingleVsTeamLife = 125
                Team.LifeShare = 1
                Turns.Recovery.Base = 2
                Turns.Recovery.Bonus = 1
                """));
        Directory.CreateDirectory(Path.Combine(game, "data"));
        // Ikemen GO 81c6da71, data/system.zss. See src/Ikemen.Core/THIRD-PARTY-NOTICES.txt.
        File.WriteAllText(Path.Combine(game, "data/turns-recovery.zss"), """
            [StateDef +1]
            if !isHelper && roundTime = 0 {
                map(_iksys_lifeRecoveryValue) := 0;
                map(_iksys_lifeRecoveryFlag) := 0;
            }
            if !isHelper && win && roundState = 4 {
                if map(_iksys_lifeRecoveryFlag) = 0
                && (((teamMode = Turns || enemy,teamMode = Turns) && !matchOver) || gameVar(persistlife)) {
                    let base = lifeMax * gameOption(options.turns.recovery.base) / 100;
                    let bonus = lifeMax * gameOption(options.turns.recovery.bonus) / 100;
                    let timeRatio = float(timeRemaining) / (timeRemaining + timeElapsed);
                    if timeRemaining < 0 {
                        let timeRatio = 1;
                    }
                    map(_iksys_lifeRecoveryValue) := round($base + $bonus * $timeRatio, 0);
                    map(_iksys_lifeRecoveryFlag) := 1;
                }
                if map(_iksys_lifeRecoveryValue) > 0 {
                    assertSpecial{flag: roundNotOver; flag2: roundNotSkip}
                    let lifeStep = Min(3, map(_iksys_lifeRecoveryValue));
                    lifeAdd{value: $lifeStep}
                    mapAdd{map: "_iksys_lifeRecoveryValue"; value: -$lifeStep}
                }
                if life >= lifeMax {
                    map(_iksys_lifeRecoveryValue) := 0;
                }
            }
            """);
        return new("chars/hit-confirm/turns-0.def", "chars/hit-confirm/turns-1.def", "stages/hit-confirm.def",
            "reference/fight.def", config)
        {
            MatchWins = 1,
            Player2TurnsReserves = [new("chars/hit-confirm/turns-2.def", 1), new("chars/hit-confirm/turns-3.def", 1)]
        };
    }
}
