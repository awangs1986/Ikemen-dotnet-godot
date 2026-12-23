using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class ProjectileContactChecks
{
    internal static void Run(string game, string fighter)
    {
        CheckRedirectedSpawn(game, fighter);
        CheckProjectileBoundQueries(game, fighter);
        CheckProjectilePalettes(game, fighter);
        CheckNamedProjectileAnimations(game, fighter);
        CheckLegacyProjectileSyntax(game, fighter);
        CheckSameSlotProjectileTrades(game, fighter);
        CheckGuardDistance(game, fighter);
        CheckProjectileHitsBothOpponents(game, fighter);
        CheckScriptedProjectileSide(game, fighter);
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string attacker = "chars/hit-confirm/projectile-contact.def";
        string moves = Path.Combine(folder, "projectile-contact.cns");
        File.WriteAllText(Path.Combine(game, attacker), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = projectile-contact.cns"));
        string body = File.ReadAllText(Path.Combine(folder, "round.cns"))
            .Replace("damage = 65, 0", "damage = 11, 0")
            .Replace("ground.type = Trip", "ground.type = High")
            .Replace("ground.velocity = -0.5,-3", "ground.velocity = 0,0")
            .Replace("fall = 1", "fall = 0");
        const string projectile = """
            [State 230, projectile]
            type = Projectile
            trigger1 = Time = 0
            projid = 7
            projanim = 230
            projremovetime = 15
            attr = S, NP
            hitflag = MAF
            damage = 7, 0
            pausetime = 0,0
            ground.type = High
            ground.hittime = 9
            ground.velocity = 0,0
            sparkno = -1
            hitsound = -1
            """;
        File.WriteAllText(moves, body.Replace("[State 230, release]",
            $"{projectile}\n\n{projectile.Replace("projid = 7", "projid = 8")}\n\n[State 230, release]"));
        const string stage = "stages/projectile-contact.def";
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("p1startx = -52", "p1startx = -16").Replace("p2startx = 52", "p2startx = 16"));
        var match = MatchDefinition.Load(game, attacker, fighter, stage, "reference/fight.def", "reference/config.ini").Start(783);
        for (int tick = 0; tick < 12; tick++)
        {
            var frame = match.Step(new(tick, tick == 2 ? InputBits.C : InputBits.None, InputBits.None));
            if (frame.Contacts.Count == 0) continue;
            if (frame.Contacts is not [{ Attacker: 1, Target: 2, ProjectileId: null },
                { Attacker: 1, Target: 2, ProjectileId: 7 }])
                throw new Exception("Expected the body strike followed by one projectile from the same owner in the first contact tick.");
            var next = match.Step(new(tick + 1, InputBits.None, InputBits.None));
            if (next.Player2.Life != frame.Player2.Life - 18)
                throw new Exception($"Expected both attacks to deal 18 damage together, got {frame.Player2.Life - next.Player2.Life}.");
            Console.WriteLine("PASS body and projectile hits share a tick while a second projectile from the owner is blocked");
            return;
        }
        throw new Exception("The projectile contact fixture did not reach a strike.");
    }

    private static void CheckRedirectedSpawn(string game, string fighter)
    {
        const string attacker = "chars/hit-confirm/projectile-spawn-redirect.def";
        const string receiver = "chars/hit-confirm/projectile-spawn-recipient.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter));
        File.WriteAllText(Path.Combine(game, attacker),
            definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-spawn-redirect.zss"));
        File.WriteAllText(Path.Combine(game, receiver),
            definition.Replace("localcoord = 320, 240", "localcoord = 640, 480", StringComparison.OrdinalIgnoreCase)
                .Replace("localcoord = 320,240", "localcoord = 640,480", StringComparison.OrdinalIgnoreCase));
        File.WriteAllText(Path.Combine(folder, "projectile-spawn-redirect.zss"), """
            [Statedef -4]
            if RoundState = 2 && Var(50) = 0 {
                Var(50) := 3;
                Projectile { redirectid: (P2, ID); projid: 70 + Var(50); projanim: 230;
                    offset: 6, -18, 2; projwindow: -2, -3, 4, 5; projangle: 9; projremovetime: 12 }
                Projectile { redirectid: (P2, ID); projid: 75; projanim: 230;
                    velocity: 4, -2, 3; remvelocity: 0, 0, 5; accel: 0, 0, 2; offset: 0, -25, 0; projremovetime: 3; projremanim: 230 }
                DisplayToClipboard { text: "%v:%v:%v"; params: (P2, ProjVar(75, 0, vel z)),
                    (P2, ProjVar(75, 0, remvelocity z)), (P2, ProjVar(75, 0, accel z)) }
                Projectile { redirectid: -990; projid: 77; projanim: 230; projremovetime: 12 }
            }
            """);
        var session = MatchDefinition.Load(game, attacker, receiver, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").Start(783);
        var frame = session.Step(new(0, InputBits.None, InputBits.None));
        if (frame.Projectiles is not [var fixedShot, var movingShot] ||
            fixedShot is not { Id: 73, OwnerSlot: 2, Facing: -1, Action: 230,
                Angle: 9, Window: { Left: -4, Top: -6, Right: 8, Bottom: 10 } } ||
            movingShot is not { Id: 75, OwnerSlot: 2, Position.Z: 6, Velocity: { X: 8, Y: -4, Z: 8 } } ||
            frame.Player1.DebugClipboard?.SingleOrDefault() != "3:5:1")
            throw new InvalidOperationException($"Redirected spawn did not preserve caller expressions, receiving scale and ownership: clipboard {frame.Player1.DebugClipboard?.SingleOrDefault()}, {string.Join(", ", frame.Projectiles)}.");
        if (Math.Abs((fixedShot.Position.X - frame.Player2.Position.X) * fixedShot.StageScale + 6) > .001f ||
            fixedShot.Position.Y != -36 || fixedShot.Position.Z != 4)
            throw new InvalidOperationException($"Redirected offsets did not use P2's origin and facing: {fixedShot.Position}, {frame.Player2.Position}.");
        var restored = session.CaptureSnapshot().Restore();
        var expected = session.Step(new(1, InputBits.None, InputBits.None)).Projectiles;
        var actual = restored.Step(new(1, InputBits.None, InputBits.None)).Projectiles;
        if (!expected.SequenceEqual(actual))
            throw new InvalidOperationException("Redirected projectile presentation changed after restoring a snapshot.");
        if (expected.Single(p => p.Id == 75) is not { Position.Z: 14, Velocity.Z: 10 })
            throw new InvalidOperationException("The next projectile tick did not use the scaled Z velocity and unscaled Z acceleration.");
        session.Step(new(2, InputBits.None, InputBits.None));
        var removed = session.Step(new(3, InputBits.None, InputBits.None)).Projectiles.Single(p => p.Id == 75);
        if (removed is not { Status: ProjectileStatus.Removed, Position.Z: 34, Velocity.Z: 10 })
            throw new InvalidOperationException($"The removal pose did not use scaled Z removal velocity: {removed}.");
        Console.WriteLine("PASS redirected spawn preserves caller and owner coordinates, Z velocity, acceleration and removal");
    }

    private static void CheckProjectileBoundQueries(string game, string fighter)
    {
        const string caller = "chars/hit-confirm/projectile-bound-caller.def";
        const string receiver = "chars/hit-confirm/projectile-bound-receiver.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter));
        File.WriteAllText(Path.Combine(game, caller),
            definition.Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-bound-caller.zss"));
        File.WriteAllText(Path.Combine(game, receiver),
            definition.Replace("localcoord = 320, 240", "localcoord = 640,480", StringComparison.OrdinalIgnoreCase)
                .Replace("localcoord = 320,240", "localcoord = 640,480", StringComparison.OrdinalIgnoreCase)
                .Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-bound-receiver.zss"));
        File.WriteAllText(Path.Combine(folder, "projectile-bound-caller.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                Var(52) := Var(52) + 1;
                Map(lookup) := 75;
                Map(height) := -2.75;
                if Var(52) = 1 {
                    Projectile { projid: 75; projanim: 230; offset: 0, -20; projheightbound: -9, 9; }
                    Projectile { redirectid: (P2, ID); projid: 75; projanim: 230; offset: 0, -20;
                        projheightbound: Map(height), 4.75; projremovetime: 2; projremanim: 230; attr: S, NP; hitflag: HA; }
                    Projectile { redirectid: (P2, ID); projid: 75; projanim: 230; offset: 0, -30;
                        projheightbound: -3.75, 6.75; attr: S, NP; hitflag: HA; }
                    DisplayToClipboard { text: "%v:%v:%d:%d:%d:%d"; params:
                        ProjVar(75, 0, lowbound), (P2, ProjVar(Map(lookup), 0, lowbound)),
                        (P2, ProjVar(Map(lookup), 0, hitflag) = H), (P2, ProjVar(Map(lookup), 0, hitflag) != H),
                        (P2, ProjVar(Map(lookup), 0, attr) != C, SP), (P2, ProjVar(Map(lookup), 0, attr) != S, SP) }
                }
                if Var(52) = 2 {
                    ModifyProjectile { redirectid: (P2, ID); id: Map(lookup); index: -1; projheightbound: Map(height); }
                }
            }
            """);
        File.WriteAllText(Path.Combine(folder, "projectile-bound-receiver.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                Map(lookup) := 999;
                DisplayToClipboard { text: "%v:%v:%v:%v:%v:%v"; params:
                    ProjVar(75, 0, lowbound), ProjVar(75, 0, highbound),
                    ProjVar(75, 1, lowbound), ProjVar(75, 1, highbound),
                    ProjVar(75, -1, lowbound), ProjVar(75, 0, pos y) }
            }
            """);
        var match = MatchDefinition.Load(game, caller, receiver, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini").Start(787);
        var opening = match.Step(new(0, InputBits.None, InputBits.None));
        if (opening.Player1.DebugClipboard is not ["-9:-2:1:1:1:0"])
            throw new InvalidOperationException($"Projectile mask or caller scope: {opening.Player1.DebugClipboard?.SingleOrDefault()}.");
        Read(opening, "-5:8:-6:12:(Undefined):-40");
        var fork = match.CaptureSnapshot().Restore();
        for (int tick = 1; tick <= 3; tick++)
        {
            var input = new TwoPlayerInputFrame(tick, InputBits.None, InputBits.None);
            var frame = match.Step(input);
            string expected = tick <= 2 ? "-5:0:-5:0:(Undefined):-40" : "-5:0:(Undefined):(Undefined):(Undefined):-60";
            Read(frame, expected);
            Read(fork.Step(input), expected);
        }
        Console.WriteLine("PASS ProjVar preserves mixed masks and owner indices, and redirected height bounds retain dynamic fractions");

        static void Read(CombatFrame frame, string expected)
        {
            if (frame.Player2.DebugClipboard?.SingleOrDefault() != expected)
                throw new InvalidOperationException($"Unexpected projectile bound query at {frame.Frame}: {frame.Player2.DebugClipboard?.SingleOrDefault()}, expected {expected}.");
        }
    }

    private static void CheckSameSlotProjectileTrades(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/projectile-trade.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-trade.zss"));
        var enemiesOnly = Play("E");
        if (enemiesOnly.Length != 3 || enemiesOnly.Any(p => p.Status != ProjectileStatus.Active || p.Hits != 1))
            throw new InvalidOperationException("Three enemy-only projectiles from the same slot traded.");
        var traded = Play("B");
        if (traded is not [{ Id: 95, Status: ProjectileStatus.Cancelled, Hits: -1 },
            { Id: 96, Status: ProjectileStatus.Cancelled, Hits: 0 }, { Id: 97, Status: ProjectileStatus.Cancelled, Hits: 0 }])
            throw new InvalidOperationException("Same-slot pairs must trade once in order, including the initiating zero-hit projectile.");
        Console.WriteLine("PASS same-slot projectiles trade once per unordered pair, including the zero-hit continuation");

        ProjectileFrame[] Play(string affectTeam)
        {
            File.WriteAllText(Path.Combine(folder, "projectile-trade.zss"), $$"""
                [Statedef -4]
                if RoundState = 2 && Map(trade_spawn) = 0 {
                    Map(trade_spawn) := 1;
                    Projectile { projid: 95; attr: S, NP; projanim: 0; projcancelanim: 230; postype: none; offset: 0, -90; affectteam: {{affectTeam}} }
                    Projectile { projid: 96; attr: S, NP; projanim: 0; projcancelanim: 230; postype: none; offset: 0, -90; affectteam: E }
                    Projectile { projid: 97; attr: S, NP; projanim: 0; projcancelanim: 230; postype: none; offset: 0, -90; affectteam: E }
                }
                """);
            var match = MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 2).Start(783);
            return match.Step(new(0, InputBits.None, InputBits.None)).Projectiles.ToArray();
        }
    }

    private static void CheckLegacyProjectileSyntax(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/projectile-legacy.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-legacy.cns");
        File.WriteAllText(Path.Combine(folder, "projectile-legacy.cns"), """
            [Statedef -2]
            [State -2, absolute spawn]
            type = Projectile
            trigger1 = Time = 0
            projid = 93
            projanim = 230
            postype = n
            offset = 18,-24
            [State -2, explicit override]
            type = Projectile
            trigger1 = Time = 0
            projid = 94
            projanim = 230
            postype = n
            offset = 30,-24
            projprojection = orthographic
            """);

        foreach (var (info, expected) in new[] {
            ("mugenversion = 1.0", FighterSpriteProjection.Orthographic),
            ("mugenversion = 1.1", FighterSpriteProjection.Perspective),
            ("mugenversion = 1.1\nikemenversion = 1.0", FighterSpriteProjection.Orthographic) })
        {
            File.WriteAllText(Path.Combine(game, probe), definition.Replace("mugenversion = 1.0", info));
            var opening = Load().Start(783).Step(new(0, InputBits.None, InputBits.None)).Projectiles;
            if (opening is not [{ Id: 93, Position: { X: 18, Y: -24 } } first,
                { Id: 94, Projection: FighterSpriteProjection.Orthographic }] || first.Projection != expected)
                throw new InvalidOperationException($"Projectile shorthand or projection did not match {info}: {string.Join(", ", opening)}.");
        }
        File.WriteAllText(Path.Combine(game, probe), definition.Replace("projectile-legacy.cns", "projectile-legacy.zss"));
        File.WriteAllText(Path.Combine(folder, "projectile-legacy.zss"), """
            [Statedef -4]
            Projectile { projid: 93; projanim: 230; postype: n }
            """);
        try
        {
            _ = Load();
            throw new InvalidOperationException("ZSS incorrectly accepted the CNS-only projectile shorthand.");
        }
        catch (StateCompileException error) when (error.Diagnostic.Field == "postype") { }
        Console.WriteLine("PASS projectile CNS postype shorthand and MUGEN 1.1 projection default retain version-specific behavior");

        MatchDefinition Load() => MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini", matchWins: 2);
    }

    private static void CheckNamedProjectileAnimations(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/projectile-effect.def";
        const string fight = "reference/projectile-effect-fight.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-effect.zss"));
        File.WriteAllText(Path.Combine(folder, "projectile-effect.zss"), """
            [Statedef -4]
            if RoundState = 2 && Map(fx_spawn) = 0 {
                Map(fx_spawn) := 1;
                Projectile { projid: 91; projanim: prop230; projremanim: probe 230; projremovetime: 3; offset: 0, -20 }
                Projectile { projid: 92; projanim: S230; offset: 0, -30 }
            }
            """);
        File.WriteAllText(Path.Combine(game, fight), File.ReadAllText(Path.Combine(game, "reference/fight.def"))
            .Replace("[Files]", "[Files]\nfx1 = prop.def\nfx2 = probe.def"));
        File.Copy(Path.Combine(folder, "robot.sff"), Path.Combine(game, "reference/projectile-effect.sff"));
        WritePack("prop", 20, 2);
        WritePack("probe", 40, 3);
        var match = MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def", fight,
            "reference/config.ini", matchWins: 2).Start(783);

        var opening = match.Step(new(0, InputBits.None, InputBits.None)).Projectiles;
        var local = opening.Single(p => p.Id == 92);
        if (local.FightEffects || local.EffectLibrary is not null || local.Presented?.Element is null)
            throw new InvalidOperationException("An explicitly local projectile action drew from FightFX.");
        var restored = match.CaptureSnapshot().Restore();
        bool sawRemoval = false;
        for (int tick = 0; tick < 7; tick++)
        {
            var frame = tick == 0 ? opening : match.Step(new(tick, InputBits.None, InputBits.None)).Projectiles;
            if (tick > 0 && !frame.SequenceEqual(restored.Step(new(tick, InputBits.None, InputBits.None)).Projectiles))
                throw new InvalidOperationException("The projectile animation library changed after snapshot restore.");
            var shot = frame.Single(p => p.Id == 91);
            if (shot.Status == ProjectileStatus.Removed) sawRemoval = true;
            bool removed = shot.Status == ProjectileStatus.Removed;
            if (!shot.FightEffects || shot.Action != 230 || shot.EffectLibrary != (removed ? "probe" : "prop")
                || shot.Presented?.Element?.Group != (removed ? 40 : 20) || shot.Scale.X != (removed ? 3 : 2))
                throw new InvalidOperationException($"Unexpected FightFX animation at tick {tick}: {shot}.");
        }
        if (!sawRemoval) throw new InvalidOperationException("The named removal action never ran.");
        Console.WriteLine("PASS projectiles resolve named FightFX on spawn and removal without restarting the wrong action");

        void WritePack(string prefix, int group, int scale)
        {
            File.WriteAllText(Path.Combine(game, $"reference/{prefix}.def"),
                $"[Info]\nprefix = {prefix}\nlocalcoord = 320,240\nfx.scale = {scale}\n[Files]\nair = {prefix}.air\nsff = projectile-effect.sff\n");
            File.WriteAllText(Path.Combine(game, $"reference/{prefix}.air"), $"[Begin Action 230]\n{group}, 0, 0, 0, 20\n");
        }
    }

    private static void CheckProjectilePalettes(string game, string fighter)
    {
        const string attacker = "chars/hit-confirm/projectile-palettes.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        File.WriteAllText(Path.Combine(game, attacker), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-palettes.zss"));
        File.WriteAllText(Path.Combine(folder, "projectile-palettes.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                Var(51) := Var(51) + 1;
                if Var(51) = 1 {
                    Projectile { projid: 81; projanim: 230; remappal: 1, 2; offset: 0, -10 }
                    Projectile { projid: 82; projanim: 230; ownpal: 1; offset: 0, -20 }
                    Projectile { projid: 83; projanim: 230; ownpal: 1; remappal: 1, 2; offset: 0, -30 }
                }
                if Var(51) = 2 {
                    RemapPal { source: -1, 0; dest: 1, 2 }
                    PalFX { time: 5; add: 20, 0, 0 }
                }
                DisplayToClipboard { text: "%d:%d %d:%d %d:%d"; params:
                    ProjVar(81, 0, drawpal.group), ProjVar(81, 0, drawpal.index),
                    ProjVar(82, 0, drawpal.group), ProjVar(82, 0, drawpal.index),
                    ProjVar(83, 0, drawpal.group), ProjVar(83, 0, drawpal.index) }
            }
            """);
        var session = MatchDefinition.Load(game, attacker, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").Start(783);
        var openingFrame = session.Step(new(0, InputBits.None, InputBits.None));
        var opening = openingFrame.Projectiles;
        if (openingFrame.Player1.DebugClipboard is not ["0:0 0:0 1:2"])
            throw new InvalidOperationException($"Unexpected ProjVar palette at spawn: {string.Join(", ", openingFrame.Player1.DebugClipboard ?? [])}.");
        var forced = opening.Single(p => p.Id == 83).PaletteRemap;
        if (forced is not { Indices.Count: > 0 } || opening.Single(p => p.Id == 81).PaletteRemap is not null ||
            opening.Single(p => p.Id == 82).PaletteRemap is not null)
            throw new InvalidOperationException("Projectile remappal must take effect only with ownpal.");
        var snapshot = session.CaptureSnapshot().Restore();
        for (int tick = 1; tick < 4; tick++)
        {
            var frame = session.Step(new(tick, InputBits.None, InputBits.None));
            var restored = snapshot.Step(new(tick, InputBits.None, InputBits.None));
            if (!frame.Projectiles.SequenceEqual(restored.Projectiles))
                throw new InvalidOperationException("Projectile palettes changed while restoring then applying a character palette edit.");
            if (frame.Player1.DebugClipboard is not ["1:2 0:0 1:2"] ||
                restored.Player1.DebugClipboard is not ["1:2 0:0 1:2"])
                throw new InvalidOperationException($"ProjVar drawpal did not follow the shared map at tick {tick}.");
            var shared = frame.Projectiles.Single(p => p.Id == 81);
            var own = frame.Projectiles.Single(p => p.Id == 82);
            var mapped = frame.Projectiles.Single(p => p.Id == 83);
            if (!Equals(shared.PaletteRemap, forced) || own.PaletteRemap is not null || !Equals(mapped.PaletteRemap, forced) ||
                shared.PaletteEffect is not { Add.Red: 20 } || own.PaletteEffect is not null || mapped.PaletteEffect is not null)
                throw new InvalidOperationException($"Shared palette or PalFX updates leaked into ownpal at {tick}: shared {shared.PaletteEffect}.");
        }
        Console.WriteLine("PASS ProjVar drawpal reads live and isolated remaps without inspecting the current AIR element");
        Console.WriteLine("PASS projectile ownpal isolates RemapPal and PalFX, with forced remappal captured before the owner changes");
    }

    private static void CheckScriptedProjectileSide(string game, string fighter)
    {
        const string attacker = "chars/hit-confirm/projectile-team.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        File.WriteAllText(Path.Combine(game, attacker), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-team.cns"));
        File.WriteAllText(Path.Combine(folder, "projectile-team.cns"), """
            [Statedef -4]
            [State -4, spawn]
            type = Projectile
            trigger1 = RoundState = 2 && Var(51) = 0
            projid = 9
            projanim = 230
            projremovetime = 16
            teamside = 2

            [State -4, verify spawn side]
            type = VarSet
            trigger1 = NumProjID(9) && ProjVar(9,0,teamside) = 2
            v = 51
            value = 1

            [State -4, change side]
            type = ModifyProjectile
            trigger1 = Var(51) = 1
            id = 9
            teamside = 0

            [State -4, invalid side must not replace zero]
            type = ModifyProjectile
            trigger1 = Var(51) = 1
            id = 9
            teamside = 3

            [State -4, side verified]
            type = LifeAdd
            trigger1 = Var(51) = 1 && NumProjID(9) && ProjVar(9,0,teamside) = 0
            value = -7
            absolute = 1

            [State -4, done]
            type = VarSet
            trigger1 = Var(51) = 1 && NumProjID(9) && ProjVar(9,0,teamside) = 0
            v = 51
            value = 2
            """);
        var match = MatchDefinition.Load(game, attacker, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini").Start(783);
        for (int tick = 0; tick < 12; tick++)
        {
            var frame = match.Step(new(tick, InputBits.None, InputBits.None));
            if (frame.Player1.Life == frame.Player2.Life - 7)
            {
                Console.WriteLine("PASS ProjVar reports the reserved hit team and rejects invalid ModifyProjectile teamside");
                return;
            }
        }
        throw new Exception("Projectile hit team was not observed through its live script query.");
    }

    private static void CheckProjectileHitsBothOpponents(string game, string fighter)
    {
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        const string attacker = "chars/hit-confirm/projectile-simul.def";
        const string stage = "stages/projectile-simul.def";
        File.WriteAllText(Path.Combine(game, attacker), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("anim = robot.air", "anim = projectile-simul.air")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-simul.cns"));
        File.WriteAllText(Path.Combine(folder, "projectile-simul.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + """


            [Begin Action 1899]
            Clsn1Default: 1
            Clsn1[0] = 30,-24,145,0
            0,0,0,0,10
            """);
        File.WriteAllText(Path.Combine(folder, "projectile-simul.cns"), """
            [Statedef -4]
            [State -4, launch one projectile]
            type = Projectile
            trigger1 = RoundState = 2 && Var(51) = 0
            projid = 23
            projanim = 1899
            projhits = 1
            projremovetime = 15
            attr = S, NP
            hitflag = MAF
            damage = 13,0
            pausetime = 4,0
            sparkno = -1
            hitsound = -1

            [State -4, mark the launch]
            type = VarSet
            trigger1 = RoundState = 2 && Var(51) = 0
            v = 51
            value = 1
            """);
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = -80
            p2startx = 0
            p4startx = 40
            """);
        var match = new MatchSetup(attacker, fighter, stage, "reference/fight.def", "reference/config.ini", 90)
        {
            Player2SimulPartners = [new(fighter, 2)],
        }.Load(game).Start(783);
        var contact = match.Step(new(0, InputBits.None, InputBits.None));
        var contacts = contact.Contacts.OrderBy(hit => hit.Target).ToArray();
        if (contacts is not [{ Attacker: 1, Target: 2, ProjectileId: 23 }, { Attacker: 1, Target: 4, ProjectileId: 23 }])
            throw new Exception("One projectile must contact both Simul opponents before spending its hit count: " +
                string.Join(", ", contact.Contacts.Select(hit => $"{hit.Attacker}->{hit.Target}")));
        if (contact.Projectiles is not [{ Id: 23, Hits: 0 }])
            throw new Exception("Two same-tick contacts must spend exactly one projectile hit: " +
                string.Join(", ", contact.Projectiles.Select(projectile => $"{projectile.Id}:{projectile.Hits}")));
        var next = match.Step(new(1, InputBits.None, InputBits.None));
        if (contact.Partners is not [var before] || next.Partners is not [var after] ||
            next.Player2.Life != contact.Player2.Life - 13 || after.Life != before.Life - 13 || next.Contacts.Count != 0)
            throw new Exception($"Both opponents must take damage once and the spent projectile cannot contact them again. " +
                $"P2 {contact.Player2.Life}->{next.Player2.Life}, next contacts {next.Contacts.Count}.");
        Console.WriteLine("PASS one projectile hits both Simul opponents and spends one hit in the collision tick");

        string shotScript = Path.Combine(folder, "projectile-simul.cns");
        File.AppendAllText(shotScript, """

            [State -4, inspect attacker flag]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%d"
            params = MoveHitVar(overridden)
            ignorehitpause = 1

            """);
        const string receiver = "chars/hit-confirm/projectile-override-recipient.def";
        File.WriteAllText(Path.Combine(game, receiver), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-override.cns"));
        File.WriteAllText(Path.Combine(folder, "projectile-override.cns"), """
            [Statedef -4]
            [State -4, override projectiles only]
            type = HitOverride
            trigger1 = 1
            attr = S, NP
            time = -1
            stateno = 5000
            """);
        var overrideMatch = new MatchSetup(attacker, fighter, stage, "reference/fight.def", "reference/config.ini", 90)
        {
            Player2SimulPartners = [new(receiver, 2)],
        }.Load(game).Start(783);
        var shot = overrideMatch.Step(new(0, InputBits.None, InputBits.None));
        var readback = overrideMatch.Step(new(1, InputBits.None, InputBits.None));
        if (!shot.Contacts.Any(x => x.ProjectileId == 23 && x.Target == 4) ||
            shot.Player1.DebugClipboard is not ["0"] || readback.Player1.DebugClipboard is not ["1"])
            throw new Exception("An actual projectile HitOverride must update the owner's flag: " +
                string.Join(",", readback.Player1.DebugClipboard ?? []));
        Console.WriteLine("PASS MoveHitVar reports matching projectile override on its owner");
    }

    private static void CheckGuardDistance(string game, string fighter)
    {
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        const string attacker = "chars/hit-confirm/projectile-guard.def";
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("cns = body.cns", "cns = projectile-guard-body.cns")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = projectile-guard.cns");
        File.WriteAllText(Path.Combine(game, attacker), definition);
        File.WriteAllText(Path.Combine(folder, "projectile-guard.cns"), """
            [Statedef -4]
            [State -4, guard-distance probe]
            type = Projectile
            trigger1 = NumProjID(19) = 0
            projid = 19
            projanim = 230
            projremovetime = 15
            attr = S, NP
            hitflag = MAF
            """);
        string body = File.ReadAllText(Path.Combine(folder, "body.cns"))
            .Replace("[Size]", "[Size]\nattack.dist.width = 160,0");
        Verify("default", "", expected: false);
        Verify("legacy", "proj.attack.dist = 120", expected: true);
        Verify("explicit", "proj.attack.dist = 120\nproj.attack.dist.width = 104,0", expected: false);
        Console.WriteLine("PASS projectile guard distance uses independent defaults, legacy width and a strict authored edge");

        void Verify(string name, string size, bool expected)
        {
            File.WriteAllText(Path.Combine(folder, "projectile-guard-body.cns"),
                body.Replace("[Size]", $"[Size]\n{size}"));
            var match = MatchDefinition.Load(game, attacker, fighter, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini").Start(783);
            var frame = match.Step(new(0, InputBits.None, InputBits.None));
            if (frame.Projectiles is not [{ Id: 19 }] || frame.Player2.Hit.InGuardDistance != expected)
                throw new Exception($"Unexpected {name} projectile guard distance: {frame.Player2.Hit.InGuardDistance}.");
        }
    }
}
