using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HitVarContactChecks
{
    internal static void Run(string game, string fighter)
    {
        string dir = Path.Combine(game, "chars/hit-confirm");
        const string probe = "chars/hit-confirm/contact-read.def";
        const string scaled = "chars/hit-confirm/contact-read-640.def";
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = contact-read.zss")
            .Replace("anim = robot.air", "anim = contact-read.air");
        File.WriteAllText(Path.Combine(game, probe), definition);
        File.WriteAllText(Path.Combine(game, scaled), definition.Replace("localcoord = 320,240", "localcoord = 640,480"));
        File.WriteAllText(Path.Combine(dir, "contact-read.air"), File.ReadAllText(Path.Combine(dir, "robot.air")) + "\n" + """
            [Begin Action 1831]
            Clsn1Default: 1
            Clsn1[0] = 8,-20,100,-1
            0,0,0,0,-1
            """);
        const string script = """
            [Statedef -4]
            if TeamSide = 1 && GameTime = 10 {
                StateTypeSet { movetype: A; }
                ChangeAnim { value: 1831; }
                HitDef {
                    attr: S, NA; hitflag: MAF; guardflag: H; damage: 11,3; priority: 6,Hit;
                    guard.dist: 140; animtype: Medium; air.animtype: Heavy; fall.animtype: Back;
                    ground.velocity: -1.5,0,3; air.velocity: -4,-5,6; down.velocity: -7,-8,9;
                    guard.velocity: -2,4,5; airguard.velocity: -10,-11,12;
                    pausetime: 0,0; ground.hittime: 7; air.hittime: 8; guard.hittime: 6;
                    givepower: 37,19; p2facing: -1; sparkno: -1; hitsound: -1; guardsound: -1;
                }
            }
            if TeamSide = 2 && GameTime >= 10 {
                DisplayToClipboard { text: "%d %d %d %d %d %d %d %d %d %d %d %d %v %v %v";
                    params: GetHitVar(ground.animtype), GetHitVar(air.animtype), GetHitVar(fall.animtype),
                        GetHitVar(hitcount), GetHitVar(priority), GetHitVar(facing),
                        (GetHitVar(guardflag) = M), (GetHitVar(guardflag) != A),
                        GetHitVar(power), GetHitVar(hitpower), GetHitVar(guardpower), Power,
                        GetHitVar(ground.velocity.x) * 2, GetHitVar(down.velocity.y), GetHitVar(airguard.velocity.z);
                }
            }
            if TeamSide = 1 && GameTime >= 10 {
                DisplayToClipboard { text: "%v %v %v";
                    params: (EnemyNear, GetHitVar(ground.velocity.x)) * 2,
                        (EnemyNear, GetHitVar(air.velocity.y)), (EnemyNear, GetHitVar(guard.velocity.z));
                }
            }
            """;

        foreach (bool guard in new[] { false, true })
        foreach (int scale in new[] { 1, 2 })
        {
            File.WriteAllText(Path.Combine(dir, "contact-read.zss"), guard
                ? script.Replace("[Statedef -4]", "[Statedef -4]\nif TeamSide = 2 { AssertSpecial { flag: autoguard; } }")
                : script);
            var match = MatchDefinition.Load(game, probe, scale == 1 ? probe : scaled,
                "stages/robot-duel.def", "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            for (int i = 0; i < 6; i++) match.Step(new(i, InputBits.None, InputBits.None));
            var contact = match.Step(new(6, InputBits.None, InputBits.None));
            if (contact.Contacts is not [{ Attacker: 1, Target: 2 } hit] || hit.Guarded != guard ||
                contact.Player2.DebugClipboard is not ["0 0 -1 0 0 0 0 1 0 0 0 0 0 0 0"])
                throw new InvalidOperationException($"Bad contact: {guard}/{scale}, {string.Join(",", contact.Contacts)} " +
                    string.Join(",", contact.Player2.DebugClipboard ?? []));
            var restored = match.CaptureSnapshot().Restore();
            foreach (var replay in new[] { match, restored })
            {
                string prefix = guard ? "1 2 3 0 6 0 1 1" : "1 2 3 1 6 -1 1 1";
                int payout = guard ? 19 : 37;
                string suffix = $"{3 * scale} {-8 * scale} {12 * scale}";
                var first = replay.Step(new(7, InputBits.None, InputBits.None));
                var second = replay.Step(new(8, InputBits.None, InputBits.None));
                if (first.Player1.DebugClipboard is not ["3 -5 5"] ||
                    first.Player2.DebugClipboard is not [var queued] || queued != $"{prefix} {payout} 37 19 0 {suffix}" ||
                    second.Player2.DebugClipboard is not [var paid] || paid != $"{prefix} 0 0 0 {payout} {suffix}")
                    throw new InvalidOperationException($"Bad script read: {guard}/{scale}: " +
                        $"{string.Join(",", first.Player1.DebugClipboard ?? [])} / " +
                        $"{string.Join(",", first.Player2.DebugClipboard ?? [])} / " +
                        string.Join(",", second.Player2.DebugClipboard ?? []));
            }
        }
        Console.WriteLine("PASS hit/guard reads preserve contact data, local scale, payout timing and rollback");
    }
}
