using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitVarSourceChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hitvar-source.def";
        const string stage = "stages/hitvar-source.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitvar-source.cns")
            .Replace("anim = robot.air", "anim = hitvar-source.air"));
        File.WriteAllText(Path.Combine(folder, "hitvar-source.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 12,-24,195,-1
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("boundleft = -160", "boundleft = 0").Replace("boundright = 160", "boundright = 0")
            .Replace("p1startx = -52", "p1startx = 0").Replace("p2startx = 52", "p2startx = 160")
            .Replace("screenleft = 15", "screenleft = 0").Replace("screenright = 15", "screenright = 0"));
        const string editAll = """
            teamside = (EnemyNear, GetHitVar(projid)) - 2
            projid = (EnemyNear, GetHitVar(playerno))
            playerno = (EnemyNear, GetHitVar(playerid))
            playerid = 0
            """;
        const string signed = """
            playerid = -23
            playerno = -2
            projid = -3
            teamside = 0
            """;
        const string chain = """
            [State 1800, second hit excludes an existing hit from this source]
            type = HitDef
            trigger1 = Time = 3
            attr = S, NA
            hitflag = MAF
            nochainid = 77
            damage = 5,0
            pausetime = 0,0
            sparkno = -1
            hitsound = -1
            """;
        const string projectile = """
            type = Projectile
            projid = 71
            projanim = 1800
            projremovetime = 12
            offset = 32,0
            """;
        const string modify = """
            [State 1800, move the live projectile ID before its first contact]
            type = ModifyProjectile
            trigger1 = Time = 1
            id = 71
            projid = 72
            """;
        foreach (var (shot, fields, expectedTail, pushes) in new[]
        {
            (false, "", "1 -1 1", true),
            (false, "projid = 0", "1 0 1", false),
            (false, editAll, "0 0 -2", false),
            (false, signed, "-2 -3 0", false),
            (true, "", "1 71 2", false),
        })
        {
            string edit = fields.Length == 0 ? "" : $"""
                [State -3, edit only received-source memory]
                type = GetHitVarSet
                trigger1 = TeamSide = 1 && GameTime = 12
                redirectid = EnemyNear, ID
                {fields}
                """;
            File.WriteAllText(Path.Combine(folder, "hitvar-source.cns"), $"""
                [Statedef -3]
                {edit}
                [State -3, publish all received-source values]
                type = DisplayToClipboard
                trigger1 = RoundState = 2 && TeamSide = 2
                text = "%d %d %d %d %d"
                params = GetHitVar(id), GetHitVar(playerid), GetHitVar(playerno), GetHitVar(projid), GetHitVar(teamside)
                [State -3, inspect actual owned targets]
                type = DisplayToClipboard
                trigger1 = TeamSide = 1 && GameTime = 13
                text = "%d %d"
                params = NumTarget, Target, ID
                [State -3, record actual player IDs before contact]
                type = DisplayToClipboard
                trigger1 = TeamSide = 1 && GameTime = 10
                text = "%d %d"
                params = ID, EnemyNear, ID
                [State -3, start the attack]
                type = ChangeState
                trigger1 = TeamSide = 1 && RoundState = 2 && GameTime = 10
                value = 1800

                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                anim = {(shot ? 0 : 1800)}
                ctrl = 0
                [State 1800, cause actual contact]
                {(shot ? projectile : "type = HitDef")}
                trigger1 = Time = 1
                attr = S, {(shot ? "NP" : "NA")}
                affectteam = B
                {(shot ? "teamside = 2" : "")}
                hitflag = MAF
                id = 77
                damage = 17,0
                ground.velocity = -24,0
                ground.hittime = 12
                ground.slidetime = 12
                ground.cornerpush.veloff = -6
                pausetime = 0,0
                sparkno = -1
                hitsound = -1
                {(shot ? modify : chain)}
                """);

            var match = MatchDefinition.Load(game, probe, probe, stage, "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            for (int tick = 0; tick < 6; tick++) match.Step(new(tick, InputBits.None, InputBits.None));
            var initial = match.Step(new(6, InputBits.None, InputBits.None));
            var contact = match.Step(new(7, InputBits.None, InputBits.None));
            var actualHit = contact.Contacts.Single();
            string[] actualIds = initial.Player1.DebugClipboard!.Single().Split(' ');
            if (initial.Player2.DebugClipboard is not ["-1 -1 -1 -1 -1"] ||
                actualHit.ProjectileId != (shot ? 72 : (int?)null))
                throw new InvalidOperationException($"Source defaults or live projectile ID differed: {string.Join(", ", initial.Player2.DebugClipboard ?? [])}, {actualHit}.");
            var restored = match.CaptureSnapshot().Restore();
            Check(match);
            Check(restored);

            void Check(FightingMatch replay)
            {
                var first = replay.Step(new(8, InputBits.None, InputBits.None));
                var next = replay.Step(new(9, InputBits.None, InputBits.None));
                string id = fields == editAll ? "0" : fields == signed ? "-23" : actualIds[0];
                bool chainReleased = fields == editAll || fields == signed;
                string expected = $"{id} {id} {expectedTail}";
                if (first.Player2.DebugClipboard is not [var source] || source != expected ||
                    first.Player1.Position.X != contact.Player1.Position.X - (pushes ? 6 : 0) ||
                    !shot && (next.Contacts.Count != (chainReleased ? 1 : 0) ||
                        next.Player1.DebugClipboard is not [var target] || target != $"1 {actualIds[1]}"))
                    throw new InvalidOperationException($"Expected {expected} and push={pushes}; got {string.Join(", ", first.Player2.DebugClipboard ?? [])}, " +
                        $"X {contact.Player1.Position.X} -> {first.Player1.Position.X}, second hits {next.Contacts.Count}, targets {string.Join(", ", next.Player1.DebugClipboard ?? [])}.");
            }
        }

        Console.WriteLine("PASS GetHitVarSet source fields drive real corner and NoChainID eligibility without rewriting targets and preserve the projectile hit's spawn ID");
    }
}
