using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ModifyPlayerChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/modify-player.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = modify-player.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/modify-player.zss"), """
            [StateDef -4]
            if RoundState = 2 {
                if Var(21) = 0 {
                    Var(21) := 1;
                    PowerSet { redirectid: (P2, ID); value: 1200; }
                    ModifyPlayer {
                        redirectid: (P2, ID);
                        guardpointsmax: (P2, DizzyPointsMax) + 4;
                        dizzypointsmax: (P2, PowerMax) - 77;
                        powermax: (P2, LifeMax) + 23;
                        lifemax: 67;
                    }
                    ModifyPlayer { redirectid: -12345; lifemax: (Var(23) := 1); }
                } else if InputTime(m) = 1 {
                    ModifyPlayer { redirectid: (P2, ID); lifemax: -4; powermax: -5;
                        dizzypointsmax: -6; guardpointsmax: -7; }
                }
                DisplayToClipboard {
                    text: "%d %d %d %d %d %d %d %d %d %d";
                    params: Var(23), LifeMax, (P2, Life), (P2, LifeMax), (P2, Power), (P2, PowerMax),
                        (P2, DizzyPoints), (P2, DizzyPointsMax), (P2, GuardPoints), (P2, GuardPointsMax);
                }
            }
            """);

        var match = (setup with { Player1 = probe }).Load(game).Start(783);
        var first = match.Step(new(0, default, default));
        long max = first.Player1.MaximumLife;
        Expect(first, $"0 {max} 67 67 90 90 13 13 17 17");
        var restored = match.CaptureSnapshot().Restore();
        Expect(match.Step(new(1, InputBits.M, default)), $"0 {max} 1 1 0 0 0 0 0 0");
        Expect(restored.Step(new(1, default, default)), $"0 {max} 67 67 90 90 13 13 17 17");
        Console.WriteLine("PASS ModifyPlayer pool bounds apply in compiler order to only the redirect, with isolated snapshot branches");

        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/modify-player.zss"), """
            [StateDef -4]
            if RoundState = 2 {
                if Var(21) = 0 {
                    Var(21) := 1;
                    ModifyPlayer {
                        redirectid: (P2, ID);
                        movecountered: (P2, MoveReversed) = 8;
                        movereversed: (P2, MoveReversed) + 1;
                        moveguarded: (P2, MoveGuarded) + 2;
                        movehit: 5;
                    }
                    ModifyPlayer { redirectid: -12345; movehit: (Var(23) := 99); }
                } else if InputTime(m) = 1 {
                    ModifyPlayer { redirectid: (P2, ID); moveguarded: -2; movecountered: 0; }
                } else if InputTime(w) = 1 {
                    ModifyPlayer { redirectid: (P2, ID); movehit: 4; movecountered: 1; }
                }
                DisplayToClipboard {
                    text: "%d %d %d %d %d %d %d";
                    params: Var(23), MoveContact, (P2, MoveHit), (P2, MoveGuarded),
                        (P2, MoveReversed), (P2, MoveContact), (P2, MoveCountered);
                }
            }
            """);
        var contact = (setup with { Player1 = probe }).Load(game).Start(783);
        Expect(contact.Step(new(0, default, default)), "0 0 0 0 8 0 8");
        var contactBranch = contact.CaptureSnapshot().Restore();
        Expect(contact.Step(new(1, InputBits.M, default)), "0 0 0 0 0 0 0");
        Expect(contactBranch.Step(new(1, InputBits.W, default)), "0 0 4 0 0 4 4");
        Console.WriteLine("PASS ModifyPlayer contact type precedes operand reads, respects order and isolates target/snapshot");

        static void Expect(CombatFrame frame, string expected)
        {
            if (frame.Player1.DebugClipboard is not [var actual] || actual != expected)
                throw new InvalidOperationException($"ModifyPlayer expected '{expected}', got '{string.Join(", ", frame.Player1.DebugClipboard ?? [])}'.");
        }
    }

    internal static void CheckHelperIdentity(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/modify-player-helper.def";
        const string states = "chars/hit-confirm/modify-player-helper.zss";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = modify-player-helper.zss"));
        string script = """
            [StateDef -4]
            if RoundState = 2 && !IsHelper {
                if Var(21) = 0 {
                    Var(21) := 1;
                    Helper { stateno: 9100; id: 81; name: "Original"; }
                    ModifyPlayer { redirectid: (P2, ID); helpername: "Root ignored"; helpervar.id: (Var(23) := 99); }
                    ModifyPlayer { redirectid: -12345; helpervar.id: (Var(23) := 98); }
                } else if NumHelper(81) = 1 {
                    Var(22) := (Helper(81), ID);
                    ModifyPlayer {
                        redirectid: Var(22);
                        helpervar.id: 80 + (PlayerID(Var(22)), HelperName = "Unit Renamed") * 2;
                        helpername: "Unit Renamed";
                    }
                } else if InputTime(m) = 1 {
                    ModifyPlayer { redirectid: Var(22); helpername: ""; helpervar.id: -8; }
                }
                DisplayToClipboard { text: "%d %d %d %d"; params: Var(23), NumHelper(81), NumHelper(82),
                    (P2, HelperName = "Root ignored"); }
            }

            [StateDef 9100; type: S; movetype: I; physics: N; anim: 0;]
            if 1 { Null {} }
            """;
        File.WriteAllText(Path.Combine(game, states), script);
        var candidate = setup with { Player1 = probe };
        var match = candidate.Load(game).Start(783);
        var first = match.Step(new(0, default, default));
        if (first.Helpers is not [var original] || original.HelperId != 81 ||
            first.Player1.DebugClipboard is not ["0 1 0 0"])
            throw new InvalidOperationException($"Helper fixture: IDs {string.Join(',', first.Helpers?.Select(h => h.HelperId) ?? [])}; result {string.Join(',', first.Player1.DebugClipboard ?? [])}.");
        var second = match.Step(new(1, default, default));
        if (second.Helpers is not [var renamed] || renamed.Id != original.Id || renamed.HelperId != 82 ||
            second.Player1.DebugClipboard is not ["0 0 1 0"])
            throw new InvalidOperationException("The rename did not precede the new ID expression, or the new ID was not visible.");
        var keep = match.CaptureSnapshot().Restore();
        var cleared = match.Step(new(2, InputBits.M, default));
        var unchanged = keep.Step(new(2, default, default));
        if (cleared.Helpers is not [var zero] || zero.Id != original.Id || zero.HelperId != 0 ||
            unchanged.Helpers is not [var saved] || saved.Id != original.Id || saved.HelperId != 82 ||
            cleared.Player1.DebugClipboard is not ["0 0 0 0"] ||
            unchanged.Player1.DebugClipboard is not ["0 0 1 0"])
            throw new InvalidOperationException("Negative helper ID was not clamped or mutated the restored branch.");
        File.WriteAllText(Path.Combine(game, states), script.Replace("helpername: \"Unit Renamed\";", "helpername: unquoted;"));
        try
        {
            candidate.Load(game);
            throw new InvalidOperationException("ModifyPlayer accepted an unquoted helper name.");
        }
        catch (Ikemen.Core.States.StateCompileException e) when (e.Message.Contains("quoted helper name", StringComparison.Ordinal))
        {
            Console.WriteLine("PASS ModifyPlayer updates helper name before ID, preserves script identity and isolates rollback");
        }
    }

    internal static void CheckAlive(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/modify-player-alive.def";
        const string states = "chars/hit-confirm/modify-player-alive.zss";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = modify-player-alive.zss"));
        File.WriteAllText(Path.Combine(game, states), """
            [StateDef -4]
            if RoundState = 2 && !IsHelper {
                if Var(21) = 0 {
                    Var(21) := 1;
                    ModifyPlayer { redirectid: -12345; alive: (Var(23) := 99); }
                    ModifyPlayer { redirectid: (P2, ID); alive: 0; }
                    Var(22) := (P2, Alive) * 2 + (P2, Ctrl);
                    ModifyPlayer { redirectid: (P2, ID); alive: Var(21) && !(P2, Alive); }
                } else if InputTime(m) = 1 {
                    ModifyPlayer { redirectid: (P2, ID); alive: 0; }
                }
                DisplayToClipboard { text: "%d %d %d %d"; params: Var(23), Var(22), (P2, Alive), (P2, Ctrl); }
            }
            """);
        var match = (setup with { Player1 = probe }).Load(game).Start(783);
        var first = match.Step(new(0, default, default));
        if (first.Player1.DebugClipboard is not ["0 0 1 0"] || first.Player2.Life != first.Player2.MaximumLife ||
            first.Player2.State != 0 || first.Player2.Control)
            throw new InvalidOperationException(
                $"ModifyPlayer Alive re-enabled control, changed life/state, or evaluated the invalid redirect: {string.Join(',', first.Player1.DebugClipboard ?? [])}.");
        var keep = match.CaptureSnapshot().Restore();
        var down = match.Step(new(1, InputBits.M, default));
        var safe = keep.Step(new(1, default, default));
        if (down.Player1.DebugClipboard is not ["0 0 0 0"] || safe.Player1.DebugClipboard is not ["0 0 1 0"] ||
            down.Player2.Life != safe.Player2.Life || down.Player2.Life != first.Player2.Life ||
            safe.Player2.State != 0 || down.Player2.Control)
            throw new InvalidOperationException(
                $"ModifyPlayer Alive changed life or did not isolate state: {string.Join(',', down.Player1.DebugClipboard ?? [])}.");
        // Deciding a KO and finishing the post-round sequence are distinct events.
        var deadFinish = match.Step(new(2, default, default)).Round;
        var safeFinish = keep.Step(new(2, default, default)).Round;
        if (deadFinish.Finish != RoundFinish.Knockout || deadFinish.Winner != 0 || safeFinish.Finish != RoundFinish.Pending)
            throw new InvalidOperationException($"Positive-life KO was not seen by the round: {deadFinish.Finish}/{safeFinish.Finish}.");
        Console.WriteLine("PASS ModifyPlayer Alive changes KO/control flags independently of life and survives snapshot branching");
    }

    internal static void CheckAttackDefense(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/modify-player-stats.def";
        const string states = "chars/hit-confirm/modify-player-stats.zss";
        const string stage = "stages/modify-player-stats.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = modify-player-stats.zss"));
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, setup.Stage))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        File.WriteAllText(Path.Combine(game, states), """
            [StateDef -4]
            if RoundState = 2 && !IsHelper {
                if Var(21) = 0 {
                    Var(21) := 1;
                    Helper { id: 71; stateno: 9101; name: "Attack base probe"; }
                    Var(25) := Const(data.attack);
                    Var(26) := (P2, Const(data.defence));
                }
                if InputTime(m) = 1 {
                    ModifyPlayer { redirectid: (Helper(71), ID); attack: Var(25) * 2; }
                }
                if InputTime(w) = 1 {
                    ModifyPlayer { redirectid: (P2, ID); defence: Var(26) * 2; }
                }
                DisplayToClipboard { text: "%v %v %v %v %v"; params: Attack, (Helper(71), Attack),
                    Const(data.attack), (P2, Defence), (P2, Const(data.defence)); }
            }
            [StateDef 9101; type: S; movetype: I; physics: N; anim: 0;]
            if Time = 0 { PosSet { x: -1000; } }
            """);
        var match = (setup with { Player1 = probe, Stage = stage }).Load(game).Start(783);
        var opening = match.Step(new(0, default, default));
        var anchor = match.CaptureSnapshot();
        var original = Run(anchor.Restore(), InputBits.None);
        var capped = Run(anchor.Restore(), InputBits.W);
        var raised = Run(anchor.Restore(), InputBits.M);
        var offset = Run(anchor.Restore(), InputBits.W | InputBits.M);
        if (original.Damage <= 0 || raised.Damage != original.Damage * 2 ||
            Math.Abs(capped.Damage * 2 - original.Damage) > 1 || offset.Damage != original.Damage)
            throw new InvalidOperationException($"Unexpected damage control matrix: {original.Damage}, {capped.Damage}, {raised.Damage}, {offset.Damage}.");
        var baseStats = original.Readback;
        foreach (var (result, attackScale, defenseScale) in new[] { (original, 1, 1), (raised, 2, 1), (capped, 1, 2), (offset, 2, 2) })
        {
            int[] expected = [baseStats[2] * attackScale, baseStats[2] * attackScale, baseStats[2],
                baseStats[4] * defenseScale, baseStats[4]];
            if (!result.Readback.SequenceEqual(expected))
                throw new InvalidOperationException($"Attack bases did not affect root/helper together, or changed authored constants: {string.Join(',', result.Readback)}.");
        }
        var rounds = (setup with { Player1 = probe, Stage = stage, RoundTimeTicks = 30, MatchWins = 2 }).Load(game).Start(783);
        bool nextRoundReadback = false;
        for (int tick = 0; tick < 800 && !rounds.Complete; tick++)
        {
            var input = tick == 1 ? InputBits.M | InputBits.W : tick == 2 ? InputBits.C : InputBits.None;
            var frame = rounds.Step(new(tick, input, default));
            if (frame.Round.Number == 2 && frame.RoundState == 2 && frame.Player1.DebugClipboard is [var readback])
            {
                nextRoundReadback = readback == $"{baseStats[2] * 2} {baseStats[2] * 2} {baseStats[2]} {baseStats[4] * 2} {baseStats[4]}";
                break;
            }
        }
        if (!nextRoundReadback)
            throw new InvalidOperationException("The unchanged fighter slot lost its shared bases on the next round.");
        Console.WriteLine($"PASS ModifyPlayer attack/defence hit damage {original.Damage}/{raised.Damage}/{capped.Damage}/{offset.Damage}, independent snapshots and same-slot round persistence");

        (int Damage, int[] Readback) Run(FightingMatch run, InputBits edit)
        {
            run.Step(new(1, edit, default));
            var latest = run.Step(new(2, InputBits.C, default));
            if (latest.Player1.DebugClipboard is not [var text])
                throw new InvalidOperationException("Missing attack/defence readback.");
            for (int tick = 3; tick < 18 && latest.Player2.Life == opening.Player2.Life; tick++)
                latest = run.Step(new(tick, default, default));
            return (opening.Player2.Life - latest.Player2.Life, text.Split(' ').Select(int.Parse).ToArray());
        }
    }

    internal static void CheckPublicNames(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/modify-player-names.def";
        const string states = "chars/hit-confirm/modify-player-names.zss";
        const string fight = "reference/modify-player-names.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = modify-player-names.zss"));
        File.WriteAllText(Path.Combine(game, "reference/names-banner-font.def"), "[Def]\ntype = bitmap\n");
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, setup.Fight))
            .Replace("[Files]\n", "[Files]\nfont0 = names-banner-font.def\n")
            .Replace("[Round]\n", "[Round]\nwin.time = 2\np1.win.text = \"%s wins\"\np1.win.font = 0,0,1\np1.win.displaytime = 12\n"));
        File.WriteAllText(Path.Combine(game, states), """
            [StateDef -4]
            if RoundState = 2 && !IsHelper {
                if Var(21) = 0 {
                    Var(21) := 1;
                    Helper { id: 74; stateno: 9102; }
                    LifeSet { redirectid: (P2, ID); value: 35; }
                    Var(22) := DisplayName = "Robot Duelist";
                }
                if InputTime(m) = 1 {
                    ModifyPlayer { redirectid: (Helper(74), ID); displayname: "New Winner"; lifebarname: "New HUD"; }
                    ModifyPlayer { redirectid: -12345; displayname: "Not applied"; }
                }
                if InputTime(w) = 1 {
                    ModifyPlayer { redirectid: ID; lifebarname: ""; }
                }
                DisplayToClipboard { text: "%d %d %d"; params: Var(22), DisplayName = "Robot Duelist", DisplayName = "New Winner"; }
            }
            [StateDef 9102; type: S; physics: N; anim: 0;]
            if Time = 0 { PosSet { x: -1000; } }
            """);
        var model = (setup with { Player1 = probe, Fight = fight, RoundTimeTicks = 40, MatchWins = 1 }).Load(game);
        var startup = DesktopStartup.Load(game, ["-config", "reference/config.ini"], persist: false);
        var layout = FightScreenRound.Load(new FightScreenContent(startup, model))
            ?? throw new InvalidOperationException("Missing round presentation.");
        var gameMatch = model.Start(783);
        gameMatch.Step(new(0, default, default));
        var untouched = gameMatch.CaptureSnapshot().Restore();
        var renamed = gameMatch.Step(new(1, InputBits.M, default));
        if (renamed.Player1.LiveDisplayName != "New Winner" || renamed.Player1.LiveLifebarName != "New HUD" ||
            renamed.Player2.LiveDisplayName is not null || renamed.Player2.LiveLifebarName is not null ||
            renamed.Player1.DebugClipboard is not ["1 1 0"])
            throw new InvalidOperationException($"Wrong display/identity separation: {string.Join(',', renamed.Player1.DebugClipboard ?? [])}.");
        var cleared = gameMatch.Step(new(2, InputBits.W, default));
        if (cleared.Player1.LiveLifebarName != "" || cleared.Player1.LiveDisplayName != "New Winner" ||
            untouched.Step(new(1, default, default)).Player1.LiveDisplayName is not null)
            throw new InvalidOperationException("Blank HUD name was lost or the runtime name leaked into a restored match.");
        var captions = new HashSet<string>();
        for (int tick = 3; tick < 700 && !gameMatch.Complete; tick++)
        {
            var frame = gameMatch.Step(new(tick, default, default));
            foreach (var layer in layout.LayersAt(frame))
                if (!string.IsNullOrEmpty(layer.Caption)) captions.Add(layer.Caption);
        }
        string? winner = gameMatch.Complete ? gameMatch.VictoryFighters(1, 1, false).Single().DisplayName : null;
        if (!captions.Contains("New Winner wins") || winner != "New Winner")
            throw new InvalidOperationException($"Runtime winner '{winner}', captions [{string.Join(", ", captions)}].");
        const string motif = "reference/modify-player-dialogue.def";
        File.WriteAllText(Path.Combine(game, motif), """
            [Dialogue Info]
            enabled = 1
            endtime = 0
            switchtime = 90
            p1.text.textdelay = 0
            """);
        File.WriteAllText(Path.Combine(game, states), """
            [StateDef -3]
            if !IsHelper && Time = 0 && RoundState < 2 {
                ModifyPlayer { displayname: "Live Speaker"; }
                Dialogue { force: 1; text0: "<displayname=self> and <displayname=enemy>"; }
            }
            """);
        var dialogue = (setup with { Player1 = probe, Motif = motif }).Load(game).StartLive(783);
        var restored = dialogue.CaptureSnapshot().Restore();
        CheckDialogue(restored);
        CheckDialogue(dialogue);
        Console.WriteLine("PASS ModifyPlayer public names feed HUD, dialogue and round/victory captions without changing the legacy trigger or snapshots");

        static void CheckDialogue(FightingMatch match)
        {
            for (int tick = 0; tick < 90 && match.IntroPending; tick++)
            {
                var frame = match.StepIntro();
                if (frame.Dialogue is not { FirstText.Length: > 0 } current) continue;
                if (current.FirstName == "Live Speaker" && current.SecondName == "Robot Duelist" &&
                    current.FirstText == "Live Speaker and Robot Duelist") return;
                throw new InvalidOperationException($"Unexpected live dialogue names: {current.FirstName}; {current.SecondName}; {current.FirstText}.");
            }
            throw new InvalidOperationException("The modified name dialogue did not open.");
        }
    }

    internal static void CheckTeamSide(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/modify-player-side.def";
        const string states = "chars/hit-confirm/modify-player-side.zss";
        const string stage = "stages/modify-player-side.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = modify-player-side.zss"));
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, setup.Stage))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        File.WriteAllText(Path.Combine(game, states), """
            [StateDef -4]
            if !IsHelper && RoundState = 2 {
                if Var(21) = 0 {
                    Var(21) := (P2, ID);
                    ModifyPlayer { redirectid: Var(21); teamside: 3; }
                }
                Var(22) := (P2, ID) = Var(21);
                if InputTime(m) = 1 {
                    ModifyPlayer { redirectid: Var(21); teamside: TeamSide; }
                    ModifyPlayer { redirectid: Var(21); teamside: -1; }
                }
                if InputTime(w) = 1 {
                    ModifyPlayer { redirectid: Var(21); teamside: 2; }
                }
                if InputTime(d) = 1 {
                    ModifyPlayer { redirectid: Var(21); teamside: 0; }
                }
                DisplayToClipboard { text: "%d %d %d %d %d"; params: (PlayerID(Var(21)), TeamSide), NumEnemy,
                    (PlayerID(Var(21)), TeamMode = Single), Var(22), (P2, ID) = Var(21); }
            }
            """);
        var match = (setup with { Player1 = probe, Stage = stage }).Load(game).Start(783);
        var first = match.Step(new(0, default, default));
        Expect(first, "2 1 1 1 1");
        var snapshot = match.CaptureSnapshot();
        var friendly = snapshot.Restore();
        var allied = friendly.Step(new(1, InputBits.M, default));
        Expect(allied, "1 0 1 1 0");
        if (allied.Round.Finish != RoundFinish.Pending)
            throw new InvalidOperationException("Changing allegiance in a living nonneutral slot caused a false round KO.");
        var restored = friendly.CaptureSnapshot().Restore();
        Expect(restored.Step(new(2, InputBits.W, default)), "2 1 1 0 1");
        var neutral = snapshot.Restore();
        Expect(neutral.Step(new(1, InputBits.D, default)), "0 0 1 1 0");
        if (neutral.Step(new(2, default, default)).Round.Finish != RoundFinish.Knockout)
            throw new InvalidOperationException("Neutral slot was not excluded from the round's KO decision.");
        Expect(match.Step(new(1, default, default)), "2 1 1 1 1");
        bool originalHit = false, restoredHit = false;
        for (int tick = 2; tick < 18; tick++)
        {
            var original = match.Step(new(tick, tick == 3 ? InputBits.C : default, default));
            var allyFrame = friendly.Step(new(tick, tick == 3 ? InputBits.C : default, default));
            if (allyFrame.Player2.Life != first.Player2.Life || allyFrame.Round.Finish != RoundFinish.Pending)
                throw new InvalidOperationException("P1 hit a newly allied fighter or changed round resolution.");
            if (tick >= 3)
            {
                var enemyAgain = restored.Step(new(tick, tick == 3 ? InputBits.C : default, default));
                restoredHit |= enemyAgain.Player2.Life < first.Player2.Life;
            }
            originalHit |= original.Player2.Life < first.Player2.Life;
        }
        if (!originalHit || !restoredHit)
            throw new InvalidOperationException("Hostile controls did not run the real hit path.");
        Console.WriteLine("PASS ModifyPlayer TeamSide refreshes cached P2 and changes hit eligibility without changing slot KO bookkeeping");

        static void Expect(CombatFrame frame, string expected)
        {
            if (frame.Player1.DebugClipboard is not [var actual] || actual != expected)
                throw new InvalidOperationException($"TeamSide expected '{expected}', got '{string.Join(',', frame.Player1.DebugClipboard ?? [])}'.");
        }
    }

    internal static void CheckAiControl(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/modify-player-ai.def";
        const string states = "chars/hit-confirm/modify-player-ai.zss";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = modify-player-ai.zss"));
        File.WriteAllText(Path.Combine(game, states), """
            [StateDef -4]
            if !IsHelper && RoundState = 2 {
                if Var(21) = 0 {
                    Var(21) := 1;
                    Helper { stateno: 9103; id: 75; }
                }
                if (P2, InputTime(m)) = 1 {
                    ModifyPlayer { redirectid: (Helper(75), ID); ailevel: Var(21) + 3.5; }
                    ModifyPlayer { redirectid: -12345; ailevel: (Var(23) := 99); }
                }
                if (P2, InputTime(w)) = 1 {
                    ModifyPlayer { ailevel: 0; }
                }
                DisplayToClipboard { text: "%d %v %d %v"; params: AILevel, AILevelF, Var(23), (P2, AILevelF); }
            }
            [StateDef 9103; type: S; physics: N; anim: 0;]
            if Time = 0 { PosSet { x: -1000; } }
            """);
        var model = (setup with { Player1 = probe }).Load(game);
        var match = model.Start(783);
        match.Step(new(0, default, default));
        var untouched = match.CaptureSnapshot().Restore();
        var switched = match.Step(new(1, InputBits.Right, InputBits.M));
        if (switched.Input.Player1 != InputBits.Right || switched.Player1.AiLevel != 4.5f ||
            switched.Player1.DebugClipboard is not ["4 4.5 0 0"] || switched.Helpers is not [var helper] ||
            helper.Fighter.AiLevel != 4.5f)
            throw new InvalidOperationException($"AI edit did not change the entire target slot immediately: {string.Join(',', switched.Player1.DebugClipboard ?? [])}.");
        untouched.Step(new(1, InputBits.Right, default));
        var keep = match.CaptureSnapshot().Restore();
        var snapshot = match.CaptureSnapshot().Restore();
        // CPU sampling replaces physical input on the next tick; the opponent still receives their own input.
        const InputBits impossiblePhysical = InputBits.M | InputBits.Left | InputBits.Right;
        var sampled = match.Step(new(2, impossiblePhysical, InputBits.W));
        var kept = keep.Step(new(2, impossiblePhysical, default));
        var replay = snapshot.Step(new(2, impossiblePhysical, default));
        var physical = untouched.Step(new(2, impossiblePhysical, default));
        if (sampled.Input.Player1 == impossiblePhysical || sampled.Player1.AiLevel != 0 ||
            kept.Input.Player1 != sampled.Input.Player1 || kept.Input.Player1 != replay.Input.Player1 ||
            kept.RngState != replay.RngState || physical.Input.Player1 != (InputBits.Right | InputBits.Left | InputBits.M) ||
            kept.Player1.AiLevel != 4.5f)
            throw new InvalidOperationException($"AI did not take over the next sample reproducibly: {sampled.Input.Player1}/{kept.Input.Player1}/{physical.Input.Player1}.");
        var released = match.Step(new(3, InputBits.M, default));
        if (released.Input.Player1 != InputBits.M || released.Player1.AiLevel != 0 ||
            keep.Step(new(3, InputBits.M, default)).Input.Player1 == InputBits.M)
            throw new InvalidOperationException("Zero AI level did not resume physical input or changed the other branch.");
        var timed = (setup with { Player1 = probe, RoundTimeTicks = 8, MatchWins = 1, MaxDraws = 0 }).Load(game);
        var publicMatch = timed.Start(783);
        var log = new QuickMatchLog(timed, 0, 0, 1, 2);
        for (int tick = 0; tick < 700 && !publicMatch.Complete; tick++)
            log.Observe(publicMatch.Step(new(tick, default, tick == 1 ? InputBits.M : default)));
        string path = Path.Combine(game, "modify-player-ai.log");
        if (!publicMatch.Complete) throw new InvalidOperationException("Timed AI fixture did not settle.");
        log.Write(path);
        if (!File.ReadLines(path).Any(line => line.Trim() == "[\"AILevel\"] => 4.5"))
            throw new InvalidOperationException("Quick Versus used the launch AI value in place of the runtime value.");
        Console.WriteLine("PASS ModifyPlayer AI level changes next-tick input, fractional readback and public battle stats with isolated RNG");
    }

    internal static void CheckPauseAndProtection(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/modify-player-clock.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, actor))!;
        string scriptFile = Path.Combine(folder, "modify-player-clock.zss");
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = modify-player-clock.zss"));

        foreach (var (controller, active, other) in new[]
        {
            ("Pause { time: 5; movetime: 0; }", "pausemovetime", "supermovetime"),
            ("SuperPause { time: 5; movetime: 0; anim: -1; unhittable: 0; p2defmul: 1; }", "supermovetime", "pausemovetime")
        })
        {
            var accepted = SamplePause(active, other);
            var swapped = SamplePause(other, active);
            AssertChanges(accepted, [true, true, false, false, false, true]);
            AssertChanges(swapped, [false, false, false, false, false, true]);

            int[] SamplePause(string granted, string denied)
            {
                File.WriteAllText(scriptFile, $$"""
                    [StateDef -4]
                    if RoundState = 2 && Var(21) = 0 {
                        Var(21) := 1;
                        {{controller}}
                        ModifyPlayer { redirectid: (P2, ID); {{granted}}: Var(21) + 1; {{denied}}: -8; }
                        ModifyPlayer { redirectid: -12345; {{granted}}: (Var(23) := 99); }
                        DisplayToClipboard { text: "%d"; params: Var(23); }
                    }
                    """);
                var match = (setup with { Player1 = actor }).Load(game).Start(783);
                var first = match.Step(new(0, default, default));
                if (first.Player1.DebugClipboard is not ["0"] || first.Player1.State != 0 || first.Player2.State != 0)
                    throw new InvalidOperationException("Pause fixture did not enter idle or evaluated an invalid redirect.");
                var snapshot = match.CaptureSnapshot().Restore();
                int[] times = new int[7];
                times[0] = first.Player2.StateTime;
                int p1 = first.Player1.StateTime;
                for (int tick = 1; tick < times.Length; tick++)
                {
                    var frame = match.Step(new(tick, default, default));
                    var restored = snapshot.Step(new(tick, default, default));
                    if (frame.Player1.StateTime != (tick == 6 ? p1 + 1 : p1) ||
                        frame.Player2.State != 0 || frame.Player2.StateTime != restored.Player2.StateTime)
                        throw new InvalidOperationException($"Pause allowance leaked to caller or restored state on tick {tick}.");
                    times[tick] = frame.Player2.StateTime;
                }
                return times;
            }
        }
        Console.WriteLine("PASS ModifyPlayer redirected pause allowances act in only the matching pause timer with stable snapshots");

        const string stage = "stages/modify-player-clock.def";
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, setup.Stage))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        File.WriteAllText(scriptFile, """
            [StateDef -4]
            if RoundState = 2 {
                if Var(21) = 0 {
                    Var(21) := 1;
                    ModifyPlayer { redirectid: (P2, ID); unhittabletime: 20; }
                }
                if InputTime(m) = 1 {
                    ModifyPlayer { redirectid: (P2, ID); unhittabletime: -8; }
                }
            }
            """);
        var protectedRun = (setup with { Player1 = actor, Stage = stage }).Load(game).Start(783);
        var opening = protectedRun.Step(new(0, default, default));
        var clearedRun = protectedRun.CaptureSnapshot().Restore();
        int protectedHitTick = -1, clearedHitTick = -1;
        for (int tick = 1; tick < 33; tick++)
        {
            var strike = tick is 2 or 23 ? InputBits.C : InputBits.None;
            var kept = protectedRun.Step(new(tick, strike, default));
            var cleared = clearedRun.Step(new(tick, tick == 1 ? InputBits.M : strike, default));
            if (kept.Contacts.Any(hit => hit.Attacker == 1 && hit.Target == 2) && protectedHitTick < 0)
                protectedHitTick = tick;
            if (cleared.Contacts.Any(hit => hit.Attacker == 1 && hit.Target == 2) && clearedHitTick < 0)
                clearedHitTick = tick;
            if (tick < 20 && kept.Player2.Life != opening.Player2.Life)
                throw new InvalidOperationException($"Protected P2 took damage on tick {tick}.");
        }
        if (clearedHitTick is < 2 or >= 20 || protectedHitTick < 20)
            throw new InvalidOperationException($"Protection should block first strike only: protected {protectedHitTick}, cleared {clearedHitTick}.");
        Console.WriteLine($"PASS ModifyPlayer protection blocks actual damage, negative value clears it, natural expiry resumes contact ({clearedHitTick}/{protectedHitTick})");

        static void AssertChanges(int[] times, bool[] expected)
        {
            if (!times.Zip(times.Skip(1), (before, after) => after - before).SequenceEqual(expected.Select(x => x ? 1 : 0)))
                throw new InvalidOperationException($"Wrong P2 state timer sequence: {string.Join(",", times)}.");
        }
    }

}
