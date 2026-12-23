using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SameFrameThrowChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/same-frame-throw.def";
        const string stage = "stages/same-frame-throw.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = same-frame-throw.cns")
            .Replace("anim = robot.air", "anim = same-frame-throw.air"));
        File.WriteAllText(Path.Combine(folder, "same-frame-throw.air"),
            File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 8,-24,160,-1
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = -24
            p1facing = 1
            p2startx = 36
            p2facing = -1
            p3startx = -52
            p3facing = 1
            """);
        const string projectile = "type = Projectile\nprojid = 73\nprojanim = 1800\nprojremovetime = 12";
        foreach (var (first, hitType, keep, guard, shot, delay, oneFirstTick, firstDamage) in new[]
        {
            ("NT", "High", false, false, false, 0, true, 17),
            ("NA", "High", false, false, false, 0, false, 17),
            ("NT", "High", false, false, false, 1, true, 17),
            ("NT", "None", false, false, false, 0, false, 0),
            ("NT", "High", true, false, false, 0, false, 17),
            ("NT", "High", false, true, false, 0, true, 3),
            ("NT", "High", false, false, true, 0, true, 17),
            ("NA", "High", false, false, true, 0, false, 17),
        })
        {
            File.WriteAllText(Path.Combine(folder, "same-frame-throw.cns"), $"""
                [Statedef -3]
                [State -3, arm first contact on player one]
                type = ChangeState
                trigger1 = PlayerNo = 1 && RoundState = 2 && GameTime = 10
                value = 1800
                [State -3, arm the independently owned second contact]
                type = ChangeState
                trigger1 = PlayerNo = 3 && RoundState = 2 && GameTime = 10
                value = 1801

                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                ctrl = 0
                anim = 1800
                [State 1800, first contact]
                type = HitDef
                trigger1 = Time = 1
                attr = S, {first}
                hitflag = MAF
                {(guard ? "guardflag = M\nguard.dist = 140" : "")}
                ground.type = {hitType}
                ground.velocity = 0,0
                ground.hittime = 12
                guard.hittime = 12
                keepstate = {(keep ? 1 : 0)}
                damage = 17,3
                pausetime = 0,0
                guard.pausetime = 0,0
                unhittabletime = 0,0
                sparkno = -1
                guard.sparkno = -1
                hitsound = -1

                [Statedef 1801]
                type = S
                movetype = A
                physics = N
                ctrl = 0
                anim = {(shot ? 0 : 1800)}
                [State 1801, second distinct contact]
                {(shot ? projectile : "type = HitDef")}
                trigger1 = Time = {1 + delay}
                attr = S, {(shot ? "NP" : "NA")}
                hitflag = MAF
                ground.velocity = 0,0
                damage = 7,0
                pausetime = 0,0
                sparkno = -1
                hitsound = -1
                """);
            var match = new MatchSetup(probe, probe, stage, "reference/fight.def", "reference/config.ini")
                { Player1SimulPartners = [new(probe, 1)] }.Load(game).Start(783);
            var input = guard ? InputBits.Right : InputBits.None;
            for (int tick = 0; tick < 7; tick++) match.Step(new(tick, InputBits.None, input));
            var restored = match.CaptureSnapshot().Restore();
            Check(match);
            Check(restored);

            void Check(FightingMatch session)
            {
                var firstTick = session.Step(new(7, InputBits.None, input));
                var nextTick = session.Step(new(8, InputBits.None, input));
                var damageApplied = session.Step(new(9, InputBits.None, input));
                int? projectileId = shot ? 73 : null;
                int firstCount = oneFirstTick ? 1 : 2;
                // A rejected same-tick attempt must neither add damage nor spend the second attack.
                if (firstTick.Contacts.Count != firstCount ||
                    firstTick.Contacts.FirstOrDefault() is not { Attacker: 1, Target: 2 } one || one.Guarded != guard ||
                    !oneFirstTick && (firstTick.Contacts[1] is not { Attacker: 3, Target: 2 } two || two.ProjectileId != projectileId) ||
                    oneFirstTick && (nextTick.Contacts is not [{ Attacker: 3, Target: 2 } later] || later.ProjectileId != projectileId) ||
                    !oneFirstTick && nextTick.Contacts.Count != 0 ||
                    nextTick.Player2.Life != 130 - firstDamage - (oneFirstTick ? 0 : 7) ||
                    damageApplied.Player2.Life != 130 - firstDamage - 7)
                    throw new InvalidOperationException($"Same-frame throw first={first}/{hitType} keep={keep} guard={guard} shot={shot} delay={delay}, " +
                        $"contacts {Describe(firstTick)} -> {Describe(nextTick)}, life {nextTick.Player2.Life} -> {damageApplied.Player2.Life}.");
            }
        }
        ForeignCollisionOriginChecks.Run(game, fighter);
        Console.WriteLine("PASS a positively received throw blocks only later contacts in its collision pass, without spending a partner strike or projectile");
    }

    private static string Describe(CombatFrame frame) => string.Join(",",
        frame.Contacts.Select(hit => $"{hit.Attacker}->{hit.Target}/{hit.ProjectileId}/{hit.Guarded}"));
}
