using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitVarReactionChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hitvar-reaction.def";
        const string scaledProbe = "chars/hit-confirm/hitvar-reaction-640.def";
        const string depthStage = "stages/hitvar-reaction.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitvar-reaction.cns")
            .Replace("anim = robot.air", "anim = hitvar-reaction.air");
        File.WriteAllText(Path.Combine(game, probe), definition);
        File.WriteAllText(Path.Combine(game, scaledProbe), definition.Replace("localcoord = 320,240", "localcoord = 640,480"));
        File.WriteAllText(Path.Combine(game, depthStage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("[PlayerInfo]", "[PlayerInfo]\ntopbound = -120\nbotbound = 120"));
        File.WriteAllText(Path.Combine(folder, "hitvar-reaction.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1804]
            0,0,0,0,-1
            [Begin Action 1810]
            Clsn1Default: 1
            Clsn1[0] = 9,-24,120,-1
            0,0,0,0,-1
            """);
        string script = Path.Combine(folder, "hitvar-reaction.cns");
        File.WriteAllText(script, """
            [Statedef -3]
            [State -3, enter scripted hit reaction]
            type = ChangeState
            trigger1 = RoundState = 2 && GameTime = 10
            value = 1802

            [Statedef 1802]
            type = S
            movetype = H
            physics = N
            anim = 0
            ctrl = 0

            [State 1802, read frame effects through ordinary controllers]
            type = GetHitVarSet
            trigger1 = TeamSide = 1 && GameTime = 11
            redirectid = EnemyNear, ID
            zvel = ifelse((EnemyNear, GetHitVar(guardcount)) = -7, 6, 2)
            guardcount = - (EnemyNear, GetHitVar(groundtype)) - 5
            groundtype = (EnemyNear, GetHitVar(animtype)) - 2
            animtype = 4

            [State 1802, accept signed values without coercion]
            type = GetHitVarSet
            trigger1 = TeamSide = 1 && GameTime = 11
            animtype = -3
            groundtype = -6
            guardcount = -8
            zvel = -2

            [State 1802, unresolved redirects evaluate no fields]
            type = GetHitVarSet
            trigger1 = TeamSide = 1 && GameTime = 11
            redirectid = 98761
            animtype = (Var(23) := 1)
            groundtype = (Var(24) := 1)
            guardcount = (Var(25) := 1)
            zvel = (Var(26) := 1)

            [State 1802, select gethit animation using the two scripted reaction values]
            type = ChangeAnim
            trigger1 = TeamSide = 2 && GetHitVar(groundtype) = 2 && GameTime = 12
            value = 1800 + GetHitVar(animtype)

            [State 1802, copy only Z from hit reaction memory]
            type = HitVelSet
            trigger1 = TeamSide = 2 && GameTime = 12
            z = 1

            [State 1802, leave the hit reaction]
            type = StateTypeSet
            trigger1 = TeamSide = 2 && GameTime = 13
            movetype = I

            [State 1802, read self and cross-coordinate hit variables]
            type = DisplayToClipboard
            trigger1 = GameTime >= 12
            text = "%d %d %d %d %.0f %d %.0f"
            params = GetHitVar(animtype), GetHitVar(groundtype), GetHitVar(type), GetHitVar(guardcount), GetHitVar(zvel), Var(23) + Var(24) + Var(25) + Var(26), EnemyNear, GetHitVar(zvel)
            """);
        var match = MatchDefinition.Load(game, probe, scaledProbe, depthStage, "reference/fight.def",
            "reference/config.ini", matchWins: 1).Start(783);
        for (int tick = 0; tick < 7; tick++) match.Step(new(tick, InputBits.None, InputBits.None));
        var before = match.Step(new(7, InputBits.None, InputBits.None));
        var restored = match.CaptureSnapshot().Restore();
        Check(match);
        Check(restored);

        void Check(FightingMatch replay)
        {
            var first = replay.Step(new(8, InputBits.None, InputBits.None));
            var next = replay.Step(new(9, InputBits.None, InputBits.None));
            var recovered = replay.Step(new(10, InputBits.None, InputBits.None));
            if (before.Player2.Position.Z != 0 || before.Player2.Velocity.Z != 0 ||
                first.Player1.DebugClipboard is not ["-3 -6 0 -8 -2 0 6"] ||
                first.Player2.DebugClipboard is not ["4 2 0 -7 12 0 -4"] ||
                first.Player2.Action != 1804 || first.Player2.Velocity.Z != 12 ||
                first.Player2.Position.Z != before.Player2.Position.Z + 12 ||
                next.Player2.Position.Z != first.Player2.Position.Z + 12 ||
                recovered.Player2.DebugClipboard is not ["4 2 0 0 12 0 -4"])
                throw new InvalidOperationException($"Received fields/animation/velocity did not reach script or movement: " +
                    $"{string.Join(", ", first.Player1.DebugClipboard ?? [])} | {string.Join(", ", first.Player2.DebugClipboard ?? [])}, " +
                    $"action {first.Player2.Action}, velocity {first.Player2.Velocity}, position {before.Player2.Position} -> {first.Player2.Position} -> {next.Player2.Position}, " +
                    $"recovered {string.Join(", ", recovered.Player2.DebugClipboard ?? [])}.");
        }

        CheckGuard(game, probe, depthStage, script);
        Console.WriteLine("PASS GetHitVarSet reaction fields preserve the separate hit type, source/target scale, action, actual depth movement, guard lifecycle and rollback");
    }

    private static void CheckGuard(string game, string probe, string stage, string script)
    {
        File.WriteAllText(script, """
            [Statedef -3]
            [State -3, strike]
            type = ChangeState
            trigger1 = TeamSide = 1 && GameTime = 10 && RoundState = 2
            value = 1810

            [State -3, inspect receiver count separately from outgoing guards]
            type = DisplayToClipboard
            trigger1 = GameTime >= 12 && RoundState = 2
            text = "%d %d"
            params = GetHitVar(guardcount), GuardCount

            [Statedef 1810]
            type = S
            movetype = A
            anim = 1810
            physics = N
            ctrl = 0
            [State 1810, attack with a different attacker count]
            type = HitDef
            trigger1 = Time = 1
            attr = S, NA
            hitflag = MAF
            guardflag = M
            guard.dist = 140
            numhits = 4
            damage = 17,3
            pausetime = 0,0
            guard.pausetime = 0,0
            guard.hittime = 12
            sparkno = -1
            hitsound = -1
            """);
        var match = MatchDefinition.Load(game, probe, probe, stage, "reference/fight.def",
            "reference/config.ini", matchWins: 1).Start(783);
        for (int tick = 0; tick < 7; tick++) match.Step(new(tick, InputBits.None, InputBits.Right));
        var contact = match.Step(new(7, InputBits.None, InputBits.Right));
        var after = match.Step(new(8, InputBits.None, InputBits.Right));
        if (contact.Contacts is not [{ Attacker: 1, Target: 2, Guarded: true }] ||
            after.Player1.DebugClipboard is not ["0 4"] || after.Player2.DebugClipboard is not ["1 0"])
            throw new InvalidOperationException($"Expected one received guard, four outgoing: {string.Join(", ", contact.Contacts)}, " +
                $"{string.Join(", ", after.Player1.DebugClipboard ?? [])} | {string.Join(", ", after.Player2.DebugClipboard ?? [])}.");
    }
}
