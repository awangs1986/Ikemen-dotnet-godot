using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitVarFrictionChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/received-friction.def";
        const string stage = "stages/received-friction.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = received-friction.cns");
        File.WriteAllText(Path.Combine(game, probe), definition);
        File.WriteAllText(Path.Combine(game, stage), File.ReadAllText(Path.Combine(game, "stages/robot-duel.def"))
            .Replace("[PlayerInfo]", "[PlayerInfo]\ntopbound = -120\nbotbound = 120"));

        const string both = "stand.friction = .5\ncrouch.friction = .25";
        foreach (var (physics, move, fields, redirect, side, factor, reads) in new[]
        {
            ('S', 'H', both, "", 1, .5f, "50 25 0"),
            ('C', 'H', both, "", 1, .25f, "50 25 0"),
            ('C', 'H', "crouch.friction = .25", "", 1, .82f, "85 25 0"),
            ('C', 'H', "stand.friction = .5", "", 1, float.NaN, "50 82 0"),
            ('S', 'I', both, "", 1, .85f, "50 25 0"),
            ('S', 'H', "stand.friction = 0", "", 1, 0f, "0 82 0"),
            ('S', 'H', both, "redirectid = EnemyNear, ID", 2, .5f, "50 25 0"),
            ('C', 'H', both, "redirectid = 98761", 2, .82f, "85 82 0"),
            ('S', 'H', "stand.friction = GetHitVar(crouch.friction) * 2\ncrouch.friction = .25\nslidetime = Floor(GetHitVar(stand.friction) * 100)", "", 1, .5f, "50 25 50"),
        })
        {
            File.WriteAllText(Path.Combine(folder, "received-friction.cns"), $"""
                [Statedef -3]
                [State -3, author friction before movement]
                type = GetHitVarSet
                trigger1 = RoundState = 2 && GameTime = 10 && TeamSide = 1
                {redirect}
                {fields}
                [State -3, enter reaction posture]
                type = ChangeState
                trigger1 = RoundState = 2 && GameTime = 11 && TeamSide = {side}
                value = 1801
                [Statedef 1801]
                type = {physics}
                movetype = {move}
                physics = {physics}
                ctrl = 0
                [State 1801, give the reaction X and Z velocity]
                type = VelSet
                trigger1 = Time = 0
                x = 8
                z = 4
                [State 1801, read script friction separately from physics]
                type = DisplayToClipboard
                trigger1 = Time = 0
                text = "%.0f %.0f %d"
                params = GetHitVar(stand.friction) * 100, GetHitVar(crouch.friction) * 100, GetHitVar(slidetime)
                """);
            var match = NewMatch(game, probe, stage);
            var before = Select(match.Step(new(6, InputBits.None, InputBits.None)));
            var restored = match.CaptureSnapshot().Restore();
            Check(match);
            Check(restored);

            FighterFrame Select(CombatFrame frame) => side == 2 ? frame.Player2 : frame.Player1;

            void Check(FightingMatch replay)
            {
                var after = Select(replay.Step(new(7, InputBits.None, InputBits.None)));
                if (after.DebugClipboard is not [var display] || display != reads ||
                    !Near(after.Position.X, before.Position.X + 8 * after.Facing) ||
                    !Near(after.Position.Z, before.Position.Z + 4) ||
                    !Near(after.Velocity.X, 8 * factor) || !Near(after.Velocity.Z, 4 * factor))
                    throw new InvalidOperationException($"GetHitVarSet {physics}/{move} ({fields}) gave position {before.Position} -> {after.Position}, velocity {after.Velocity}, clipboard {string.Join(", ", after.DebugClipboard ?? [])}; expected multiplier {factor} and readback {reads}.");
                if (float.IsNaN(factor)) return;
                var next = Select(replay.Step(new(8, InputBits.None, InputBits.None)));
                if (!Near(next.Position.X, after.Position.X + after.Velocity.X * next.Facing) ||
                    !Near(next.Position.Z, after.Position.Z + after.Velocity.Z))
                    throw new InvalidOperationException($"GetHitVarSet {physics}/{move} ({fields}) did not change movement on the next tick: {after.Position} -> {next.Position}.");
            }
        }

        CheckContactReset(game, probe, stage, folder, definition);
        CheckCornerPush(game, probe, stage, folder, definition);
        Console.WriteLine("PASS GetHitVarSet friction affects standing/crouching X/Z motion, resets on contact and survives snapshot replay");
    }

    private static FightingMatch NewMatch(string game, string probe, string stage)
    {
        var match = MatchDefinition.Load(game, probe, probe, stage, "reference/fight.def",
            "reference/config.ini", matchWins: 1).Start(783);
        for (int i = 0; i < 6; i++) match.Step(new(i, InputBits.None, InputBits.None));
        return match;
    }

    private static void CheckContactReset(string game, string probe, string stage, string folder, string definition)
    {
        File.WriteAllText(Path.Combine(game, probe), definition.Replace("anim = robot.air", "anim = received-friction.air"));
        File.WriteAllText(Path.Combine(folder, "received-friction.air"),
            File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 8,-24,120,0
            Clsn2Default: 1
            Clsn2[0] = -10,-24,10,0
            0,0,0,0,-1
            """);
        File.WriteAllText(Path.Combine(folder, "received-friction.cns"), """
            [Statedef -3]
            [State -3, author friction before a fresh hit]
            type = GetHitVarSet
            trigger1 = RoundState = 2 && TeamSide = 2 && GameTime = 10
            stand.friction = .5
            crouch.friction = .25
            [State -3, read the edited values and later the reset]
            type = DisplayToClipboard
            trigger1 = RoundState = 2 && TeamSide = 2
            text = "%.0f %.0f"
            params = Round(GetHitVar(stand.friction) * 100, 0), Round(GetHitVar(crouch.friction) * 100, 0)
            [State -3, start attack]
            type = ChangeState
            trigger1 = StateNo = 0 && RoundState = 2 && TeamSide = 1 && GameTime = 10
            value = 1800

            [Statedef 1800]
            type = S
            movetype = A
            physics = N
            anim = 1800
            ctrl = 0
            [State 1800, strike with unset friction]
            type = HitDef
            trigger1 = Time = 1
            attr = S, NA
            hitflag = MAF
            damage = 17,0
            pausetime = 0,0
            sparkno = -1
            hitsound = -1
            """);
        var match = NewMatch(game, probe, stage);
        var edited = match.Step(new(6, InputBits.None, InputBits.None));
        var contact = match.Step(new(7, InputBits.None, InputBits.None));
        var after = match.Step(new(8, InputBits.None, InputBits.None));
        if (edited.Player2.DebugClipboard is not ["50 25"] || contact.Contacts.Count != 1 ||
            after.Player2.Life != 113 || after.Player2.DebugClipboard is not ["85 82"])
            throw new InvalidOperationException($"A fresh hit must clear prior authored friction: contacts {contact.Contacts.Count}, life {after.Player2.Life}, clipboard {string.Join(", ", after.Player2.DebugClipboard ?? [])}.");
    }

    private static void CheckCornerPush(string game, string probe, string stage, string folder, string definition)
    {
        string animation = Path.Combine(folder, "received-friction.air");
        File.WriteAllText(animation, File.ReadAllText(animation).Replace("8,-24,120,0", "8,-24,195,0"));
        string stagePath = Path.Combine(game, stage);
        File.WriteAllText(stagePath, File.ReadAllText(stagePath)
            .Replace("boundleft = -160", "boundleft = 0").Replace("boundright = 160", "boundright = 0")
            .Replace("p1startx = -52", "p1startx = 0").Replace("p2startx = 52", "p2startx = 160")
            .Replace("screenleft = 15", "screenleft = 0").Replace("screenright = 15", "screenright = 0"));
        string statePath = Path.Combine(folder, "received-friction.cns");
        string source = File.ReadAllText(statePath)
            .Replace("[State -3, author friction before a fresh hit]", """
                [State -3, change the actual hit target's friction before corner push]
                type = GetHitVarSet
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 12
                redirectid = EnemyNear, ID
                stand.friction = .5
                crouch.friction = .25
                [State -3, read pending corner push each tick]
                type = DisplayToClipboard
                trigger1 = TeamSide = 1 && GameTime >= 12
                text = "%.3f"
                params = MoveHitVar(cornerpush.veloff)
                [State -3, author friction before a fresh hit]
                """)
            .Replace("damage = 17,0", "damage = 17,0\nground.velocity = -24, 0\nground.hittime = 12\nground.slidetime = 12\nground.cornerpush.veloff = -6");
        File.WriteAllText(statePath, source);
        foreach (var (modern, expectedPush) in new[] { (true, "-3.000"), (false, "-4.200") })
        {
            var variant = definition.Replace("anim = robot.air", "anim = received-friction.air");
            if (modern) variant = variant.Replace("[Info]", "[Info]\nikemenversion = 1.0");
            File.WriteAllText(Path.Combine(game, probe), variant);
            var match = NewMatch(game, probe, stage);
            match.Step(new(6, InputBits.None, InputBits.None));
            var contact = match.Step(new(7, InputBits.None, InputBits.None));
            var restore = match.CaptureSnapshot().Restore();
            Check(match);
            Check(restore);

            void Check(FightingMatch replay)
            {
                var firstPush = replay.Step(new(8, InputBits.None, InputBits.None));
                var secondPush = replay.Step(new(9, InputBits.None, InputBits.None));
                if (contact.Contacts.Count != 1 || firstPush.Player1.DebugClipboard is not ["-6.000"] ||
                    secondPush.Player1.DebugClipboard is not [var push] || push != expectedPush ||
                    !Near(firstPush.Player1.Position.X, contact.Player1.Position.X - 6))
                    throw new InvalidOperationException($"Corner push modern={modern}: contacts {contact.Contacts.Count}, " +
                        $"attacker {contact.Player1.Position.X} -> {firstPush.Player1.Position.X}, target {contact.Player2.Position.X}, " +
                        $"decay {string.Join(", ", firstPush.Player1.DebugClipboard ?? [])} -> {string.Join(", ", secondPush.Player1.DebugClipboard ?? [])}; expected {expectedPush}.");
            }
        }
        Console.WriteLine("PASS authored target friction changes actual modern corner push decay without changing legacy decay");
    }

    private static bool Near(float actual, float expected) => float.IsNaN(expected)
        ? float.IsNaN(actual) : Math.Abs(actual - expected) < .0001f;
}
