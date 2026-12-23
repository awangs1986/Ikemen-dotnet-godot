using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class HitVarAirAttrChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/hitvar-air-attr.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitvar-air-attr.cns")
            .Replace("anim = robot.air", "anim = hitvar-air-attr.air")
            .Replace("cns = body.cns", "cns = hitvar-air-attr-body.cns");
        File.WriteAllText(Path.Combine(game, probe), definition);
        File.WriteAllText(Path.Combine(folder, "hitvar-air-attr-body.cns"), File.ReadAllText(Path.Combine(folder, "body.cns")) + "\n" + """
            [Constants]
            default.lifetoredlifemul = .75
            super.lifetoredlifemul = .25
            """);
        File.WriteAllText(Path.Combine(folder, "hitvar-air-attr.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + "\n" + """
            [Begin Action 1800]
            Clsn1Default: 1
            Clsn1[0] = 8,-24,120,-1
            0,0,0,0,-1
            [Begin Action 1824]
            0,0,0,0,-1
            [Begin Action 1825]
            0,0,0,0,-1
            """);
        string script = Path.Combine(folder, "hitvar-air-attr.cns");
        int? defaultRedLife = null;
        foreach (var (attr, air, stands, crouches, projectile, normal) in new[]
        {
            ((string?)null, 2, 0, 0, 0, 1),
            ("", -6, 0, 0, 0, 0),
            ("SC!, HA", 2, 0, 0, 0, 0),
            ("sC, hA, nP", 2, 1, 1, 1, 0),
            ("SC, HAignored, NP", 2, 1, 1, 0, 0),
            ("SC, HA, xx, NP", 2, 1, 1, 0, 0),
        })
        {
            File.WriteAllText(script, $"""
                [Statedef -3]
                [State -3, acquire a real target first]
                type = ChangeState
                trigger1 = TeamSide = 1 && RoundState = 2 && GameTime = 10
                value = 1800
                [State -3, rewrite received reaction and attr without rewriting original hit]
                type = GetHitVarSet
                trigger1 = TeamSide = 1 && GameTime = 12
                redirectid = EnemyNear, ID
                {(attr is null ? "" : "attr = " + attr)}
                animtype = (EnemyNear, GetHitVar(airtype)) + 2
                airtype = {air}
                [State -3, existing attribution consumer chooses the defender's red life multiplier]
                type = TargetLifeAdd
                trigger1 = TeamSide = 1 && GameTime = 12
                value = -20
                redlife = 1
                absolute = 1
                [State -3, read stance overlap]
                type = VarSet
                triggerall = TeamSide = 2 && GameTime = 12
                trigger1 = GetHitVar(attr) = S, HA
                v = 20
                value = 1
                [State -3, read the second stance overlap]
                type = VarSet
                triggerall = TeamSide = 2 && GameTime = 12
                trigger1 = GetHitVar(attr) = C, HA
                v = 21
                value = 1
                [State -3, read the second attack overlap]
                type = VarSet
                triggerall = TeamSide = 2 && GameTime = 12
                trigger1 = GetHitVar(attr) = S, NP
                v = 22
                value = 1
                [State -3, read the original attack category]
                type = VarSet
                triggerall = TeamSide = 2 && GameTime = 12
                trigger1 = GetHitVar(attr) = S, NA
                v = 23
                value = 1
                [State -3, let the scripted air reaction consume the stored fields]
                type = ChangeState
                trigger1 = TeamSide = 2 && GameTime = 12
                value = 1801

                [Statedef 1801]
                type = A
                movetype = H
                physics = N
                ctrl = 0
                [State 1801, choose an AIR animation from edited airtype]
                type = ChangeAnim
                trigger1 = Time = 0
                value = IfElse(GetHitVar(airtype) = 2, 1824, 1825)
                [State 1801, observe the original current type separately]
                type = DisplayToClipboard
                trigger1 = Time = 0
                text = "%d %d %d %d %d %d %d"
                params = GetHitVar(airtype), GetHitVar(animtype), GetHitVar(type), Var(20), Var(21), Var(22), Var(23)

                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                anim = 1800
                ctrl = 0
                [State 1800, normal contact]
                type = HitDef
                trigger1 = Time = 1
                attr = S, NA
                hitflag = MAF
                ground.type = High
                air.type = High
                damage = 17,0
                ground.hittime = 18
                pausetime = 0,0
                sparkno = -1
                hitsound = -1
                """);

            var setup = new MatchSetup(probe, probe, "stages/robot-duel.def", "reference/fight.def", "reference/config.ini")
                { RedLife = true };
            var match = setup.Load(game).Start(783);
            for (int tick = 0; tick < 7; tick++) match.Step(new(tick, InputBits.None, InputBits.None));
            var contact = match.Step(new(7, InputBits.None, InputBits.None));
            if (contact.Contacts is not [{ Attacker: 1, Target: 2, Guarded: false }])
                throw new InvalidOperationException("The received attribute fixture did not land the normal strike.");
            var restored = match.CaptureSnapshot().Restore();
            var next = match.Step(new(8, InputBits.None, InputBits.None)).Player2;
            defaultRedLife ??= next.Hit.RedLife;
            Check(next);
            Check(restored.Step(new(8, InputBits.None, InputBits.None)).Player2);

            void Check(FighterFrame actual)
            {
                string expected = $"{air} {air + 2} 1 {stands} {crouches} {projectile} {normal}";
                if (actual.DebugClipboard is not [var row] || row != expected ||
                    actual.Action != (air == 2 ? 1824 : 1825) || actual.Life != 93 ||
                    actual.Hit.RedLife != defaultRedLife + (stands == 1 ? 10 : 0))
                    throw new InvalidOperationException($"Received attr '{attr}' expected {expected}; got " +
                        $"{string.Join(", ", actual.DebugClipboard ?? [])}, action {actual.Action}, " +
                        $"life {actual.Life}, red life {actual.Hit.RedLife}, base {defaultRedLife}.");
            }
        }

        string zss = Path.Combine(folder, "hitvar-air-attr.zss");
        CheckRejected("SX, HA", strict: false);
        CheckRejected("SC, HA, xx", strict: true);
        Console.WriteLine("PASS GetHitVarSet airtype and attr reach animation, attribute filters and target red-life damage without replacing the actual hit");

        void CheckRejected(string invalid, bool strict)
        {
            File.WriteAllText(Path.Combine(game, probe), strict
                ? definition.Replace("st5 = hitvar-air-attr.cns", "st5 = hitvar-air-attr.zss")
                : definition);
            if (strict) File.WriteAllText(zss, $$"""
                [Statedef -4]
                GetHitVarSet { attr: {{invalid}}; }
                """);
            else File.WriteAllText(script, $"""
                [Statedef -4]
                [State -4, bad posture letter]
                type = GetHitVarSet
                trigger1 = 1
                attr = {invalid}
                """);
            try
            {
                MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                    "reference/config.ini", matchWins: 1).Start(783);
                throw new InvalidOperationException($"Invalid attr '{invalid}' was accepted in {(strict ? "ZSS" : "CNS")}.");
            }
            catch (StateCompileException error) when (error.Diagnostic.Field == "attr" && error.Message.Contains("Invalid attr"))
            {
                // The native parser rejects the whole attribute on this specific error.
            }
        }
    }
}
