using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ProjectileShaderArgumentBufferChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/arity-projectile.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = arity-projectile.zss"));
        string filters = string.Join(", ", new[] { "known_" }.Concat(Enumerable.Range(1, 24).Select(i => $"ignore{i:D2}_"))
            .Select(key => string.Concat('"', key, '"')));
        foreach (var (count, action) in new[] { (12, 0), (11, 0), (12, 99999) })
        {
            string name = $"arity-projectile-{count}-{action}.gob";
            string parameters = string.Join(' ', Enumerable.Range(0, count - 1).Select(i => $"shaderparam.p{i}: {i};"));
            File.WriteAllText(Path.Combine(folder, "arity-projectile.zss"), $$"""
                [Statedef -3]
                if RoundState = 2 && TeamSide = 2 && GameTime = 7 {
                    Map(exact_only) := 7;
                    Map(known_bonus) := 21;
                }
                if RoundState = 2 && TeamSide = 1 {
                    if GameTime = 8 {
                        Projectile {
                            {{parameters}}
                            shaderparam.p{{count - 1}}: (Var(31) := Var(30) + 7 + NumProjID(7));
                            redirectid: ID;
                            projid: (Var(30) := 5) + 2;
                            projanim: {{action}};
                            velocity: 3,0;
                            projremovetime: 30;
                            attr: S, NA;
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
            int expected = count == 12 ? 64 : 71;
            if (frame.Player1.Life != expected ||
                frame.Projectiles is not [{ Id: 7, Action: 0, Velocity.X: 3, Status: ProjectileStatus.Active }] ||
                !File.Exists(Path.Combine(folder, name)))
                throw new InvalidOperationException($"Projectile shader parameters {count}, action {action}: expected life {expected} and one active shot using action 0; got {frame.Player1.Life} and {frame.Projectiles.Count} shots.");
        }
        Console.WriteLine("PASS Projectile shader packets preserve live shots and invalid-animation fallback while matching scratch width");
    }
}
