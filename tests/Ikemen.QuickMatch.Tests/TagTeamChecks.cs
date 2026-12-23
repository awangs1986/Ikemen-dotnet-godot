using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class TagTeamChecks
{
    internal static void Run(string game, string fighter)
    {
        const string config = "reference/tag-check.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, "reference/config.ini"))
            .Replace("States =", "States = reference/tag-check.zss")
            .Replace("Cmd =", "Cmd = reference/tag-check.cmd"));
        File.WriteAllText(Path.Combine(game, "reference/tag-check.cmd"), """
            [Command]
            name = "tagcheck"
            command = w
            time = 1
            """);
        File.WriteAllText(Path.Combine(game, "reference/tag-check.zss"), """
            [StateDef -2]
            if roundstate = 2 && teamMode = Tag {
                if playerNo != teamLeader && !standby {
                    tagOut{}
                }
                if command = "tagcheck" {
                    if playerNo = 1 {
                        tagOut{}
                    } else if playerNo = 3 {
                        tagIn{leader: playerNo; ctrl: 1}
                    }
                }
            }
            """);
        var definition = new MatchSetup(fighter, fighter, "stages/hit-confirm.def", "reference/fight.def", config)
        {
            Player1TagPartners = [new(fighter, 2)],
        }.Load(game);
        if (definition.Timing.FramesPerCount != 120)
            throw new Exception("The original Tag team size doubles a 60-tick time count with default time scaling.");

        var match = definition.Start(783);
        var opening = match.Step(new(0, InputBits.None, InputBits.None));
        if (opening.Player1.Tag is not { LeaderSlot: 1, Order: 0, Standby: false } ||
            opening.Partners is not [{ Slot: 3, Tag: { LeaderSlot: 1, Order: 1, Standby: true } }])
            throw new Exception("The author's TagOut must put only the partner into standby.");

        var branch = match.CaptureSnapshot().Restore();
        var switchInput = new TwoPlayerInputFrame(1, InputBits.W, InputBits.None);
        var switched = match.Step(switchInput);
        if (switched.Player1.Tag is not { LeaderSlot: 3, Order: 1, Standby: true } ||
            switched.Partners is not [{ Slot: 3, Tag: { LeaderSlot: 3, Order: 0, Standby: false }, Control: true }] ||
            switched.PartnerInputs is not [{ Slot: 3, Buttons: InputBits.W }])
            throw new Exception("A human Tag partner must receive the team's remapped button and take the lead.");

        var distinct = branch.Step(switchInput, [new(3, InputBits.None)]);
        if (distinct.Player1.Tag is not { LeaderSlot: 1 } ||
            distinct.Partners is not [{ Tag: { LeaderSlot: 1, Standby: true } }])
            throw new Exception("An explicitly driven partner must use its own sampled controller.");
        Console.WriteLine("PASS authored Tag changes standby, per-slot input, active leader and order; snapshots preserve both continuations");
        CheckPartnerParticipation(game, definition.Setup, config, fighter);
        CheckEliminatedTagOrder(game, definition.Setup, config, fighter);
        CheckKnockedOutLeaderPush(game, definition.Setup, config);
        CheckStandbyRoundOutro(game, definition.Setup, config);
        CheckThrowDamageMeters(game, fighter);
    }

    private static void CheckPartnerParticipation(string game, MatchSetup setup, string tagConfig, string fighter)
    {
        const string config = "reference/tag-partner.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, tagConfig))
            .Replace("reference/tag-check.zss", "reference/tag-partner.zss"));
        File.WriteAllText(Path.Combine(game, "reference/tag-partner.zss"), """
            [StateDef -2]
            if playerNo = 3 {
                if gameTime = 0 {
                    tagOut{partner: 0; memberNo: 1}
                }
                if gameTime = 1 {
                    tagIn{partner: 0; partnerStateNo: 8731; partnerCtrl: 1}
                }
                if gameTime = 2 {
                    tagOut{self: 0; partner: -1; memberNo: 2}
                }
            }
            [StateDef 8731; type: S; movetype: I; physics: N; anim: 0;]
            """);
        var match = (setup with { Config = config, Player1TagPartners = [new(fighter, 2), new(fighter, 3)] })
            .Load(game).StartLive(783);
        // The selectors above use absolute GameTime. Start() would already have
        // executed them in the intro before the first playable input is sampled.
        static CombatFrame At(FightingMatch run, int expectedTime)
        {
            var frame = run.IntroPending ? run.StepIntro() : run.Step(new(run.NextFrame, InputBits.None, InputBits.None));
            if (frame.ScriptGameTime != expectedTime)
                throw new Exception($"Expected Tag GameTime {expectedTime}, got {frame.ScriptGameTime}.");
            return frame;
        }

        var first = At(match, 0);
        if (first.Player1.Tag is not { LeaderSlot: 1, Order: 1, Standby: false } ||
            first.Partners is not [{ Slot: 3, Tag: { Order: 0, Standby: false } }, { Slot: 5, Tag.Standby: true }])
            throw new Exception("P3 partner 0 must park P5 without changing the leader or parking P3.");
        var branch = match.CaptureSnapshot().Restore();
        foreach (var run in new[] { match, branch })
        {
            var second = At(run, 1);
            if (second.Partners is not [{ Slot: 3, Tag.Order: 0 }, { Slot: 5, State: 8731, Control: true, Tag.Standby: false }])
                throw new Exception("TagIn must activate the same slot, assign the partner state and control, including after restore.");
            var third = At(run, 2);
            if (third.Partners is not [{ Slot: 3, Tag: { Order: 0, Standby: false } }, { Slot: 5, Tag.Standby: false }])
                throw new Exception("A negative partner must stop the later order swap and leave explicit self=0 intact.");
        }
        Console.WriteLine("PASS Tag partner selection, order swap, explicit self, state, control and snapshot continuation");
    }

    private static void CheckEliminatedTagOrder(string game, MatchSetup setup, string tagConfig, string fighter)
    {
        const string config = "reference/tag-eliminated.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, tagConfig))
            .Replace("reference/tag-check.zss", "reference/tag-eliminated.zss"));
        File.WriteAllText(Path.Combine(game, "reference/tag-eliminated.zss"), """
            [StateDef -2]
            if gameTime = 0 && playerNo <= 4 {
                lifeSet{value: 0}
            }
            if (gameTime = 4 || gameTime = 6) && playerNo >= 5 {
                tagIn{self: 0; leader: playerNo}
            }
            """);
        var match = (setup with
        {
            Config = config,
            Player1TagPartners = [new(fighter, 2), new(fighter, 3)],
            Player2TagPartners = [new(fighter, 2), new(fighter, 3)]
        }).Load(game).StartLive(783);
        static CombatFrame Advance(FightingMatch m) => m.IntroPending
            ? m.StepIntro() : m.Step(new(m.NextFrame, InputBits.None, InputBits.None));
        for (int tick = 0; tick < 4; tick++) Advance(match);
        var fork = match.CaptureSnapshot().Restore();
        foreach (var branch in new[] { match, fork })
        for (int tick = 4; tick <= 7; tick++)
        {
            var frame = Advance(branch);
            // Original bounded scan gives 5,3,1 on the first selection, then
            // 5,1,3 on the second. A stable dead-last sort misses this change.
            int firstRank = tick < 6 ? 2 : 1;
            for (int side = 1; side <= 2; side++)
            {
                int leader = side + 4;
                if (frame.ScriptGameTime != tick ||
                    frame.FindPlayer(side) is not { Life: 0, Recovery.Alive: false, Tag: { } first } ||
                    frame.FindPlayer(side + 2) is not { Life: 0, Recovery.Alive: false, Tag: { } second } ||
                    frame.FindPlayer(leader) is not { Recovery.Alive: true, Tag: { Order: 0 } live } ||
                    first.Order != firstRank || second.Order != 3 - firstRank ||
                    first.LeaderSlot != leader || second.LeaderSlot != leader || live.LeaderSlot != leader)
                    throw new Exception($"Eliminated Tag ranks changed on side {side} at GameTime {tick}.");
            }
        }
        Console.WriteLine("PASS repeated Tag leader selection preserves both eliminated reserves' original ranks after restore");
    }

    private static void CheckKnockedOutLeaderPush(string game, MatchSetup setup, string tagConfig)
    {
        const string config = "reference/tag-knockout-push.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, tagConfig))
            .Replace("reference/tag-check.zss", "reference/tag-knockout-push.zss"));
        File.WriteAllText(Path.Combine(game, "reference/tag-knockout-push.zss"), """
            [StateDef -2]
            if playerNo = 3 && !standby {
                tagOut{}
            }
            if (playerNo = 1 || playerNo = 2) && roundState = 2 {
                posSet{x: ifElse(playerNo = 1, -5, 5); y: 0}
                assertSpecial{flag: sizePushOnly}
            }
            if playerNo = 1 && gameTime = 0 {
                lifeSet{value: 0}
            }
            """);
        var match = (setup with { Config = config }).Load(game).Start(783);
        match.Step(new(0, InputBits.None, InputBits.None));
        var frame = match.Step(new(1, InputBits.None, InputBits.None));
        if (frame is not { RoundState: 2, Player1.Recovery.Alive: false } ||
            frame.Partners is not [{ Slot: 3, Recovery.Alive: true, Tag.Standby: true }])
            throw new Exception("The knocked-out Tag leader and living reserve must still be in the active round.");
        if (frame.Player2.Position.X != 5)
            throw new Exception($"A knocked-out Tag fighter must not push the nearby opponent from X=5, got {frame.Player2.Position.X}.");
        Console.WriteLine("PASS a knocked-out Tag leader stops pushing while their team's round continues");
    }

    private static void CheckStandbyRoundOutro(string game, MatchSetup setup, string tagConfig)
    {
        const string config = "reference/tag-round-outro.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, tagConfig))
            .Replace("reference/tag-check.zss", "reference/tag-round-outro.zss"));
        var fixture = setup with
        {
            Config = config,
            CombatParameters = new() { Round = new() { OverWaitTime = 8, ForceWinTime = 40 } },
        };
        int ready = FirstWinPhase("", 1);
        int standby = FirstWinPhase("tagOut{}", 0);
        int active = FirstWinPhase("", 0);
        if (standby != ready || active <= ready)
            throw new Exception($"Tag standby must not delay the win phase: ready {ready}, standby {standby}, active {active}.");
        Console.WriteLine("PASS a reserve in standby does not delay the win phase, and an unready active fighter does");

        int FirstWinPhase(string participation, int control)
        {
            File.WriteAllText(Path.Combine(game, "reference/tag-round-outro.zss"), $$"""
                [StateDef -2]
                if playerNo = 3 {
                    {{participation}}
                    ctrlSet{value: {{control}}}
                } else {
                    ctrlSet{value: 1}
                }
                """);
            var match = fixture.Load(game).Start(783);
            match.Step(new(0, InputBits.None, InputBits.None));
            match.ExpireDebugTimer();
            for (int tick = 1; tick <= 60; tick++)
                if (match.Step(new(tick, InputBits.None, InputBits.None)).RoundState == 4) return tick;
            throw new Exception("The Tag fixture did not reach the win phase.");
        }
    }

    private static void CheckThrowDamageMeters(string game, string fighter)
    {
        const string stage = "stages/target-life-meters.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));

        var baseline = Play(0, 0);
        var redLife = Play(1, 0);
        var dizzy = Play(0, 1);
        if (baseline.Life != redLife.Life || baseline.Life != dizzy.Life || baseline.Life >= baseline.MaximumLife - 78)
            throw new Exception("TargetLifeAdd must apply its 78 life damage with either extra meter enabled or disabled.");
        if (redLife.Hit.RedLife != baseline.Hit.RedLife - 59 || redLife.Hit.DizzyPoints != baseline.Hit.DizzyPoints ||
            dizzy.Hit.RedLife != baseline.Hit.RedLife || dizzy.Hit.DizzyPoints != Math.Max(0, baseline.Hit.DizzyPoints - 140))
            throw new Exception("TargetLifeAdd must apply the authored red-life and dizzy flags independently. " +
                $"life {baseline.Life}; red life {baseline.Hit.RedLife}/{redLife.Hit.RedLife}/{dizzy.Hit.RedLife}; " +
                $"dizzy points {baseline.Hit.DizzyPoints}/{redLife.Hit.DizzyPoints}/{dizzy.Hit.DizzyPoints}.");
        Console.WriteLine("PASS TargetLifeAdd adjusts red life and dizzy points independently of ordinary damage");

        FighterFrame Play(int red, int stun)
        {
            string file = $"target-life-meters-{red}-{stun}";
            string attacker = $"chars/hit-confirm/{file}.def";
            File.WriteAllText(Path.Combine(game, attacker), File.ReadAllText(Path.Combine(game, fighter))
                .Replace("st4 = round.cns", $"st4 = round.cns\nst5 = {file}.cns"));
            File.WriteAllText(Path.Combine(folder, $"{file}.cns"), $$"""
                [Statedef -4]
                [State -4, apply throw damage to the current target]
                type = TargetLifeAdd
                trigger1 = NumTarget > 0 && Var(51) = 0
                value = -78
                absolute = 1
                redlife = {{red}}
                dizzy = {{stun}}
                ignorehitpause = 1

                [State -4, mark the application]
                type = VarSet
                trigger1 = NumTarget > 0 && Var(51) = 0
                v = 51
                value = 1
                ignorehitpause = 1
                """);
            var match = new MatchSetup(attacker, fighter, stage, "reference/fight.def", "reference/config.ini")
            {
                RedLife = true,
                Dizzy = true,
            }.Load(game).Start(783);
            for (int tick = 0; tick < 11; tick++)
                match.Step(new(tick, tick == 2 ? InputBits.A : InputBits.None, InputBits.None));
            return match.Step(new(11, InputBits.None, InputBits.None)).Player2;
        }
    }
}
