using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ControlPacketCheckpointChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/arity-control.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = arity-control.zss"));
        string filters = string.Join(", ", new[] { "known_" }.Concat(Enumerable.Range(1, 24).Select(i => $"ignore{i:D2}_"))
            .Select(key => string.Concat('"', key, '"')));
        string parameters = string.Join(' ', Enumerable.Range(0, 12).Select(i => $"shaderparam.p{i}: {i};"));
        foreach (var (mode, tail, life, control) in new[]
                 {
                     ("ctrl", "CtrlSet { value: 0; }", 58, false),
                     ("type", "StateTypeSet { statetype: C; movetype: A; physics: N; }", 64, false),
                     ("empty", "StateTypeSet {}", 51, false)
                 })
        {
            int initialControl = mode == "ctrl" ? 1 : 0;
            string name = $"arity-control-{mode}.gob";
            File.WriteAllText(Path.Combine(folder, "arity-control.zss"), $$"""
                [Statedef -3]
                if RoundState = 2 && TeamSide = 2 && Map(initialized) = 0 {
                    Map(initialized) := 1;
                    Map(exact_only) := 7;
                    Map(known_bonus) := 21;
                }
                if RoundState = 2 && TeamSide = 1 {
                    if InputTime(x) = 1 { ChangeState { value: 1822; } }
                    if InputTime(w) = 1 {
                        SaveState {}
                        ShaderSet { {{parameters}} }
                        {{tail}}
                    }
                    if InputTime(y) = 1 {
                        CtrlSet { value: {{initialControl}}; }
                        StateTypeSet { statetype: S; movetype: I; physics: N; }
                    }
                    if InputTime(m) = 1 { LoadState {} }
                    if InputTime(z) = 1 {
                        SaveFile { redirectid: (P2, ID); path: "{{name}}"; savedata: map; maps: "exact_only"; maps.include: {{filters}}; }
                        LoadFile { path: "{{name}}"; savedata: map; }
                        LifeSet { value: 50 + Map(exact_only) + (Map(known_bonus) = 21) +
                            2 * (StateType = C) + 4 * (MoveType = A); }
                    }
                }
                [Statedef 1822; type: S; movetype: I; physics: N; ctrl: {{initialControl}};]
                """);
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            var frame = match.Step(new(0, InputBits.None, InputBits.None));
            for (int i = 1; i < 12; i++)
            {
                var input = i switch { 2 => InputBits.X, 4 => InputBits.W, 6 => InputBits.Y, 8 => InputBits.M, 10 => InputBits.Z, _ => InputBits.None };
                frame = match.Step(new(i, input, InputBits.None));
            }
            if (frame.Player1.Life != life || frame.Player1.Control != control || frame.Player1.State != 1822 ||
                !File.Exists(Path.Combine(folder, name)))
                throw new InvalidOperationException($"Checkpoint {mode}: life={frame.Player1.Life}, ctrl={frame.Player1.Control}, state={frame.Player1.State}; expected {life}, {control}, 1822.");
        }
        Console.WriteLine("PASS CtrlSet and StateTypeSet restore control, state and visited packet width through real checkpoints");
    }
}
