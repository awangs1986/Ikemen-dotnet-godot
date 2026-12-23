using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class StateTransitionPacketChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/state-packet.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = state-packet.zss"));
        string filters = string.Join(", ", new[] { "known_" }.Concat(Enumerable.Range(1, 24).Select(i => $"ignore{i:D2}_"))
            .Select(key => string.Concat('"', key, '"')));
        string parameters = string.Join(' ', Enumerable.Range(0, 12).Select(i => $"shaderparam.p{i}: {i};"));
        foreach (var (name, transition, destination, read, wide, cold) in new[]
        {
            ("wide", "ChangeState", "", "", true, true),
            ("retained", "ChangeState", "", "", false, false),
            ("ignored", "ChangeState", "", "readplayerid: (Var(41) := 9009);", false, true),
            ("self-read", "SelfState", "", "readplayerid: (Var(41) := 9009);", false, true),
            ("defined", "ChangeState", "[Statedef 1829; type: S; movetype: I; physics: N;]", "", false, true),
            ("defined-anim", "ChangeState", "[Statedef 1829; type: S; movetype: I; physics: N; anim: 20;]", "", false, false),
        })
        {
            string saveName = $"state-packet-{name}.gob";
            int readMarker = transition == "SelfState" ? 9009 : 0;
            string selectedFilters = wide ? filters : "\"known_\", \"ignore01_\"";
            File.WriteAllText(Path.Combine(folder, "state-packet.zss"), $$"""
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
                        {{transition}} { value: 1829; anim: 20; {{read}} }
                    }
                    if InputTime(y) = 1 { ChangeAnim { value: 0; } Var(41) := 91; }
                    if InputTime(m) = 1 { LoadState {} }
                    if InputTime(z) = 1 {
                        SaveFile { redirectid: (P2, ID); path: "{{saveName}}"; savedata: map; maps: "exact_only"; maps.include: {{selectedFilters}}; }
                        LoadFile { path: "{{saveName}}"; savedata: map; }
                        LifeSet { value: 50 + Map(exact_only) + (Map(known_bonus) = 21) +
                            2 * (Var(41) = {{readMarker}}); }
                    }
                }
                [Statedef 1822; anim: 0; type: S; movetype: I; physics: N; ctrl: 0;]
                {{destination}}
                """);
            var original = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            CombatFrame frame = original.Step(new(0, InputBits.None, InputBits.None));
            for (int i = 1; i <= 4; i++)
                frame = original.Step(new(i, i == 2 ? InputBits.X : i == 4 ? InputBits.W : InputBits.None, InputBits.None));
            if (frame.Player1 is not { State: 1829, Action: 20 })
                throw new InvalidOperationException($"{name} did not change the live action in the checkpoint request frame.");
            foreach (var (match, load) in new[] { (original, true), (original.Fork(), false), (original.CaptureSnapshot().Restore(), false) })
            {
                string path = Path.Combine(folder, saveName);
                if (File.Exists(path)) File.Delete(path);
                for (int i = 5; i < 12; i++)
                {
                    var input = i switch { 6 => InputBits.Y, 8 when load => InputBits.M, 10 => InputBits.Z, _ => InputBits.None };
                    frame = match.Step(new(i, input, InputBits.None));
                }
                if (frame.Player1.Life != (load ? (cold ? 60 : 53) : 51) || frame.Player1.Action != (load ? 20 : 0) ||
                    !File.Exists(path))
                    throw new InvalidOperationException($"{name}, script restore {load}: wrong action or live/compact save state, life={frame.Player1.Life}, anim={frame.Player1.Action}.");
            }
        }
        Console.WriteLine("PASS state-transition packets preserve real entry, ignored reads and checkpoint Gob, without narrowing ordinary forks");
    }
}
