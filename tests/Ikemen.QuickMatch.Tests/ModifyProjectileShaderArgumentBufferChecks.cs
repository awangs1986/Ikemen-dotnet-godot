using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ModifyProjectileShaderArgumentBufferChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/arity-modifyprojectile.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = arity-modifyprojectile.zss"));
        string filters = string.Join(", ", new[] { "known_" }.Concat(Enumerable.Range(1, 24).Select(i => $"ignore{i:D2}_"))
            .Select(key => string.Concat('"', key, '"')));
        foreach (var (count, index) in new[] { (12, 1), (11, 1), (12, -1) })
        {
            string name = $"arity-modifyprojectile-{count}-{index}.gob";
            string parameters = string.Join(' ', Enumerable.Range(0, count - 1).Select(i => $"shaderparam.p{i}: {i};"));
            File.WriteAllText(Path.Combine(folder, "arity-modifyprojectile.zss"), $$"""
                [Statedef -3]
                if RoundState = 2 && TeamSide = 2 && GameTime = 7 {
                    Map(exact_only) := 7;
                    Map(known_bonus) := 21;
                }
                if RoundState = 2 && TeamSide = 1 {
                    if GameTime = 7 {
                        Projectile { projid: 7; projanim: 0; velocity: 1,0; projremovetime: 30; shaderparam.p15: 15; attr: S, NA; }
                        Projectile { projid: 7; projanim: 0; velocity: 2,0; projremovetime: 30; shaderparam.p15: 17; attr: S, NA; }
                    }
                    if GameTime = 8 {
                        ModifyProjectile {
                            {{parameters}}
                            shaderparam.p{{count - 1}}: (Var(31) := Var(31) + Floor(ProjVar(7, 1, vel x)));
                            redirectid: ID;
                            id: 7;
                            index: {{index}};
                            velocity: 6,0;
                        }
                    }
                    if GameTime = 10 {
                        SaveFile { redirectid: (P2, ID); path: "{{name}}"; savedata: map; maps: "exact_only"; maps.include: {{filters}}; }
                    }
                    if GameTime = 11 {
                        LoadFile { path: "{{name}}"; savedata: map; }
                        LifeSet { value: 50 + Map(exact_only) + Var(31) + (Map(known_bonus) = 21); }
                    }
                }
                """);
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            CombatFrame frame = match.Step(new(0, InputBits.None, InputBits.None));
            for (int i = 1; i < 12; i++) frame = match.Step(new(i, InputBits.None, InputBits.None));
            int expected = count == 12 ? 57 : 64;
            if (frame.Player1.Life != expected ||
                frame.Projectiles is not [{ Id: 7, Status: ProjectileStatus.Active } first, { Id: 7, Status: ProjectileStatus.Active, Velocity.X: 6 }] ||
                first.Velocity.X != (index == 1 ? 1 : 6) ||
                !File.Exists(Path.Combine(folder, name)))
                throw new InvalidOperationException($"ModifyProjectile shader parameters {count}, index {index}: expected life {expected} and correct active shots, got {frame.Player1.Life} and {frame.Projectiles.Count} shots.");
        }
        Console.WriteLine("PASS ModifyProjectile shader packet changes reach live selections after old fields and evaluate once");
    }
}
