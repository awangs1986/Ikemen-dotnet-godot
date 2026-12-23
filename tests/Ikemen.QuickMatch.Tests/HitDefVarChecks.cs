using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class HitDefVarChecks
{
    internal static void Run(string game, string fighter)
    {
        const string attacker = "chars/hit-confirm/hitdef-var.def";
        const string other = "chars/hit-confirm/hitdef-var-other.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, fighter))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter));
        File.WriteAllText(Path.Combine(game, attacker), definition
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = hitdef-var.zss"));
        File.WriteAllText(Path.Combine(game, other), definition.Replace("localcoord = 320,240", "localcoord = 640,480"));
        string script = Path.Combine(folder, "hitdef-var.zss");
        File.WriteAllText(script, """
            [Statedef -4]
            if RoundState = 2 {
                Var(58) := Var(58) + 1;
                if Var(58) = 1 {
                    Var(51) := HitDefVar(priority);
                    ModifyHitDef { damage: 71,2; }
                    DisplayToClipboard { text: "%d %d %d %d %d %v %v %d %d"; params:
                        Var(51), HitDefVar(hitdamage), HitDefVar(p1stateno), HitDefVar(p2stateno),
                        HitDefVar(guard.pausetime), HitDefVar(down.velocity.x), HitDefVar(fall.xvelocity),
                        HitDefVar(hitflag) = M, HitDefVar(guardflag) = M; }
                }
                if Var(58) = 2 {
                    HitDef { attr: S,NA; id: 73; priority: 6,Hit; hitflag: HA+; guardflag: L;
                        damage: 41,9; pausetime: 4,6; hitsound: S5,2; guardsound: S7,3;
                        sparkno: S45; guard.sparkno: S46; sparkxy: 3.5,-4;
                        ground.velocity: -2.5,1,3; air.velocity: 4,-6,2;
                        guard.dist.width: 29,8; guard.dist.height: 21,10; guard.dist.depth: 15,11;
                        xaccel: 0.25; yaccel: 0.5; zaccel: -0.75;
                        fall.xvelocity: -1; fall.yvelocity: -2; fall.zvelocity: -3;
                        ground.cornerpush.veloff: -4; air.cornerpush.veloff: -5;
                        down.cornerpush.veloff: -6; guard.cornerpush.veloff: -7; airguard.cornerpush.veloff: -8; }
                }
                if Var(58) = 3 {
                    ModifyHitDef { damage: HitDefVar(hitdamage)+10,HitDefVar(hitdamage)+1;
                        pausetime: 8,9; ground.velocity: 7,8,9; }
                }
                if Var(58) = 2 || Var(58) = 3 {
                    DisplayToClipboard { text: "%d %d %d %d %d %d %d %d %d %d %d %.1f"; params:
                        HitDefVar(id), HitDefVar(priority), HitDefVar(hitdamage), HitDefVar(guarddamage),
                        HitDefVar(pausetime), HitDefVar(shaketime), HitDefVar(guard.pausetime), HitDefVar(guard.shaketime),
                        HitDefVar(hitflag) != A, HitDefVar(hitflag) = L+, HitDefVar(guardflag) = M, HitDefVar(ground.velocity.x); }
                }
                if Var(58) = 4 {
                    DisplayToClipboard { text: "%d %d %d %d %d %d %.1f %.1f %.0f %.0f %.0f %.0f %.0f %.0f"; params:
                        HitDefVar(hitsound.group), HitDefVar(hitsound.number), HitDefVar(guardsound.group),
                        HitDefVar(guardsound.number), HitDefVar(sparkno), HitDefVar(guard.sparkno),
                        HitDefVar(sparkx), HitDefVar(sparky), HitDefVar(guard.dist.width.front),
                        HitDefVar(guard.dist.width.back), HitDefVar(guard.dist.height.top),
                        HitDefVar(guard.dist.height.bottom), HitDefVar(guard.dist.depth.top), HitDefVar(guard.dist.depth.bottom); }
                }
                if Var(58) = 5 {
                    DisplayToClipboard { text: "%.0f %.0f %.0f %.0f %.0f %.0f %.0f %.0f %.1f %.0f %.0f %.0f %.0f %.0f"; params:
                        HitDefVar(ground.velocity.y), HitDefVar(ground.velocity.z),
                        HitDefVar(air.velocity.x), HitDefVar(air.velocity.y), HitDefVar(air.velocity.z),
                        HitDefVar(down.velocity.x), HitDefVar(down.velocity.y), HitDefVar(down.velocity.z),
                        HitDefVar(guard.velocity.x), HitDefVar(guard.velocity.y), HitDefVar(guard.velocity.z),
                        HitDefVar(airguard.velocity.x), HitDefVar(airguard.velocity.y), HitDefVar(airguard.velocity.z); }
                }
                if Var(58) = 6 {
                    DisplayToClipboard { text: "%.2f %.2f %.2f %.0f %.0f %.0f %.0f %.0f %.0f %.0f %.0f"; params:
                        HitDefVar(xaccel), HitDefVar(yaccel), HitDefVar(zaccel),
                        HitDefVar(fall.xvelocity), HitDefVar(fall.yvelocity), HitDefVar(fall.zvelocity),
                        HitDefVar(ground.cornerpush.veloff), HitDefVar(air.cornerpush.veloff),
                        HitDefVar(down.cornerpush.veloff), HitDefVar(guard.cornerpush.veloff), HitDefVar(airguard.cornerpush.veloff); }
                }
                if Var(58) = 7 {
                    HitDef { redirectid: (P2, ID); attr: S,NA; damage: 36,4; ground.velocity: 11,0; sparkxy: 3,7; }
                    DisplayToClipboard { text: "%d %d %.2f %.2f %v"; params:
                        HitDefVar(hitdamage), (P2, HitDefVar(hitdamage)), (P2, HitDefVar(ground.velocity.x)),
                        (P2, HitDefVar(sparky)), (PlayerID(999999), HitDefVar(priority)); }
                }
                if Var(58) = 8 { ChangeState { value: 8793; } }
                if Var(58) = 9 { ChangeState { value: 8794; } }
            }
            [Statedef 8793; type: S; movetype: I; physics: N; hitdefpersist: 1;]
            DisplayToClipboard { text: "keep %d %d"; params: HitDefVar(id), HitDefVar(hitdamage); }
            [Statedef 8794; type: S; movetype: I; physics: N;]
            DisplayToClipboard { text: "clear %d %d"; params: HitDefVar(id), HitDefVar(hitdamage); }
            """);
        MatchDefinition Load() => MatchDefinition.Load(game, attacker, other, "stages/robot-duel.def",
            "reference/fight.def", "reference/config.ini");
        var match = Load().Start(783);
        Check(match, "4 0 -1 -1 -2147483648 (Undefined) (Undefined) 1 0");
        Check(match, "73 6 41 9 4 6 4 6 0 1 1 -2.5");
        var saved = match.CaptureSnapshot();
        foreach (var session in new[] { match, saved.Restore() })
        {
            // Each expression sees preceding writes, but implicit guard and air defaults aren't re-finalized.
            Check(session, "73 6 51 52 8 9 4 6 0 1 1 7.0");
            Check(session, "5 2 7 3 45 46 3.5 -4.0 29 8 21 10 15 11");
            Check(session, "8 9 4 -6 2 4 -6 2 -2.5 0 3 6 -3 3");
            Check(session, "0.25 0.50 -0.75 -1 -2 -3 -4 -5 -6 -7 -8");
            Check(session, "51 36 5.50 3.50 (Undefined)");
            Check(session, "keep 73 51");
            Check(session, "clear 0 0");
        }
        // Guard ranges fold integer constants independently. A runtime expression keeps its fractions.
        File.WriteAllText(script, """
            [Statedef -4]
            if RoundState = 2 {
                Var(58) := Var(58) + 1;
                FVar(8) := 7.75;
                if Var(58) = 1 {
                    HitDef { attr: S,NA; guard.dist: 5.75,2.5; guard.dist.height: 9.5,-0.75;
                        guard.dist.depth: FVar(8),6.5; }
                }
                if Var(58) = 2 {
                    ModifyHitDef { guard.dist: 16,8; guard.dist.width: -0.75,-1.25;
                        guard.dist.height: FVar(8); guard.dist.depth: 2.75,FVar(8); }
                }
                DisplayToClipboard { text: "%.2f %.2f %.2f %.2f %.2f %.2f"; params:
                    HitDefVar(guard.dist.width.front), HitDefVar(guard.dist.width.back),
                    HitDefVar(guard.dist.height.top), HitDefVar(guard.dist.height.bottom),
                    HitDefVar(guard.dist.depth.top), HitDefVar(guard.dist.depth.bottom); }
            }
            """);
        var guard = Load().Start(783);
        Check(guard, "5.00 2.00 9.00 0.00 7.75 6.00");
        var guardSaved = guard.CaptureSnapshot();
        foreach (var session in new[] { guard, guardSaved.Restore() })
            Check(session, "0.00 8.00 7.75 0.00 2.00 7.75");
        foreach (var (expression, reason) in new[]
        {
            ("HitDefVar(damage)", "Invalid HitDefVar argument"),
            ("HitDefVar(hitflag)", "Expected HitDefVar hitflag comparison"),
            ("HitDefVar(guardflag) = Q", "Invalid HitDefVar flag")
        })
        {
            File.WriteAllText(script, $"[Statedef -4]\nVar(58) := {expression};\n");
            try
            {
                Load();
                throw new InvalidOperationException($"Accepted {expression}.");
            }
            catch (StateCompileException error) when (error.Message.Contains(reason, StringComparison.Ordinal))
            { }
        }
        Console.WriteLine("PASS HitDefVar observes live writes, typed resets, flags, redirection, inheritance and rollback");

        static void Check(FightingMatch session, string expected)
        {
            var actual = session.Step(new(session.NextFrame, default, default)).Player1.DebugClipboard?.SingleOrDefault();
            if (actual != expected)
                throw new InvalidOperationException($"HitDefVar step {session.NextFrame}: expected {expected}, got {actual}.");
        }
    }
}
