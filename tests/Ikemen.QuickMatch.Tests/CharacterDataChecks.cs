using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class CharacterDataChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/synchronized-save.def";
        var folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        var seedPath = Path.Combine(folder, "sync-original.gob");
        var newSave = Path.Combine(folder, "sync-candidate.gob");
        // Go encoding/gob output from the checked-in characterdata/gob_fixture.go seed command.
        byte[] seed = Convert.FromBase64String("AwQAAA7/gQQBAv+CAAEMAQgAACr/ggADCHNlbGVjdGVk/hxACXRhZ19ib251c/4EQAl1bnRvdWNoZWT+TkA=");
        File.WriteAllBytes(seedPath, seed);
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = synchronized-save.zss"));
        File.WriteAllText(Path.Combine(folder, "synchronized-save.zss"), """
            [Statedef -4]
            if RoundState = 2 && Map(sync_probe_done) = 0 {
                Map(selected) := 2;
                LoadFile { path: "sync-original.gob"; savedata: map; maps: "selected"; }
                LifeSet { value: 50 + Map(selected); }
                SaveFile { path: "sync-candidate.gob"; savedata: map; maps: "selected"; }
                SaveFile { path: "sync-original.gob"; savedata: map; maps: "selected"; }
                Map(sync_probe_done) := 1;
            }
            """);
        var definition = MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini", matchWins: 2);

        var local = definition.Start(783);
        var rollback = local.Fork();
        rollback.UseSynchronizedMatchInput(rollback: true);
        var restoredRollback = rollback.CaptureSnapshot().Restore();
        var replay = definition.Start(783, 0, 0, null, 0, default, synchronizedInput: true);
        CheckBlocked(replay, "synchronized start");
        CheckBlocked(rollback, "rollback branch of a local match");
        CheckBlocked(restoredRollback, "restored rollback snapshot");
        Console.WriteLine("PASS synchronized character save/load does not read state, create or replace saves");

        if (Play(local) != 57 || !File.Exists(newSave) || File.ReadAllBytes(seedPath).SequenceEqual(seed))
            throw new InvalidOperationException("Independent local match did not use its original file policy.");
        Console.WriteLine("PASS local branch still reads and writes character data after synchronized forks");
        ExplodShaderArgumentBufferChecks.Run(game, fighter);
        ControlPacketCheckpointChecks.Run(game, fighter);
        CheckInvalidRedirects();
        ProjectileShaderArgumentBufferChecks.Run(game, fighter);
        CheckSharedArgumentBuffer(game, fighter);
        CheckTextArgumentBuffer(game, fighter);
        AnimationPacketCheckpointChecks.Run(game, fighter);
        StateContinuationChecks.Run(game, fighter);
        RedirectedStateTransitionChecks.Run(game, fighter);
        SelfStateReadPlayerChecks.Run(game, fighter);
        StateTransitionPacketChecks.Run(game, fighter);
        SharedTransitionAirChecks.Run(game, fighter);
        CheckShaderArgumentBuffer(game, fighter);
        ModifyExplodShaderArgumentBufferChecks.Run(game, fighter);
        CheckVariablePacketFork(game, fighter);
        ModifyProjectileShaderArgumentBufferChecks.Run(game, fighter);

        void CheckInvalidRedirects()
        {
            const string badProbe = "chars/hit-confirm/invalid-file-target.def";
            string rejectedSave = Path.Combine(folder, "unreachable-save.gob");
            File.WriteAllBytes(seedPath, seed);
            File.WriteAllText(Path.Combine(game, badProbe), File.ReadAllText(Path.Combine(game, fighter))
                .Replace("st4 = round.cns", "st4 = round.cns\nst5 = invalid-file-target.zss"));
            File.WriteAllText(Path.Combine(folder, "invalid-file-target.zss"), """
                [Statedef -4]
                if RoundState = 2 && Map(redirect_checked) = 0 {
                    Map(selected) := 2;
                    LoadFile { redirectid: 9003; path: "sync-original.gob"; savedata: map; maps: "selected"; }
                    SaveFile { redirectid: 9004; path: "unreachable-save.gob"; savedata: map; maps: "selected"; }
                    LifeSet { value: 50 + Map(selected); }
                    Map(redirect_checked) := 1;
                }
                """);
            var bad = MatchDefinition.Load(game, badProbe, fighter, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 2);
            using var captured = new StringWriter();
            var output = Console.Out;
            int life;
            try
            {
                Console.SetOut(captured);
                life = Play(bad.Start(783));
            }
            finally { Console.SetOut(output); }

            if (life != 52 || File.Exists(rejectedSave) || !File.ReadAllBytes(seedPath).SequenceEqual(seed))
                throw new InvalidOperationException("Invalid file redirection changed role state or touched a save.");
            string[] lines = captured.ToString().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            if (lines.Count(line => line.Contains("invalid RedirectID for LoadFile: 9003", StringComparison.Ordinal)) != 1 ||
                lines.Count(line => line.Contains("invalid RedirectID for SaveFile: 9004", StringComparison.Ordinal)) != 1)
                throw new InvalidOperationException($"Invalid file targets were not diagnosed exactly once: {captured}");
            Console.WriteLine("PASS invalid character file redirects warn without touching the filesystem or role state");
        }

        void CheckBlocked(FightingMatch match, string mode)
        {
            int life = Play(match);
            if (life != 52 || File.Exists(newSave) || !File.ReadAllBytes(seedPath).SequenceEqual(seed)
                || Directory.EnumerateFiles(folder, ".ikemen-*.tmp").Any())
                throw new InvalidOperationException($"{mode}: synchronized save/load touched local state or files (life {life}).");
        }

        static int Play(FightingMatch match)
        {
            var frame = match.Step(new(0, InputBits.None, InputBits.None));
            for (int tick = 1; tick < 6; tick++)
                frame = match.Step(new(tick, InputBits.None, InputBits.None));
            return frame.Player1.Life;
        }
    }

    private static void CheckSharedArgumentBuffer(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/arity-other.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = arity-other.zss");
        File.WriteAllText(Path.Combine(game, probe), definition);
        string filters = string.Join(", ", new[] { "known_" }
            .Concat(Enumerable.Range(1, 24).Select(i => $"ignore{i:D2}_"))
            .Select(key => string.Concat('"', key, '"')));
        foreach (var (width, badRedirect, expected) in new[] { (25, false, 51), (24, false, 58), (0, true, 58), (0, false, 58) })
        {
            string name = $"arity-cross-{width}-{badRedirect}.gob";
            string warm = width > 0
                ? $$"""PrintToConsole { text: "other fighter arity {{string.Join(' ', Enumerable.Repeat("%d", width))}}"; params: {{string.Join(", ", Enumerable.Range(1, width))}} }"""
                : "";
            string bad = badRedirect
                ? $$"""SaveFile { redirectid: 9009; path: "arity-rejected.gob"; savedata: map; maps: "exact_only"; maps.include: {{filters}}; }"""
                : "";
            File.WriteAllText(Path.Combine(folder, "arity-other.zss"), $$"""
                [Statedef -3]
                if RoundState = 2 && TeamSide = 2 && GameTime = 8 {
                    Map(exact_only) := 7;
                    Map(known_bonus) := 21;
                    {{warm}}
                    {{bad}}
                }
                if RoundState = 2 && TeamSide = 1 && GameTime = 10 {
                    SaveFile { redirectid: (P2, ID); path: "{{name}}"; savedata: map; maps: "exact_only"; maps.include: {{filters}}; }
                }
                if RoundState = 2 && TeamSide = 1 && GameTime = 11 {
                    LoadFile { path: "{{name}}"; savedata: map; }
                    LifeSet { value: 50 + Map(exact_only) + (Map(known_bonus) = 21); }
                }
                """);
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            CombatFrame frame = match.Step(new(0, InputBits.None, InputBits.None));
            for (int i = 1; i < 12; i++) frame = match.Step(new(i, InputBits.None, InputBits.None));
            if (frame.Player1.Life != expected || !File.Exists(Path.Combine(folder, name)) ||
                File.Exists(Path.Combine(folder, "arity-rejected.gob")))
                throw new InvalidOperationException($"Shared argument buffer width {width}, invalid redirect {badRedirect}: " +
                    $"expected script readback life {expected}, got {frame.Player1.Life}.");
        }
        Console.WriteLine("PASS character data shares legal widths across fighters but not matches; narrow and invalid preheats stay cold");
    }

    private static void CheckTextArgumentBuffer(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/arity-text.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = arity-text.zss"));
        string filters = string.Join(", ", new[] { "known_" }.Concat(Enumerable.Range(1, 24).Select(i => $"ignore{i:D2}_"))
            .Select(key => string.Concat('"', key, '"')));
        // Keep all branches in one .NET process, with the populated match first.
        foreach (var (kind, width) in new[] { ("Text", 25), ("Text", 24), ("Text", 0), ("ModifyText", 25), ("ModifyText", 24) })
        {
            string name = $"arity-{kind.ToLowerInvariant()}-{width}.gob";
            bool modify = kind == "ModifyText";
            string template = width == 0 ? "literal" : string.Join(' ', Enumerable.Repeat("%d", width));
            string arguments = width == 0 ? "" :
                $"params: (Var(30) := Var(30) + 1), Var(31), {string.Join(", ", Enumerable.Range(3, width - 3))}, (Var(30) := Var(30) + 2);";
            File.WriteAllText(Path.Combine(folder, "arity-text.zss"), $$"""
                [Statedef -3]
                if RoundState = 2 && TeamSide = 2 && GameTime = 7 {
                    Map(exact_only) := 7;
                    Map(known_bonus) := 21;
                }
                if RoundState = 2 && TeamSide = 1 {
                    if GameTime = 7 && {{(modify ? 1 : 0)}} {
                        Text { id: 7; text: "initial"; removetime: -1; }
                    }
                    if GameTime = 8 {
                        {{kind}} {
                            {{(modify ? "redirectid: ID;" : "")}}
                            pos: (Var(32) := Var(30)), 12;
                            text: "{{template}}";
                            {{arguments}}
                            removetime: IfElse((Var(31) := Var(30)) = 7, -1, 2);
                            id: (Var(30) := 7);
                        }
                    }
                    if GameTime = 10 {
                        SaveFile { redirectid: (P2, ID); path: "{{name}}"; savedata: map; maps: "exact_only"; maps.include: {{filters}}; }
                    }
                    if GameTime = 11 {
                        LoadFile { path: "{{name}}"; savedata: map; }
                        LifeSet { value: 50 + Map(exact_only) + (Map(known_bonus) = 21); }
                    }
                }
                """);
            var match = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
                "reference/config.ini", matchWins: 1).Start(783);
            CombatFrame frame = match.Step(new(0, InputBits.None, InputBits.None));
            for (int i = 1; i < 12; i++) frame = match.Step(new(i, InputBits.None, InputBits.None));
            string expectedText = width == 0
                ? "literal"
                : string.Join(' ', new[] { 8, 7 }.Concat(Enumerable.Range(3, width - 3)).Append(10));
            if (frame.Texts is not [var rendered] || rendered.Text != expectedText ||
                rendered.X != (width == 0 ? 7 : 10) || rendered.Y != 12 ||
                frame.Player1.Life != (width == 25 ? 51 : 58) || !File.Exists(Path.Combine(folder, name)))
                throw new InvalidOperationException($"{kind} width {width}: wrong rendering/order or saved-file readback " +
                    $"(text {string.Join(", ", frame.Texts?.Select(item => item.Text) ?? [])}, life {frame.Player1.Life}).");
        }
        Console.WriteLine("PASS Text argument packets heat only their match while preserving formatting and expression order");
        Console.WriteLine("PASS ModifyText argument packets distinguish hot and cold while replacing the actual rendered text");
    }

    private static void CheckShaderArgumentBuffer(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/arity-shader.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = arity-shader.zss"));
        string filters = string.Join(", ", new[] { "known_" }.Concat(Enumerable.Range(1, 24).Select(i => $"ignore{i:D2}_"))
            .Select(key => string.Concat('"', key, '"')));
        foreach (var (count, target) in new[] { (12, "ID"), (11, "ID"), (12, "9009") })
        {
            string name = $"arity-shader-{count}-{target}.gob";
            string parameters = string.Join(' ', Enumerable.Range(1, count - 1).Select(i => $"shaderparam.p{i}: {i};"));
            File.WriteAllText(Path.Combine(folder, "arity-shader.zss"), $$"""
                [Statedef -3]
                if RoundState = 2 && TeamSide = 2 && GameTime = 7 {
                    Map(exact_only) := 7;
                    Map(known_bonus) := 21;
                }
                if RoundState = 2 && TeamSide = 1 {
                    if GameTime = 8 {
                        ShaderSet {
                            {{parameters}}
                            redirectid: {{target}};
                            shaderparam.p0: (Var(31) := Var(30) + 7);
                            time: (Var(30) := 5);
                            shader: "";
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
            int expected = target == "9009" ? 58 : count == 12 ? 63 : 70;
            if (frame.Player1.Life != expected || !File.Exists(Path.Combine(folder, name)))
                throw new InvalidOperationException($"ShaderSet parameter count {count}, target {target}: expected {expected}, got {frame.Player1.Life}.");
        }
        Console.WriteLine("PASS ShaderSet visits one count/index/value packet and does not preheat for invalid redirects");
    }

    private static void CheckVariablePacketFork(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/arity-varset.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = arity-varset.zss"));
        string filters = string.Join(", ", new[] { "known_" }.Concat(Enumerable.Range(1, 24).Select(i => $"ignore{i:D2}_"))
            .Select(key => string.Concat('"', key, '"')));
        string parameters = string.Join(' ', Enumerable.Range(0, 12).Select(i => $"shaderparam.p{i}: {i};"));
        File.WriteAllText(Path.Combine(folder, "arity-varset.zss"), $$"""
            [Statedef -3]
            if RoundState = 2 && TeamSide = 2 && GameTime = 7 {
                Map(exact_only) := 7;
                Map(known_bonus) := 21;
            }
            if RoundState = 2 && TeamSide = 1 {
                if GameTime = 8 {
                    ShaderSet { {{parameters}} }
                    VarSet { value: (Var(36) := Var(35) + 40); v: (Var(35) := 37); }
                }
                if InputTime(x) = 1 {
                    SaveFile { redirectid: (P2, ID); path: "arity-varset.gob"; savedata: map; maps: "exact_only"; maps.include: {{filters}}; }
                    LoadFile { path: "arity-varset.gob"; savedata: map; }
                    LifeSet { value: 50 + Map(exact_only) + (Map(known_bonus) = 21) +
                        2 * (Var(35) = 37 && Var(36) = 77 && Var(37) = 77); }
                }
            }
            """);
        var original = MatchDefinition.Load(game, probe, probe, "stages/robot-duel.def", "reference/fight.def",
            "reference/config.ini", matchWins: 1).Start(783);
        while (original.NextFrame < 9) original.Step(new(original.NextFrame, InputBits.None, InputBits.None));
        foreach (var (mode, match) in new[] { ("original", original), ("fork", original.Fork()), ("snapshot", original.CaptureSnapshot().Restore()) })
        {
            string path = Path.Combine(folder, "arity-varset.gob");
            if (File.Exists(path)) File.Delete(path);
            var frame = match.Step(new(match.NextFrame, InputBits.X, InputBits.None));
            if (frame.Player1.Life != 53 || !File.Exists(path))
                throw new InvalidOperationException($"Expected VarSet values and warm save in {mode}; got life {frame.Player1.Life}, written={File.Exists(path)}.");
        }
        Console.WriteLine("PASS VarSet preserves live scratch capacity and variables across ordinary fork and snapshot");
    }
}
