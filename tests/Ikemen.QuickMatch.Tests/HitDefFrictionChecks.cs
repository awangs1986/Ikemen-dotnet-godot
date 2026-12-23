using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitDefFrictionChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/attack-friction.def";
        const string stage = "stages/attack-friction.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = attack-friction.cns")
            .Replace("anim = robot.air", "anim = attack-friction.air");
        File.WriteAllText(Path.Combine(folder, "attack-friction.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 2,-24,120,-1
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("[PlayerInfo]", "[PlayerInfo]\ntopbound = -120\nbotbound = 120")
            .Replace("p1startx = -52", "p1startx = -24").Replace("p2startx = 52", "p2startx = 24"));

        const string both = "crouch.friction = .25\nstand.friction = .5";
        foreach (var (projectile, guarded, modern, physics, fields, factor, reads) in new[]
        {
            (false, false, false, 'S', both, .5f, "50 25"),
            (false, false, true, 'C', both, .25f, "50 25"),
            (false, true, false, 'S', both, .5f, "50 25"),
            (false, false, false, 'C', "crouch.friction = .25", .82f, "85 25"),
            (false, false, false, 'S', "stand.friction = 0", 0f, "0 82"),
            (false, false, false, 'S', "", .85f, "85 82"),
            (true, false, false, 'S', both, .5f, "50 25"),
        })
        {
            File.WriteAllText(Path.Combine(game, probe), modern ? definition.Replace("[Info]", "[Info]\nikemenversion = 1.0") : definition);
            File.WriteAllText(Path.Combine(folder, "attack-friction.cns"), $"""
                [Statedef -3]
                [State -3, provide an old value that every accepted attack must overwrite]
                type = GetHitVarSet
                trigger1 = RoundState = 2 && TeamSide = 2 && GameTime = 10
                stand.friction = .33
                crouch.friction = .15
                [State -3, start the attack]
                type = ChangeState
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 10
                value = 1800
                [State -3, observe friction from the accepted contact]
                type = ChangeState
                trigger1 = RoundState = 2 && TeamSide = 2 && MoveType = H && GameTime = 12
                value = 1801

                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                anim = {(projectile ? 0 : 1800)}
                ctrl = 0
                [State 1800, attack]
                type = {(projectile ? "Projectile" : "HitDef")}
                trigger1 = Time = 1
                {(projectile ? "projid = 71\nprojanim = 1800\nprojremovetime = 8" : "")}
                attr = S, {(projectile ? "NP" : "NA")}
                hitflag = MAF
                guardflag = M
                guard.dist = 100
                keepstate = 0
                damage = 17, 3
                pausetime = 0, 0
                guard.pausetime = 0, 0
                ground.hittime = 12
                guard.hittime = 12
                sparkno = -1
                guard.sparkno = -1
                hitsound = -1
                {fields}

                [Statedef 1801]
                type = {physics}
                movetype = H
                physics = {physics}
                ctrl = 0
                [State 1801, exercise real applied physics after the contact]
                type = VelSet
                trigger1 = Time = 0
                x = 8
                z = 4
                [State 1801, read friction from the contact]
                type = DisplayToClipboard
                trigger1 = Time = 0
                text = "%.0f %.0f"
                params = GetHitVar(stand.friction) * 100, GetHitVar(crouch.friction) * 100
                """);
            var match = MatchDefinition.Load(game, probe, probe, stage, "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            var guardInput = guarded ? InputBits.Right : InputBits.None;
            for (int i = 0; i < 7; i++) match.Step(new(i, InputBits.None, guardInput));
            var contact = match.Step(new(7, InputBits.None, guardInput));
            if (contact.Contacts is not [{ Attacker: 1, Target: 2 } hit] ||
                hit.Guarded != guarded || hit.ProjectileId.HasValue != projectile)
                throw new InvalidOperationException($"Expected accepted {(guarded ? "guard" : "hit")}, projectile={projectile}: {string.Join(", ", contact.Contacts)}.");
            var restored = match.CaptureSnapshot().Restore();
            Check(match);
            Check(restored);

            void Check(FightingMatch session)
            {
                var after = session.Step(new(8, InputBits.None, guardInput)).Player2;
                if (after.DebugClipboard is not [var display] || display != reads ||
                    !Near(after.Position.X, contact.Player2.Position.X + 8 * after.Facing) ||
                    !Near(after.Position.Z, contact.Player2.Position.Z + 4) ||
                    !Near(after.Velocity.X, 8 * factor) || !Near(after.Velocity.Z, 4 * factor))
                    throw new InvalidOperationException($"Contact friction {physics} guarded={guarded} projectile={projectile} modern={modern}: expected {reads}/{factor}; position {contact.Player2.Position} -> {after.Position}, velocity {after.Velocity}, clipboard {string.Join(", ", after.DebugClipboard ?? [])}.");
                var next = session.Step(new(9, InputBits.None, guardInput)).Player2;
                if (!Near(next.Position.X, after.Position.X + after.Velocity.X * next.Facing) ||
                    !Near(next.Position.Z, after.Position.Z + after.Velocity.Z))
                    throw new InvalidOperationException($"Attack friction did not alter next-tick displacement: {after.Position} -> {next.Position}.");
            }
        }

        Console.WriteLine("PASS attack-authored friction reaches hit and guard X/Z movement for body strikes and projectiles and survives rollback");
    }

    private static bool Near(float left, float right) => Math.Abs(left - right) < .0001f;
}
