using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodShaderArgumentBufferChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/arity-explod.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = arity-explod.zss"));
        string filters = string.Join(", ", new[] { "known_" }.Concat(Enumerable.Range(1, 24).Select(i => $"ignore{i:D2}_"))
            .Select(key => string.Concat('"', key, '"')));
        foreach (int count in new[] { 12, 11 })
        {
            string name = $"arity-explod-{count}.gob";
            string parameters = string.Join(' ', Enumerable.Range(0, count - 1).Select(i => $"shaderparam.p{i}: {i};"));
            File.WriteAllText(Path.Combine(folder, "arity-explod.zss"), $$"""
                [Statedef -3]
                if RoundState = 2 && TeamSide = 2 && GameTime = 7 {
                    Map(exact_only) := 7;
                    Map(known_bonus) := 21;
                }
                if RoundState = 2 && TeamSide = 1 {
                    if GameTime = 8 {
                        Explod {
                            {{parameters}}
                            shaderparam.p{{count - 1}}: (Var(31) := Var(30) + 7);
                            redirectid: ID;
                            id: (Var(30) := 5) + 2;
                            anim: 0;
                            removetime: -1;
                        }
                    }
                    if GameTime = 10 {
                        SaveFile { redirectid: (P2, ID); path: "{{name}}"; savedata: map; maps: "exact_only"; maps.include: {{filters}}; }
                    }
                    if GameTime = 11 {
                        LoadFile { path: "{{name}}"; savedata: map; }
                        LifeSet { value: 50 + Map(exact_only) + Var(31) + (Map(known_bonus) = 21) + 2 * NumExplod(7); }
                    }
                }
                """);
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            CombatFrame frame = match.Step(new(0, InputBits.None, InputBits.None));
            for (int i = 1; i < 12; i++) frame = match.Step(new(i, InputBits.None, InputBits.None));
            int expected = count == 12 ? 65 : 72;
            if (frame.Player1.Life != expected || frame.Explods.Count != 1 || !File.Exists(Path.Combine(folder, name)))
                throw new InvalidOperationException($"Explod shader parameters {count}: expected life {expected} and one Explod; got {frame.Player1.Life} and {frame.Explods.Count}.");
        }
        Console.WriteLine("PASS Explod evaluates high shader operands and heats exactly at the packed group boundary");
    }
}
