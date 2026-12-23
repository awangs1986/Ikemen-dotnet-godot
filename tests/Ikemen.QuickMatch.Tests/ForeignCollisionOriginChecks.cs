using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ForeignCollisionOriginChecks
{
    internal static void Run(string game, string fighter)
    {
        string folder = Path.Combine(game,"chars/hit-confirm");
        string def = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = stage43.cns").Replace("anim = robot.air", "anim = stage43.air");
        string baseAir = File.ReadAllText(Path.Combine(folder, "robot.air"));
        string body = File.ReadAllText(Path.Combine(folder, "body.cns"));
        const string stage = "stages/controlled43.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 320,240
            [PlayerInfo]
            p1startx = -24
            p1facing = 1
            p2startx = 36
            p2facing = -1
            """);
        // X=23 is the left edge when the wider victim is in P1's state.
        // The same actor outside the throw starts at X=27; its AIR scale is .5 in both.
        foreach (var (width, draw, end, top, connects) in new[]
        {
            (640, 8, 47, -40, true), (640, 8, 46, -40, false),
            (640, 8, 60, -6, true), (640, 8, 60, -5, false),
            (640, 0, 47, -40, false), (320, 8, 42, -40, true),
        })
        {
            File.WriteAllText(Path.Combine(folder, "stage43-p1.def"), def);
            File.WriteAllText(Path.Combine(folder, "stage43-p2.def"), def.Replace("body.cns", "stage43target.cns").Replace("320,240", $"{width},{width*3/4}"));
            File.WriteAllText(Path.Combine(folder, "stage43target.cns"), body.Replace("[Size]", $"[Size]\ndraw.offset = {draw}, {-draw*0.75f}"));
            File.WriteAllText(Path.Combine(folder, "stage43.air"), baseAir + "\n" +$"""
                [Begin Action 1800]
                Clsn1Default: 1
                Clsn1[0] = 8,-40,160,-1
                Clsn2Default: 1
                Clsn2[0] = -10,-24,10,0
                0,0,0,0,-1
                [Begin Action 1802]
                Clsn1Default: 1
                Clsn1[0] = 8,{top},{end},-1
                Clsn2Default: 1
                Clsn2[0] = -10,-24,10,0
                0,0,0,0,-1
                """);
            File.WriteAllText(Path.Combine(folder, "stage43.cns"), """
                [Statedef -3]
                [State -3, enter]
                type = ChangeState
                trigger1 = PlayerNo = 1 && RoundState = 2 && GameTime = 10
                value = 1800

                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                anim = 1800
                ctrl = 0
                [State 1800, capture]
                type = HitDef
                trigger1 = Time = 1
                attr = S, NT
                hitflag = MAF
                damage = 1,0
                pausetime = 0,0
                ground.hittime = 10
                ground.velocity = 0,0
                unhittabletime = 0,0
                sparkno = -1
                hitsound = -1
                p2stateno = 1810
                [State 1800, switch]
                type = ChangeAnim
                trigger1 = Time = 2
                value = 1802
                [State 1800, read]
                type = DisplayToClipboard
                trigger1 = 1
                text = "%d"
                params = ClsnOverlap(Clsn1, (P2, ID), Clsn2)
                [State 1800, secondary]
                type = HitDef
                trigger1 = Time = 4
                attr = S, NA
                hitflag = MAF
                damage = 7,0
                pausetime = 0,0
                ground.hittime = 10
                ground.velocity = 0,0
                unhittabletime = 0,0
                sparkno = -1
                hitsound = -1

                [Statedef 1810]
                type = S
                movetype = H
                physics = N
                anim = 0
                ctrl = 0
                velset = 0,0
                [State 1810, return]
                type = SelfState
                trigger1 = Time = 6
                value = 0
                ctrl = 1
                """);
            var defn = new MatchSetup("chars/hit-confirm/stage43-p1.def", "chars/hit-confirm/stage43-p2.def", stage,
                    "reference/fight.def", "reference/config.ini").Load(game);
            var match = defn.Start(783);
            for (int i = 0; i < 7; i++) match.Step(new(i, default, default));
            var capture = match.Step(new(7, default, default));
            var saved = match.CaptureSnapshot();
            if (capture.Contacts.Count != 1 || capture.Player2.State != 1810 || capture.Player2.LocalScale != 1)
                throw new Exception("Throw failed to transfer the defender into the attacker's state.");

            foreach (var branch in new[] { match, saved.Restore() })
            {
                for (int tick = 8; tick <= 10; tick++)
                {
                    CombatCollisionGeometry? checkedHurt = null;
                    var frame = branch.StepWithCollisionObservation(new(tick, default, default), null,
                        MatchRoundClockOrder.Direct, sample =>
                        {
                            if (sample.Boundary == CombatCollisionBoundary.HitCheck)
                                checkedHurt = sample.Actors.Single(a => a.Slot == 2).Hurt;
                        });
                    if (checkedHurt is not { } hurt || hurt.Transform.X != 36 - draw ||
                        hurt.Transform.Y != -0.75f * draw || hurt.Transform.ScaleX != 320f / width ||
                        frame.Player1.DebugClipboard is not [var read] || read != (connects ? "1" : "0") ||
                        frame.Contacts.Count != (tick == 10 && connects ? 1 : 0))
                        throw new Exception($"Foreign collision mismatch {width}/{draw}/{end}/{top} at tick {tick}.");
                }
                var next = branch.Step(new(11, default, default));
                if (next.Player2.Life != (connects ? 122 : 129))
                    throw new Exception("Second hit did not apply exactly once at the expected time.");
                if (!connects)
                    for (int tick = 12; tick <= 15; tick++) next = branch.Step(new(tick, default, default));
                if (next.Player2.LocalScale != 320f / width ||
                    next.Player2.CollisionTransform.X != 36 - draw * (320f / width))
                    throw new Exception("The defender did not recover the original collision origin.");
            }
        }
    }
}
