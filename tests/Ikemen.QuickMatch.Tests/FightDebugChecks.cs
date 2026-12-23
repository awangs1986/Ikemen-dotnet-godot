using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class FightDebugChecks
{
    internal static void CheckLifebarScriptFlag(string game, MatchSetup setup)
    {
        const string fixture = "chars/hit-confirm/debug-lifebar-flag.def";
        string path = Path.Combine(game, fixture);
        File.WriteAllText(path, File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = debug-lifebar-flag.zss"));
        File.WriteAllText(Path.ChangeExtension(path, ".zss"), """
            [Statedef -4]
            if RoundState = 2 {
                AssertSpecial { flag: nobardisplay; }
                DisplayToClipboard { text: "%d"; params: DebugMode(lifebarhide); }
            }
            """);
        var match = (setup with { Player1 = fixture, Player2 = fixture }).Load(game).Start(783);
        Check(match, "0");
        match.SetDebugLifebarHidden(true);
        Check(match, "1");
        var saved = match.CaptureSnapshot();
        match.SetDebugLifebarHidden(false);
        Check(match, "0");
        Check(saved.Restore(), "1");
        Check(match, "0");
        Console.WriteLine("PASS DebugMode(LifeBarHide) observes the debug-specific flag on both actors and in a fork");

        static void Check(FightingMatch live, string expected)
        {
            var frame = live.Step(new(live.NextFrame, default, default));
            if (!frame.HideBars || frame.Player1.DebugClipboard is not [var first] ||
                frame.Player2.DebugClipboard is not [var second] || first != expected || second != expected)
                throw new InvalidOperationException($"Debug lifebar reads should both be {expected}, independently of NoBarDisplay.");
        }
    }

    internal static void CheckWireframeScriptFlag(string game, MatchSetup setup)
    {
        const string fixture = "chars/hit-confirm/debug-wireframe.def";
        string path = Path.Combine(game, fixture);
        File.WriteAllText(path, File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = debug-wireframe.zss"));
        File.WriteAllText(Path.ChangeExtension(path, ".zss"), """
            [Statedef -4]
            if RoundState = 2 {
                DisplayToClipboard { text: "%d:%d:%d"; params: DebugMode(WireframeDisplay),
                    (EnemyNear, DebugMode(WireframeDisplay)), DebugMode(DebugDisplay); }
            }
            """);
        var live = (setup with { Player1 = fixture, Player2 = fixture }).Load(game).Start(783);
        Check(live, "0:0:0");
        live.DebugWireframeDisplay = true;
        Check(live, "1:1:0");
        var branch = live.Fork();
        live.DebugWireframeDisplay = false;
        live.SetDebugDisplayVisible(true);
        Check(live, "0:0:1");
        Check(branch, "1:1:0");
        Console.WriteLine("PASS DebugMode(WireframeDisplay) on a 2D stage, both actors, redirects and an independent fork");

        static void Check(FightingMatch match, string expected)
        {
            var frame = match.Step(new(match.NextFrame, default, default));
            if (frame.Player1.DebugClipboard is not [var first] || frame.Player2.DebugClipboard is not [var second] ||
                first != expected || second != expected)
                throw new InvalidOperationException($"Expected independent wireframe/debug flags {expected} on both actors.");
        }
    }

    internal static void CheckCollisionDisplay(string game, MatchSetup setup)
    {
        const string fixture = "chars/hit-confirm/debug-collision.def";
        string path = Path.Combine(game, fixture);
        File.WriteAllText(path, File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = debug-collision.zss"));
        File.WriteAllText(Path.ChangeExtension(path, ".zss"), """
            [Statedef -4]
            if RoundState = 2 {
                if PlayerNo = 1 {
                    OverrideClsn { group: clsn1; index: 0; rect: -28, -20, -16, -12; }
                    TransformClsn { scale: 2, 3; angle: 30; }
                    HitBy { attr: S, NA; slot: 0; time: 2; }
                    NotHitBy { attr: SCA; slot: 1; stack: 1; time: 2; }
                } else {
                    NotHitBy { attr: SCA; slot: 0; time: 2; }
                    PlayerPush { value: 0; }
                }
                DisplayToClipboard { text: "%d:%d"; params: DebugMode(ClsnDisplay), (EnemyNear, DebugMode(ClsnDisplay)); }
            }
            """);
        var match = (setup with { Player1 = fixture, Player2 = fixture }).Load(game).Start(783);
        Check(match, "0:0");
        if (match.CaptureDebugCollisions().Count != 0) throw new Exception("Debug boxes visible by default.");
        match.DebugCollisionDisplay = true;
        Check(match, "1:1");
        var live = match.CaptureDebugCollisions();
        var inactive = live.Single(x => x.Kind == DebugCollisionKind.Inactive);
        if (inactive.Local != new Ikemen.Core.Animation.AirBox(-28, -20, -16, -12) ||
            inactive.Transform is not { ScaleX: 2, ScaleY: 3, AngleDegrees: 30 } ||
            live.Count(x => x.Kind == DebugCollisionKind.Size) != 1 ||
            live.Count(x => x.Kind == DebugCollisionKind.Origin) != 2 ||
            live.Count(x => x.Kind == DebugCollisionKind.Partial) != 1 ||
            live.Count(x => x.Kind == DebugCollisionKind.Invincible) != 1)
            throw new Exception($"Debug classification or transform mismatch: {string.Join(", ", live)}");
        var copy = match.Fork();
        match.DebugCollisionDisplay = false;
        Check(match, "0:0");
        Check(copy, "1:1");
        if (match.CaptureDebugCollisions().Count != 0 || !copy.CaptureDebugCollisions().SequenceEqual(live))
            throw new Exception("Display state or sampled debug geometry leaked between branches.");
        Console.WriteLine("PASS ClsnDisplay preserves local geometry, stacked filters, push disable and fork ownership");

        static void Check(FightingMatch live, string expected)
        {
            var frame = live.Step(new(live.NextFrame, default, default));
            if (frame.Player1.DebugClipboard is not [var first] || frame.Player2.DebugClipboard is not [var second] ||
                first != expected || second != expected)
                throw new InvalidOperationException($"Expected both actors and redirects to see {expected}.");
        }
    }

    internal static void CheckDebugRoundReset(string game, MatchSetup setup)
    {
        const string fixture = "chars/hit-confirm/debug-round-reset.def";
        string path = Path.Combine(game, fixture);
        File.WriteAllText(path, File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = debug-round-reset.zss"));
        // Deliberately no scripted restart: the local host must ask for its own round backup.
        File.WriteAllText(Path.ChangeExtension(path, ".zss"), """
            [Statedef -4]
            DisplayToClipboard { text: "%d:%d"; params: DebugMode(RoundReset), (EnemyNear, DebugMode(RoundReset)); }
            """);
        var plain = (setup with { Player1 = fixture, Player2 = fixture }).Load(game);
        var local = plain.WithDebugRoundReset();
        var live = local.Start(783);
        if (plain.Start(783).RequestDebugRoundReset())
            throw new Exception("Enabling debug resets mutated the shared definition.");
        var synchronized = local.Start(783);
        synchronized.UseSynchronizedMatchInput();
        if (synchronized.RequestDebugRoundReset()) throw new Exception("Debug reset reached synchronized input.");
        var replay = local.Start(783);
        replay.UseSynchronizedMatchInput(rollback: true);
        if (replay.RequestDebugRoundReset()) throw new Exception("Debug reset reached rollback.");
        live.SetDebugLife(31);
        Check(live, false);
        var untouched = live.Fork();
        if (!live.RequestDebugRoundReset() || !live.RequestDebugRoundReset())
            throw new Exception("Local reset not available.");
        var pending = live.Fork();
        foreach (var attempt in new[] { live, pending })
        {
            int requestedAt = attempt.GameTime;
            var last = Check(attempt, true);
            var next = Check(attempt, false);
            if (last.Player1.Life != 31 || next.Player1.Life <= 31 || next.ScriptGameTime != requestedAt + 1 ||
                next.RoundState == 2)
                throw new Exception("F4 failed to restore the origin after (not before) the requesting actor pass.");
        }
        if (Check(untouched, false).Player1.Life != 31) throw new Exception("F4 leaked across a fork.");
        Console.WriteLine("PASS Debug F4 works without MatchRestart, clears after one tick and stays local to the attempt");

        static CombatFrame Check(FightingMatch match, bool reset)
        {
            string wanted = reset ? "1:1" : "0:0";
            var frame = match.Step(new(match.NextFrame, default, default));
            if (frame.RoundRestarted != reset || frame.Player1.DebugClipboard is not [var first] ||
                frame.Player2.DebugClipboard is not [var second] || first != wanted || second != wanted)
                throw new Exception($"Expected both roots to see RoundReset {wanted} at {frame.ScriptGameTime}.");
            return frame;
        }
    }

    internal static void CheckLifeSlots(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/debug-slots.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = debug-slots.zss"));
        File.WriteAllText(Path.ChangeExtension(Path.Combine(game, probe), ".zss"), """
            [StateDef -4]
            if !IsHelper && RoundState = 2 {
                ModifyPlayer { teamside: 3 - PlayerNo; }
                DisplayToClipboard { text: "%d"; params: TeamSide; }
            }
            """);
        const string stage = "stages/debug-slots.def";
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("[Info]", $"[Info]\nattachedchar = {fighter}"));
        var match = new MatchSetup(probe, probe, stage, "reference/fight.def", "reference/config.ini")
        {
            Player1SimulPartners = [new(probe, 2)]
        }.Load(game).Start(783);
        var first = match.Step(new(0, default, default));
        if (first.Player1.DebugClipboard is not ["2"] || first.Player2.DebugClipboard is not ["1"] ||
            first.Partners is not [{ Slot: 3, DebugClipboard: ["0"] }] || first.FindPlayer(9) is not { Life: > 1 })
            throw new Exception("Debug selection requires swapped leaders, a neutral third slot and an attached stage actor.");

        var snapshot = match.CaptureSnapshot();
        Check(0, 2); // F1
        Check(0, 1); // Ctrl+F1
        Check(1, 1); // Ctrl+F2
        Check(1, 2); // Shift+F2
        Check(1, null); // F2
        Console.WriteLine("PASS F1/F2 follow fixed player slots after a side swap and neutralization");

        void Check(int amount, int? side)
        {
            var branch = snapshot.Restore();
            branch.SetDebugLife(amount, side);
            var next = branch.Step(new(branch.NextFrame, default, default));
            if (next.Player1.Life != (side == 2 ? first.Player1.Life : amount) ||
                next.Player2.Life != (side == 1 ? first.Player2.Life : amount) ||
                next.FindPlayer(3)?.Life != (side == 2 ? first.FindPlayer(3)!.Life : amount) ||
                next.FindPlayer(9)?.Life != first.FindPlayer(9)!.Life)
                throw new Exception($"Debug life {amount} for slot side {side} followed the wrong player.");
        }
    }

    internal static void Run(MatchDefinition definition)
    {
        var match = definition.Start(783);
        var neutral = match.Step(new(match.NextFrame, default, default));
        match.SetDebugLife(1, side: 2);
        var exhausted = match.Step(new(match.NextFrame, default, default));
        if (exhausted.Player1.Life != neutral.Player1.Life || exhausted.Player2.Life != 1 ||
            !exhausted.Player2.Recovery.Alive || exhausted.Round.Finish != RoundFinish.Pending)
            throw new Exception("F2 must leave just the selected side at one life without awarding a KO.");

        match.FillDebugMeters();
        var charged = match.Step(new(match.NextFrame, default, default));
        if (charged.Player1.Hit.Power != charged.Player1.PowerMeter.Maximum ||
            charged.Player2.Hit.Power != charged.Player2.PowerMeter.Maximum || charged.Player2.Life != 1)
            throw new Exception("F3 must fill the leading meters while leaving life unchanged.");

        match.RefillDebugMatch();
        var refilled = match.Step(new(match.NextFrame, default, default));
        if (refilled.Player2.Life != neutral.Player2.Life || refilled.Time != neutral.Time)
            throw new Exception("Space must restore the living fighters and restart the current countdown.");

        match.ExpireDebugTimer();
        var timeout = match.Step(new(match.NextFrame, default, default));
        if (timeout.Round.Finish != RoundFinish.TimeDraw || timeout.Time != 0)
            throw new Exception("F5 must enter the ordinary time-over decision.");

        var knockout = definition.Start(783);
        knockout.SetDebugLife(0, side: 1);
        var frame = knockout.Step(new(knockout.NextFrame, default, default));
        if (frame.Player1.Life != 0 || frame.Player2.Life != neutral.Player2.Life)
            throw new Exception("Ctrl+F1 must affect the first side only.");
        Console.WriteLine("PASS desktop debug effects use the ordinary match life, power and round state");
    }

    internal static void CheckMaximumPower(string game, string fighter)
    {
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string content = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = debug-power.zss");
        File.WriteAllText(Path.Combine(folder, "debug-power.def"), content);
        File.WriteAllText(Path.Combine(folder, "debug-power.zss"), """
            [Statedef -2]
            if RoundState = 2 {
                PowerSet { value: 123 }
                PowerAdd { value: -50 }
            }
            """);
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("reference/match.lua", startup => startup);
        var startup = modes.Open(game, ["-config", "reference/config.ini", "-s", "stages/robot-duel.def",
            "-p1", "hit-confirm/debug-power.def", "-p2", "hit-confirm/debug-power.def", "-p1.power", "420",
            "-p2.power", "220", "-maxpowermode"], persist: false);
        var matchDefinition = QuickVersusMatch.Load(startup).Definition;
        var opening = matchDefinition.StartLive(783).StepIntro();
        if (opening.Player1.Hit.Power != 3000 || opening.Player2.Hit.Power != 3000)
            throw new Exception("Maximum power must take precedence over the two launch meter overrides.");

        var match = matchDefinition.Start(783);
        var max = match.Step(new(match.NextFrame, default, default));
        if (max.Player1.Hit.Power != 3000 || max.Player2.Hit.Power != 3000)
            throw new Exception("The maximum-power mode must keep script writes full.");
        var snapshot = match.CaptureSnapshot();
        match.SetDebugMaximumPower(false);
        var ordinary = match.Step(new(match.NextFrame, default, default));
        var restored = snapshot.Restore();
        if (ordinary.Player1.Hit.Power != 73 || restored.Step(new(restored.NextFrame, default, default)).Player1.Hit.Power != 3000)
            throw new Exception("Switching off maximum power must restore script control without changing the checkpoint.");
        match.SetDebugMaximumPower(true);
        if (match.Step(new(match.NextFrame, default, default)).Player1.Hit.Power != 3000)
            throw new Exception("Switching on maximum power must refill the current match.");

        var nextMatch = matchDefinition.WithMaximumPower(false).StartLive(783).StepIntro();
        if (nextMatch.Player1.Hit.Power != 420 || nextMatch.Player2.Hit.Power != 220)
            throw new Exception("The next match must respect a desktop override disabling maximum power.");

        string replayPath = Path.Combine(game, "maximum-power-replay.json");
        DiagnosticReplay.Write(replayPath, matchDefinition, 783, [new(0, InputBits.None, InputBits.None)]);
        var replay = DiagnosticReplay.Read(replayPath).LoadDefinition(game).Start(783);
        if (replay.Step(new(0, default, default)).Player1.Hit.Power != 3000)
            throw new Exception("Diagnostic replay must restore the match's maximum-power setting.");
        Console.WriteLine("PASS maximum power overrides launch meters, applies to script writes and survives snapshots and diagnostic replay");
    }
}
