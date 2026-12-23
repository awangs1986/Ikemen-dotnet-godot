using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SimulChecks
{
    internal static void Run(string game, string fighter)
    {
        const string stage = "stages/simul-check.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = -90
            p2startx = 90
            p3startx = -14
            p4startx = 14
            """);
        var setup = new MatchSetup(fighter, fighter, stage, "reference/fight.def", "reference/config.ini", 90)
        {
            MatchWins = 1,
            Player1SimulPartners = [new(fighter, 1)],
            Player2SimulPartners = [new(fighter, 2)],
        };
        var match = setup.Load(game).Start(783);
        bool partnerHit = false;
        for (int frameNumber = 0; !match.Complete && frameNumber < 300; frameNumber++)
        {
            var input = new TwoPlayerInputFrame(frameNumber, InputBits.None, InputBits.None);
            PlayerSlotInput[] partners = [new(3, frameNumber % 2 == 0 ? InputBits.A : InputBits.None)];
            var frame = match.Step(input, partners);
            if (frame.Partners is not [var left, var right] || left.Slot != 3 || right.Slot != 4)
                throw new Exception("Both Simul partners must be present in their original slots.");
            if (frameNumber == 0 &&
                (frame.Player1.Team is not { CharacterId: 56, MemberIndex: 0 } ||
                 left.Team is not { CharacterId: 57, MemberIndex: 1 } ||
                 frame.Player2.Team is not { CharacterId: 58, MemberIndex: 0 } ||
                 right.Team is not { CharacterId: 59, MemberIndex: 1 }))
                throw new Exception("Ikemen assigns IDs to all odd slots before the even slots.");
            partnerHit |= frame.Contacts.Any(contact => contact.Attacker == 3 && contact.Target == 4);
        }
        if (!partnerHit || !match.Complete || match.WinnerTeam != 1)
            throw new Exception("Independent input in slot 3 must land a real hit and settle in favor of its team.");
        if (match.WinCounts != new MatchWinCounts(1, 0))
            throw new Exception("A decisive Simul win must count once for the winning team.");
        var winners = match.VictoryFighters(1, 2, includeKnockedOut: false);
        var losers = match.VictoryFighters(2, 2, includeKnockedOut: true);
        if (winners is not [{ MemberIndex: 1, Active: true }, { MemberIndex: 0, Active: true }] ||
            losers is not [{ MemberIndex: 0, Active: true }, { MemberIndex: 1, Active: true }])
            throw new Exception("The last hitter must lead the winning team, followed by other loaded fighters.");
        Console.WriteLine("PASS Simul partners act on per-slot input and settle a live team fight");
        CheckVictoryPresentation(game, match);
        CheckPartnerDialogue(game, setup);
        CheckPartnerReversal(game, setup);
        CheckPartnerHitPriority(game, setup);
        CheckCornerPushWithTwoHitTargets(game, setup);
        CheckRecoveredTarget(game, setup);
        CheckTrainingPartner(game, setup);
        CheckFirstAttack(game, setup);
        CheckLastOpponentFacing(game, setup);
    }

    private static void CheckLastOpponentFacing(string game, MatchSetup setup)
    {
        const string stage = "stages/simul-last-opponent.def";
        const string fighter = "chars/hit-confirm/simul-last-opponent.def";
        string directory = Path.Combine(game, Path.GetDirectoryName(fighter)!);
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = 0
            p1facing = -1
            p2startx = 120
            p3startx = -120
            p4startx = -42
            """);
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst9 = simul-last-opponent.cns"));
        File.WriteAllText(Path.Combine(directory, "simul-last-opponent.cns"), """
            [Statedef -2]
            [State -2, count playable ticks]
            type = VarAdd
            trigger1 = RoundState = 2
            v = 59
            value = 1

            [State -2, finish each opponent on a different frame]
            type = ChangeState
            triggerall = RoundState = 2 && StateNo = 0
            trigger1 = PlayerNo = 2 && Var(59) >= 4
            trigger2 = PlayerNo = 4 && Var(59) >= 7
            value = 5150
            """);
        var match = (setup with { Player1 = fighter, Player2 = fighter, Stage = stage,
            Player1SimulPartners = [new(fighter, 1)], Player2SimulPartners = [new(fighter, 2)] }).Load(game).Start(783);
        bool facedLastOpponent = false;
        for (int tick = 0; tick < 24; tick++)
        {
            var frame = match.Step(new(tick, InputBits.None, InputBits.None));
            var lastOpponent = frame.Partners![1];
            if (frame.Player2.State != 5150) continue;
            if (lastOpponent.State != 5150)
            {
                facedLastOpponent |= frame.Player1.Facing == -1;
                continue;
            }
            if (!facedLastOpponent || frame.Player1.Facing != -1)
                throw new Exception($"The lead fighter must face slot 4 before the fallback. Tick {tick}, prior {facedLastOpponent}, direction {frame.Player1.Facing}, X {frame.Player1.Position.X} and {lastOpponent.Position.X}.");
            var fork = match.Fork();
            var neutral = new TwoPlayerInputFrame(tick + 1, InputBits.None, InputBits.None);
            if (match.Step(neutral).Player1.Facing != -1 || fork.Step(neutral).Player1.Facing != -1)
                throw new Exception("Auto-turn must keep facing the last eligible opponent after both opponents reach state 5150.");
            Console.WriteLine("PASS Simul auto-turn retains the last eligible opponent across a knockout and snapshot");
            return;
        }
        throw new Exception("The Simul facing fixture did not step both opponents into state 5150.");
    }

    private static void CheckFirstAttack(string game, MatchSetup setup)
    {
        const string fighter = "chars/hit-confirm/simul-first-attack.def";
        string folder = Path.Combine(game, Path.GetDirectoryName(fighter)!);
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("stcommon = common.cns", "stcommon = simul-first-attack.cns"));
        File.WriteAllText(Path.Combine(folder, "simul-first-attack.cns"), File.ReadAllText(Path.Combine(folder, "common.cns")) + """


            [Statedef -2]
            [State -2, assert the first attack claimant]
            type = ScoreAdd
            trigger1 = FirstAttack
            value = 1500
            ignorehitpause = 1
            """);
        var match = (setup with { Player1 = fighter, Player2 = fighter,
            Player1SimulPartners = [new(fighter, 1)], Player2SimulPartners = [new(fighter, 2)] }).Load(game).Start(783);
        HitContact? firstContact = null;
        for (int tick = 0; !match.Complete && tick < 180; tick++)
        {
            PlayerSlotInput[] partners = [new(3, tick % 2 == 0 ? InputBits.A : InputBits.None)];
            var frame = match.Step(new(tick, InputBits.None, InputBits.None), partners);
            if (firstContact is null && frame.Contacts.Count > 0) firstContact = frame.Contacts[0];
            if (frame.Player1.ScoreTotal == 0) continue;
            if (firstContact is not { Attacker: 3, Target: 4 } || frame.Player1.ScoreTotal != 1500)
                throw new Exception($"Only the Simul partner who landed the first attack should award 1500 points, got {frame.Player1.ScoreTotal}.");
            // The synthetic controller awards again so the next frame exposes the saved owner.
            // The original scoring script uses its own one-shot flag.
            var restored = match.Fork();
            var following = new TwoPlayerInputFrame(tick + 1, InputBits.None, InputBits.None);
            var uninterrupted = match.Step(following);
            var replayed = restored.Step(following);
            if (uninterrupted.Player1.ScoreTotal != 3000 || replayed.Player1.ScoreTotal != uninterrupted.Player1.ScoreTotal)
                throw new Exception("The first attack claimant must survive snapshot restoration without crediting another fighter.");
            Console.WriteLine("PASS the first attack trigger is owned by the Simul fighter that hit first, including after restoring a checkpoint");
            return;
        }
        throw new Exception("The Simul partner did not land and score the first attack.");
    }

    private static void CheckPartnerHitPriority(string game, MatchSetup setup)
    {
        const string stage = "stages/simul-hit-priority.def";
        const string fighter = "chars/hit-confirm/simul-hit-priority.def";
        string folder = Path.Combine(game, Path.GetDirectoryName(fighter)!);
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = -100
            p2startx = 16
            p3startx = -18
            p4startx = 42
            """);
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = simul-hit-priority.cns")
            .Replace("anim = robot.air", "anim = simul-hit-priority.air"));
        File.WriteAllText(Path.Combine(folder, "simul-hit-priority.cns"), """
            [Statedef -3]
            [State -3, start the two attacks]
            type = ChangeState
            triggerall = StateNo = 0 && RoundState = 2
            trigger1 = PlayerNo = 3 || PlayerNo = 4
            value = 1800

            [Statedef 1800]
            type = S
            movetype = A
            physics = N
            anim = 1800
            ctrl = 0

            [State 1800, the weaker move also reaches the other opponent]
            type = HitDef
            trigger1 = Time = 1 && PlayerNo = 3
            attr = S, NA
            priority = 3
            damage = 17, 0
            pausetime = 0, 0
            sparkno = -1
            hitsound = -1

            [State 1800, higher priority]
            type = HitDef
            trigger1 = Time = 1 && PlayerNo = 4
            attr = S, SA
            priority = 5
            damage = 25, 0
            pausetime = 7, 8
            sparkno = -1
            hitsound = -1
            """);
        File.WriteAllText(Path.Combine(folder, "simul-hit-priority.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + """


            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 8,-24,72,0
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        var match = (setup with { Player1 = fighter, Player2 = fighter,
            Stage = stage, Player1SimulPartners = [new(fighter, 1)], Player2SimulPartners = [new(fighter, 2)] })
            .Load(game).Start(783);
        match.Step(new(0, InputBits.None, InputBits.None));
        var clash = match.Step(new(1, InputBits.None, InputBits.None));
        // Pinned Go's four-fighter replay resolves the high-priority palm first and still lets the jab hit the other defender.
        if (clash.Contacts is not [{ Attacker: 4, Target: 3 }, { Attacker: 3, Target: 2 }] ||
            clash.Partners is not [{ State: 5000 }, { State: 1800, HitPauseTime: > 0 }])
            throw new Exception("The weaker Simul strike must lose against slot 4 and still hit slot 2: " +
                string.Join(", ", clash.Contacts.Select(hit => $"{hit.Attacker}->{hit.Target}")));
        var next = match.Step(new(2, InputBits.None, InputBits.None));
        if (next.Contacts.Count != 0 || next.Player2.Life != next.Player2.MaximumLife - 17 ||
            next.Partners is not [var struck, var strong] || struck.Life != struck.MaximumLife - 25 || strong.Life != strong.MaximumLife)
            throw new Exception("The Simul trade must apply damage once, only to the two defenders it reached.");
        Console.WriteLine("PASS a Simul counter keeps its priority throughout the same collision tick");
    }

    private static void CheckCornerPushWithTwoHitTargets(string game, MatchSetup setup)
    {
        const string stage = "stages/simul-cornerpush.def";
        const string fighter = "chars/hit-confirm/simul-cornerpush.def";
        string folder = Path.Combine(game, Path.GetDirectoryName(fighter)!);
        File.WriteAllText(Path.Combine(game, stage), """
            [Camera]
            boundleft = 0
            boundright = 0
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = 50
            p1facing = -1
            p2startx = 0
            p2facing = 1
            p3startx = 160
            p3facing = -1
            leftbound = -160
            rightbound = 160
            [Bound]
            screenleft = 0
            screenright = 0
            """);
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = simul-cornerpush.cns")
            .Replace("anim = robot.air", "anim = simul-cornerpush.air"));
        const string sweep = """
            [Statedef -3]
            [State -3, inspect stored corner push]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%.3f %.3f %.3f %d %d"
            params = MoveHitVar(cornerpush.veloff), MoveHitVar(sparkx), MoveHitVar(sparky), MoveHitVar(power), Power
            ignorehitpause = 1

            [State -3, start the sweep]
            type = ChangeState
            trigger1 = PlayerNo = 2 && StateNo = 0 && RoundState = 2
            value = 1800

            [Statedef 1800]
            type = S
            movetype = A
            physics = N
            anim = 1800
            ctrl = 0

            [State 1800, hit both opponents]
            type = HitDef
            trigger1 = Time = 1
            attr = S, NA
            hitflag = MAF
            damage = 10, 0
            getpower = 17, 5
            givepower = 3, 2
            pausetime = 0, 0
            ground.velocity = -24, 0
            ground.hittime = 12
            ground.slidetime = 12
            ground.cornerpush.veloff = -6
            sparkno = -1
            sparkxy = 13, -7
            hitsound = -1
            """;
        string stateFile = Path.Combine(folder, "simul-cornerpush.cns");
        File.WriteAllText(stateFile, sweep);
        File.WriteAllText(Path.Combine(folder, "simul-cornerpush.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + """


            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 15,-24,170,-1
            0,0,0,0,-1
            """);
        var fixture = setup with { Player1 = fighter, Player2 = fighter, Stage = stage,
            Player1SimulPartners = [new(fighter, 1)], Player2SimulPartners = null };
        var match = fixture.Load(game).Start(783);
        match.Step(new(0, InputBits.None, InputBits.None));
        var contact = match.Step(new(1, InputBits.None, InputBits.None));
        int meterBeforeDeposit = contact.Player2.PowerMeter.Points;
        if (!contact.Contacts.Select(hit => (hit.Attacker, hit.Target)).ToHashSet().SetEquals([(2, 1), (2, 3)]))
            throw new Exception("The sweep must hit the nearby leader and the cornered partner on the same frame.");

        if (contact.Explods.Count != 0 || contact.Player2.DebugClipboard is not [var early] || early != $"0.000 0.000 0.000 0 {meterBeforeDeposit}")
            throw new Exception("The script must see zero before hit collision updates corner push.");
        var restored = match.CaptureSnapshot().Restore();

        // Use a six-unit push to exercise the same case as the Windows Arcade Co-op trace:
        // the cornered partner is hit alongside a closer opponent.
        CombatFrame frame = match.Step(new(2, InputBits.None, InputBits.None));
        if (frame.Player2.Position.X != -6)
            throw new Exception($"The cornered Simul partner must push the attacker back to -6, got {frame.Player2.Position.X}.");
        var replay = restored.Step(new(2, InputBits.None, InputBits.None));
        // Go records the last contact on the owner, even for sparkno = -1. Its X is relative
        // to the attacker's facing and the target's edge, not an absolute render position.
        if (contact.Partners is not [var lastTarget]) throw new Exception("Missing the last target.");
        var attacker = contact.Player2;
        if (attacker.Facing != 1 || lastTarget.Facing != -1)
            throw new Exception("The spark fixture must cover opposite facings.");
        float signedSparkX = lastTarget.Position.X - attacker.Position.X - lastTarget.SizeBox.Right - 13;
        string expected = FormattableString.Invariant($"-6.000 {signedSparkX:F3} -7.000 34 {meterBeforeDeposit}");
        if (frame.Player2.DebugClipboard is not [var liveRow] || liveRow != expected ||
            replay.Player2.DebugClipboard is not [var restoredRow] || restoredRow != expected ||
            frame.Player2.Position != replay.Player2.Position)
            throw new Exception("MoveHitVar must expose the signed push before friction and restore it with the snapshot: " +
                string.Join(",", frame.Player2.DebugClipboard ?? []) + "; expected " + expected);
        Console.WriteLine("PASS a hit on two Simul opponents applies corner push from the cornered partner");
        Console.WriteLine("PASS MoveHitVar reads signed pending corner push from live combat and rollback snapshot");
        Console.WriteLine("PASS MoveHitVar keeps the last strike spark offsets without spawning a visible spark");
        var afterDeposit = match.Step(new(3, InputBits.None, InputBits.None));
        var afterRestore = restored.Step(new(3, InputBits.None, InputBits.None));
        if (frame.Player2.PowerMeter.Points != meterBeforeDeposit + 34 ||
            frame.Player1.DebugClipboard is not [var victim] || victim.Split(' ')[3] != "0" ||
            afterDeposit.Player2.DebugClipboard is not [var later] ||
            afterRestore.Player2.DebugClipboard is not [var replayLater] || later != replayLater ||
            !later.EndsWith($" 0 {meterBeforeDeposit + 34}", StringComparison.Ordinal) ||
            afterDeposit.Player2.PowerMeter.Points != meterBeforeDeposit + 34 ||
            afterRestore.Player2.PowerMeter.Points != meterBeforeDeposit + 34)
            throw new Exception("MoveHitVar(power) must report only the earned pending sum, clear on deposit, and not deposit again.");
        Console.WriteLine("PASS MoveHitVar queues both earned hit amounts before meter deposit and clears once across rollback");

        File.WriteAllText(stateFile, sweep.Replace("attr = S, NA", "attr = S, NT"));
        var throwMatch = fixture.Load(game).Start(783);
        throwMatch.Step(new(0, InputBits.None, InputBits.None));
        var throwFrame = throwMatch.Step(new(1, InputBits.None, InputBits.None));
        if (throwFrame.Contacts is not [{ Attacker: 2, Target: 1 }])
            throw new Exception("A default one-hit throw must stop at the first opponent, got " +
                string.Join(", ", throwFrame.Contacts.Select(hit => $"{hit.Attacker}->{hit.Target}")));
        Console.WriteLine("PASS a default one-hit throw stops at the first opponent during the same collision tick");

        const string overrideController = """
            [State -3, install the last target's hit override]
            type = HitOverride
            trigger1 = PlayerNo = 3
            attr = S, NA
            time = -1
            stateno = 5000

            """;
        foreach (var (miss, expectedContacts, expectedFlag) in new[]
        {
            (false, 2, 1),
            (true, 1, 0)
        })
        {
            var source = sweep.Replace("[State -3, inspect stored corner push]", overrideController + "\n[State -3, inspect stored corner push]")
                .Replace("text = \"%.3f %.3f %.3f %d %d\"", "text = \"%d\"")
                .Replace("params = MoveHitVar(cornerpush.veloff), MoveHitVar(sparkx), MoveHitVar(sparky), MoveHitVar(power), Power",
                    "params = MoveHitVar(overridden)");
            if (miss)
                source = source.Replace("damage = 10, 0", "damage = 10, 0\nmissonoverride = 1");
            File.WriteAllText(stateFile, source);
            var overrideMatch = fixture.Load(game).Start(783);
            var initial = overrideMatch.Step(new(0, InputBits.None, InputBits.None));
            var collision = overrideMatch.Step(new(1, InputBits.None, InputBits.None));
            var fork = overrideMatch.CaptureSnapshot().Restore();
            var nextTick = overrideMatch.Step(new(2, InputBits.None, InputBits.None));
            var restoredTick = fork.Step(new(2, InputBits.None, InputBits.None));
            if (initial.Player2.DebugClipboard is not ["0"] || collision.Contacts.Count != expectedContacts ||
                (collision.Contacts.Any(x => x.Attacker == 2 && x.Target == 3) == miss) ||
                nextTick.Player2.DebugClipboard is not [var row] || row != expectedFlag.ToString() ||
                restoredTick.Player2.DebugClipboard is not [var other] || row != other ||
                nextTick.Player1.DebugClipboard is not ["0"])
                throw new Exception($"MoveHitVar(overridden) fixture failed, miss={miss}: contacts {collision.Contacts.Count}; " +
                    string.Join(",", nextTick.Player2.DebugClipboard ?? []));
        }
        Console.WriteLine("PASS MoveHitVar records the attacker's accepted HitOverride and stays false on MissOnOverride");
    }

    private static void CheckRecoveredTarget(string game, MatchSetup setup)
    {
        const string stage = "stages/simul-target-recovery.def";
        const string fighter = "chars/hit-confirm/simul-target-recovery.def";
        string folder = Path.Combine(game, Path.GetDirectoryName(fighter)!);
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = -100
            p2startx = 16
            p3startx = -18
            p4startx = 42
            """);
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = simul-target-recovery.cns")
            .Replace("anim = robot.air", "anim = simul-target-recovery.air"));
        File.WriteAllText(Path.Combine(folder, "simul-target-recovery.cns"), """
            [Statedef -3]
            [State -3, the lead recovers from the sweep early]
            type = SelfState
            trigger1 = PlayerNo = 2 && MoveType = H && Time >= 1
            value = 0

            [State -3, combo against the opponent who is still in hitstun]
            type = ChangeState
            triggerall = PlayerNo = 3 && StateNo = 1800 && NumTarget = 1
            trigger1 = target, PlayerNo = 4
            trigger1 = target, GetHitVar(hittime) > 0
            value = 1810

            [State -3, the partner sweeps both opponents]
            type = ChangeState
            trigger1 = PlayerNo = 3 && StateNo = 0 && RoundState = 2
            value = 1800

            [Statedef 1800]
            type = S
            movetype = A
            physics = N
            anim = 1800
            ctrl = 0

            [State 1800, hit both opponents]
            type = HitDef
            trigger1 = Time = 1
            attr = S, NA
            damage = 10, 0
            pausetime = 0, 0
            ground.velocity = 0, 0
            ground.hittime = 25
            ground.slidetime = 25
            sparkno = -1
            hitsound = -1

            [Statedef 1810]
            type = S
            movetype = A
            physics = N
            anim = 0
            """);
        File.WriteAllText(Path.Combine(folder, "simul-target-recovery.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + """


            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 8,-24,90,0
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        var match = (setup with { Player1 = fighter, Player2 = fighter, Stage = stage,
            Player1SimulPartners = [new(fighter, 1)], Player2SimulPartners = [new(fighter, 2)] }).Load(game).Start(783);
        match.Step(new(0, InputBits.None, InputBits.None));
        var strike = match.Step(new(1, InputBits.None, InputBits.None));
        if (strike.FindPlayer(3)?.TargetIds is not [58, 59])
            throw new Exception("The Simul partner must acquire the lead and reserve in that order.");
        for (int tick = 2; tick < 12; tick++)
        {
            var frame = match.Step(new(tick, InputBits.None, InputBits.None));
            if (frame.FindPlayer(3) is not { State: 1810, TargetIds: [59] }) continue;
            Console.WriteLine("PASS Simul target redirects past the opponent who recovered before its partner");
            return;
        }
        throw new Exception("The recovered lead occupied the first target when the Simul partner tried to combo.");
    }

    private static void CheckTrainingPartner(string game, MatchSetup setup)
    {
        const string config = "reference/simul-training.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, setup.Config!))
            .Replace("[Options]", "[Options]\nTeam.PowerShare = 0"));
        var training = (setup with { Config = config, Player2SimulPartners = null,
            Player1SimulPartners = [new(setup.Player1, 2, AiLevel: 5)] }).Load(game).StartTraining(783);
        var frame = training.StepIntro();
        if (frame.Time != -1 || frame.Partners is not [{ Slot: 3, AiLevel: 5 } partner] ||
            partner.PowerMeter.Points <= 0 || partner.PowerMeter.Points != partner.PowerMeter.Maximum)
            throw new Exception("The Simul Training partner must keep its AI and start with independently full power.");
        if (frame.Round.WinIcons is not { Player1.RequiredWins: 0, Player2.RequiredWins: 0 })
            throw new Exception("Training must not draw empty win icons against Single or Simul teams.");
        Console.WriteLine("PASS Training applies full starting power to the active Simul partner without sharing");
    }

    private static void CheckVictoryPresentation(string game, FightingMatch match)
    {
        string theme = Path.Combine(game, "victory-check.def");
        File.WriteAllText(theme, """
            [Victory Screen]
            p1.num = 0
            p2.num = 0
            p1.state = -1
            p2.state = -1
            p4.state = 99999

            [Music]
            victory.bgm = absent-victory.mp3
            """);
        File.WriteAllText(Path.Combine(game, "victory-check.ini"), "[Config]\nSystem=native\nMotif=victory-check.def\n");
        var modes = new DesktopGameModes<DesktopStartupPlan>();
        modes.Register("native", plan => plan);
        var startup = modes.Open(game, ["-config", "victory-check.ini"], persist: false);
        var layout = ScreenpackVictory.Load(startup);

        long nextCombatFrame = match.NextFrame;
        PlayerSlotInput[] partners = [new(3, InputBits.Left)];
        var handoff = match.StepSettlement(new(-1, InputBits.None, InputBits.None), partners);
        match.PresentVictoryStates(layout);
        var frame = match.StepPostMatch(characterSounds: false);
        if (layout.FirstSide.Count != 0 || layout.SecondSide.Count != 0 ||
            handoff.PartnerInputs is not [{ Buttons: InputBits.Left }, _] ||
            frame.Partners is not [{ Invisible: true } disabled, { Invisible: false }] ||
            disabled.StateTime != handoff.Partners![0].StateTime ||
            frame.Player1.Invisible || frame.Player2.Invisible || match.NextFrame != nextCombatFrame)
            throw new Exception("Victory poses must follow loaded slots even with no portraits, and preserve the numbered tape.");

        match.PresentVictoryStates(layout with { FirstSideStates = [[-1], [99999, 0]] });
        frame = match.StepPostMatch(characterSounds: false);
        if (frame.Partners is not [{ State: 0, Invisible: false }, _])
            throw new Exception("An available fallback victory state must re-enable a disabled player.");

        int expected = (int)((long)match.RngState * 16807 % int.MaxValue);
        if (match.SelectVictoryMusic(BackgroundMusic.ForMotif(startup)) is not { FileName: "absent-victory.mp3", Path: null } ||
            match.RngState != expected)
            throw new Exception("One missing motif music candidate still consumes the original random draw.");
        Console.WriteLine("PASS victory uses independent team slots, absolute handoff input and the original music draw");
    }

    private static void CheckPartnerReversal(string game, MatchSetup setup)
    {
        const string stage = "stages/simul-reversal.def";
        string folder = Path.Combine(game, Path.GetDirectoryName(setup.Player1)!);
        const string def = "chars/hit-confirm/simul-reversal.def";
        string script = Path.Combine(folder, "simul-reversal.cns");
        string air = Path.Combine(folder, "simul-reversal.air");
        File.WriteAllText(Path.Combine(game, def), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = simul-reversal.cns")
            .Replace("anim = robot.air", "anim = simul-reversal.air"));
        string animationBase = File.ReadAllText(Path.Combine(folder, "robot.air"));
        foreach (var (name, attributes, boxes, reverses, sameTickTrade, overrideAttr, missesOverride, overridden) in new[]
        {
            ("matches", "SA, AA", "12,-20,32,-5", true, false, "", false, false),
            ("wrong posture", "C, AA", "12,-20,32,-5", false, false, "", false, false),
            ("attack boxes miss", "SA, AA", "40,-20,50,-5", false, false, "", false, false),
            ("same-tick trade", "SA, AA", "12,-20,32,-5", true, true, "", false, false),
            ("override matches", "SA, AA", "12,-20,32,-5", true, false, "S, NA", false, true),
            ("override does not match", "SA, AA", "12,-20,32,-5", true, false, "S, SP", false, false),
            ("miss on override", "SA, AA", "12,-20,32,-5", false, false, "S, NA", true, false),
        })
        {
            File.WriteAllText(Path.Combine(game, stage), $"""
                [StageInfo]
                localcoord = 320,240
                [PlayerInfo]
                p1startx = {(sameTickTrade ? -14 : -90)}
                p2startx = 14
                p3startx = -14
                """);
            string attackers = sameTickTrade ? "(PlayerNo = 1 || PlayerNo = 2)" : "PlayerNo = 2";
            string overrideController = overrideAttr.Length == 0 ? "" : $"""
                [State -3, receiver's override]
                type = HitOverride
                trigger1 = PlayerNo = 2
                attr = {overrideAttr}
                time = -1
                stateno = 1803
                """;
            File.WriteAllText(script, $"""
                [Statedef -3]
                {overrideController}
                [State -3, start the light attack]
                type = ChangeState
                trigger1 = {attackers} && StateNo = 0 && RoundState = 2
                value = 1800

                [State -3, arm the partner's reversal]
                type = ChangeState
                trigger1 = PlayerNo = 3 && StateNo = 0 && RoundState = 2
                value = 1801

                [State -3, read last contact]
                type = DisplayToClipboard
                trigger1 = 1
                text = "%d %d %d %.0f %d %d"
                params = ID, MoveHitVar(playerid), MoveHitVar(playerno), MoveHitVar(sparky), MoveHitVar(power), MoveHitVar(overridden)
                ignorehitpause = 1

                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                anim = 1800
                ctrl = 0
                [State 1800, strike]
                type = HitDef
                trigger1 = Time = 1
                attr = S, NA
                hitflag = MAF
                damage = 31, 0
                getpower = 11, 4
                pausetime = 7, 8
                sparkno = -1
                sparkxy = 3, 7
                hitsound = -1

                [Statedef 1801]
                type = S
                movetype = I
                physics = N
                anim = 1801
                ctrl = 0
                [State 1801, counter]
                type = ReversalDef
                trigger1 = Time = 0
                attr = S, NA
                reversal.attr = {attributes}
                missonoverride = {(missesOverride ? 1 : 0)}
                pausetime = 0, 0
                p1stateno = 1802
                getpower = 37, 12
                sparkno = -1
                sparkxy = 11, 13
                hitsound = S0,0
                hitsound.channel = 7

                [Statedef 1803]
                type = S
                movetype = I
                physics = N
                anim = 0
                ctrl = 0

                [Statedef 1802]
                type = S
                movetype = I
                physics = N
                anim = 0
                ctrl = 0
                """);
            File.WriteAllText(air, animationBase + $"""


                [Begin Action 1800]
                Clsn1Default: 1
                Clsn1[0] = 12,-20,32,-5
                Clsn2Default: 1
                Clsn2[0] = -10,-22,10,0
                0,0,0,0,-1

                [Begin Action 1801]
                Clsn1Default: 1
                Clsn1[0] = {boxes}
                Clsn2Default: 1
                Clsn2[0] = -10,-22,10,0
                0,0,0,0,-1
                """);
            var match = (setup with { Player1 = sameTickTrade ? def : setup.Player1, Player2 = def, Stage = stage,
                Player1SimulPartners = [new(def, 1)], Player2SimulPartners = null }).Load(game).Start(783);
            var startup = match.Step(new(0, InputBits.None, InputBits.None));
            if (startup.Contacts.Count != 0 || startup.Partners is not [{ Hit.InGuardDistance: true }])
                throw new Exception("The opposing attack's startup must put the Simul partner in guard distance before its HitDef activates.");
            var frame = match.Step(new(1, InputBits.None, InputBits.None));
            bool expectedContact = reverses
                ? (sameTickTrade
                    ? frame.Contacts is [{ Attacker: 2, Target: 1 }, { Attacker: 1, Target: 2 }, { Attacker: 3, Target: 2, Reversed: true }]
                    : frame.Contacts is [{ Attacker: 3, Target: 2, Reversed: true }]) &&
                    frame.Partners![0].State == (overridden ? 1801 : 1802) &&
                    (!overridden || frame.Player2.State == 1803) && frame.Player2.HitPauseTime == 0
                : missesOverride
                    ? frame.Contacts.Count == 0 && frame.Partners is [{ State: 1801 }]
                    : frame.Contacts is [{ Attacker: 2, Target: 3, Reversed: false }] &&
                        frame.Partners is [{ State: 5000 }] && frame.Player2.HitPauseTime > 0;
            if (!expectedContact)
                throw new Exception($"Unexpected Simul contact ({name}). Slot 3 is in state {frame.Partners![0].State}, " +
                    $"and slot 2 has {frame.Player2.HitPauseTime} frames of hit pause.");
            if (reverses ? frame.SoundEvents is not [{ Slot: 3, Channel: 7, Group: 0, Number: 0, Stopped: false }]
                : frame.SoundEvents.Count != 0)
                throw new Exception($"Expected the countering partner's SND only on a successful reversal ({name}).");
            if (sameTickTrade && (frame.Player2.State != 5000 ||
                frame.Player2.Hit.HitTime != -1 || frame.Player2.Hit.PendingDamage != 31))
                throw new Exception($"Expected the reversal to reset hit time and retain buffered damage. " +
                    $"State {frame.Player2.State}, hit time {frame.Player2.Hit.HitTime}, damage {frame.Player2.Hit.PendingDamage}.");
            var readback = match.Step(new(2, InputBits.None, InputBits.None));
            var second = ReadIds(readback.Player2);
            var third = ReadIds(readback.Partners![0]);
            if ((missesOverride ? second[1] != 0 : second[1] != third[0] || second[2] != 3) ||
                (reverses ? third[1] != second[0] || third[2] != 2 : third[1] != 0 || third[2] != 1))
                throw new Exception($"MoveHitVar receiver ID or slot differs after Simul contact ({name}): " +
                    string.Join(",", second) + " / " + string.Join(",", third));
            // A reversed fighter does not receive the reverser's spark values; only an
            // earlier successful trade may already have written its own spark offset.
            if (frame.Explods.Count != 0 || third[3] != (reverses ? 20 : 0) ||
                second[3] != (sameTickTrade || !reverses && !missesOverride ? 7 : 0))
                throw new Exception($"MoveHitVar must keep the reversal Y offset as the sum on the owner only ({name}): " +
                    string.Join(",", second) + " / " + string.Join(",", third));
            if (third[5] != (overridden ? 1 : 0) || second[5] != 0)
                throw new Exception($"MoveHitVar reversal override status differs ({name}): {third[5]} / {second[5]}.");
            if (third[4] != (reverses ? 37 : 0) || second[4] != (sameTickTrade || !reverses && !missesOverride ? 11 : 0))
                throw new Exception($"MoveHitVar power must follow the actual strike or counter owner ({name}): " +
                    string.Join(",", second) + " / " + string.Join(",", third));

            if (overrideAttr.Length == 0) continue;
            // The two-root shortcut must use the same outcome as the team collision pass.
            File.WriteAllText(script, File.ReadAllText(script).Replace("PlayerNo = 3 &&", "PlayerNo = 1 &&"));
            string stagePath = Path.Combine(game, stage);
            File.WriteAllText(stagePath, File.ReadAllText(stagePath).Replace("p1startx = -90", "p1startx = -14"));
            var duel = (setup with { Player1 = def, Player2 = def, Stage = stage,
                Player1SimulPartners = null, Player2SimulPartners = null }).Load(game).Start(783);
            duel.Step(new(0, InputBits.None, InputBits.None));
            var duelFrame = duel.Step(new(1, InputBits.None, InputBits.None));
            var duelStatus = ReadIds(duel.Step(new(2, InputBits.None, InputBits.None)).Player1);
            if ((reverses
                ? duelFrame.Contacts is not [{ Attacker: 1, Target: 2, Reversed: true }]
                : duelFrame.Contacts.Count != 0) ||
                (overridden && (duelFrame.Player1.State != 1801 || duelFrame.Player2.State != 1803)) ||
                duelStatus[5] != (overridden ? 1 : 0))
                throw new Exception($"Duel reversal override differs ({name}): {duelFrame.Contacts.Count} contacts, status {duelStatus[5]}.");
        }
        Console.WriteLine("PASS ReversalDef HitOverride accept, non-match and reject in duel and team collision");
        Console.WriteLine("PASS MoveHitVar reversal power is pending only on the successful countering fighter");
        Console.WriteLine("PASS MoveHitVar reversal spark offsets belong to the countering fighter with no visual effect");
        Console.WriteLine("PASS Simul reversals identify both contacted players and leave other attacks valid");

        static int[] ReadIds(FighterFrame frame) => frame.DebugClipboard is [var row]
            ? row.Split(' ').Select(int.Parse).ToArray()
            : throw new Exception("Missing Simul MoveHitVar readback.");
    }

    private static void CheckPartnerDialogue(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string partner = Path.Combine(folder, "dialogue-partner.def");
        string script = Path.Combine(folder, "dialogue-slot-3.cns");
        const string motif = "reference/simul-dialogue.def";
        File.WriteAllText(Path.Combine(game, partner), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("Robot Duelist", "Team Speaker").Replace("st4 = round.cns", "st4 = round.cns\nst5 = dialogue-slot-3.cns"));
        File.WriteAllText(Path.Combine(game, script), """
            [Statedef -3]
            [State -3, partner opening]
            type = Dialogue
            trigger1 = PlayerNo = 3 && RoundState < 2 && Time = 0
            force = 1
            text0 = "<p1face=playerno(3),9000,1><displayname=self> and <displayname=enemy>"
            """);
        File.WriteAllText(Path.Combine(game, motif), """
            [Dialogue Info]
            enabled = 1
            endtime = 0
            switchtime = 90
            p1.text.textdelay = 0
            """);
        var definition = (setup with { Motif = motif, Player1SimulPartners = [new(partner, 2)], Player2SimulPartners = null }).Load(game);
        var match = definition.StartLive(783);
        DialogueFrame? observed = null;
        for (int tick = 0; tick < 90 && match.IntroPending; tick++)
        {
            var frame = match.StepIntro();
            if (frame.Dialogue is { FirstText.Length: > 0 } current)
            {
                observed = current;
                break;
            }
        }
        if (observed is not { OwnerSlot: 3, FirstName: "Team Speaker", SecondName: "Robot Duelist",
                FirstText: "Team Speaker and Robot Duelist" } ||
            !observed.Cues.Any(cue => cue is { Kind: "face", Side: 1, PlayerSlot: 3 }))
            throw new Exception("The third slot's authored opening must resolve its own name, its opponent, and its portrait.");
        var beforeCancel = match.CaptureSnapshot();
        var cancelled = match.StepIntro(new(-1, InputBits.B, InputBits.None));
        if (cancelled.Dialogue is not null)
            throw new Exception("The opening dialogue must honor the human player's cancel input.");
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var partnerCancelled = beforeCancel.Restore().StepIntro(new(-1, InputBits.None, InputBits.None),
                [new(3, InputBits.B)]);
            if (partnerCancelled.Dialogue is not null)
                throw new Exception("The opening dialogue must honor the cooperative partner's cancel input on the same tick.");
        }
        Console.WriteLine("PASS Simul slot 3 speaks with its authored name and portrait, then accepts dialogue cancel");
        CheckShutterAndDialogue(game, setup with { Motif = motif, Player1SimulPartners = [new(partner, 2)],
            Player2SimulPartners = null }, script);
    }

    private static void CheckShutterAndDialogue(string game, MatchSetup setup, string script)
    {
        const int shutterTime = 4;
        const string fight = "reference/simul-dialogue-shutter.def";
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, setup.Fight))
            .Replace("[Round]", $"[Round]\nshutter.time = {shutterTime}"));
        string stateFile = Path.Combine(game, script);
        File.WriteAllText(stateFile, File.ReadAllText(stateFile).Replace("force = 1", "force = 0") + """

            [State -3, hold the character intro]
            type = AssertSpecial
            trigger1 = RoundState < 2
            flag = intro
            """);
        var match = (setup with { Fight = fight }).Load(game).StartLive(783);
        match.StepIntro();
        var pressed = new TwoPlayerInputFrame(0, InputBits.B, InputBits.None) { RoundSkipRequested = true };
        var frame = match.StepIntro(pressed);
        if (frame.ShutterRemaining != 2 * shutterTime || frame.Dialogue is not null)
            throw new Exception("The opening press must start the shutter while the dialogue is still queued.");
        for (int remaining = 2 * shutterTime - 1; remaining >= shutterTime; remaining--)
            frame = match.StepIntro();
        if (frame.ShutterRemaining != shutterTime || frame.Dialogue is not { OwnerSlot: 3 } || !frame.HideHud)
            throw new Exception("The queued dialogue must start on the same tick the opening shutter closes.");
        frame = match.StepIntro(pressed);
        if (frame.Dialogue is not null || frame.ShutterRemaining != shutterTime - 1)
            throw new Exception("The next press must cancel the active dialogue while the shutter opens.");
        Console.WriteLine("PASS intro shutter starts the queued teammate dialogue at its midpoint");
    }
}
