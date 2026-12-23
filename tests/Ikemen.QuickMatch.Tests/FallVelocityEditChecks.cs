using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class FallVelocityEditChecks
{
    internal static void Run(string game, string fighter)
    {
        const string probe = "chars/hit-confirm/fall-velocity.def";
        const string scaled = "chars/hit-confirm/fall-velocity-640.def";
        string folder = Path.GetDirectoryName(Path.Combine(game, probe))!;
        string definition = File.ReadAllText(Path.Combine(game, fighter))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = fall-velocity.cns");
        File.WriteAllText(Path.Combine(game, probe), definition);
        File.WriteAllText(Path.Combine(game, scaled), definition.Replace("localcoord = 320,240", "localcoord = 640,480"));
        var standard = new CombatVector(0, -4.5f, 0);
        var mixedDefault = new CombatVector(0, -9, 0);
        var edited = new CombatVector(4, -6, 3);
        const string full = "fall.xvel = TeamSide * 2 + 2\nfall.yvel = -6\nfall.zvel = 3";
        foreach (var (redirect, fields, mixed, expected1, expected2) in new[]
        {
            ((string?)null, "", false, standard, standard),
            ("EnemyNear, ID", full, false, standard, edited),
            ("", full, false, edited, standard),
            ("EnemyNear, ID", "fall.yvel = -6", false, standard, new CombatVector(0, -6, 0)),
            ("98761", "fall.xvel = (Var(23) := 1)", false, standard, standard),
            ("EnemyNear, ID", full, true, standard, new CombatVector(8, -12, 6)),
            (null, "", true, standard, mixedDefault),
        })
        {
            string patch = redirect is null ? "" : $"""
                [State -3, edit target rebound]
                type = GetHitVarSet
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 10
                {(redirect.Length == 0 ? "" : $"redirectid = {redirect}")}
                {fields}
                """;
            File.WriteAllText(Path.Combine(folder, "fall-velocity.cns"), $"""
                [Statedef -3]
                [State -3, a nonattacking reaction]
                type = StateTypeSet
                trigger1 = RoundState = 2 && GameTime = 10
                movetype = H
                physics = N
                [State -3, vertical clearance]
                type = PosSet
                trigger1 = RoundState = 2 && GameTime = 10
                y = -30
                {patch}
                [State -3, apply authored rebound]
                type = HitFallVel
                trigger1 = RoundState = 2 && GameTime = 11
                [State -3, detect evaluation on a missing target]
                type = DisplayToClipboard
                trigger1 = RoundState = 2 && TeamSide = 1 && GameTime = 11
                text = "%d"
                params = Var(23)
                """);
            var match = MatchDefinition.Load(game, probe, mixed ? scaled : probe, "stages/robot-duel.def",
                "reference/fight.def", "reference/config.ini", matchWins: 1).Start(783);
            for (int i = 0; i < 6; i++) match.Step(new(i, InputBits.None, InputBits.None));
            var before = match.Step(new(6, InputBits.None, InputBits.None));
            var restored = match.CaptureSnapshot().Restore();
            Check(match);
            Check(restored);

            void Check(FightingMatch replay)
            {
                var after = replay.Step(new(7, InputBits.None, InputBits.None));
                if (after.Player1.DebugClipboard is not ["0"])
                    throw new InvalidOperationException("GetHitVarSet evaluated a rebound expression for a missing target.");
                CheckMotion(before.Player1, after.Player1, expected1);
                CheckMotion(before.Player2, after.Player2, expected2);
            }
            static void CheckMotion(FighterFrame before, FighterFrame after, CombatVector expected)
            {
                if (after.Velocity != expected || after.Position.X != before.Position.X + expected.X * after.Facing ||
                    after.Position.Y != before.Position.Y + expected.Y)
                    throw new InvalidOperationException($"GetHitVarSet rebound P{after.Slot}: velocity {after.Velocity}, expected {expected}, position {before.Position} -> {after.Position}.");
            }
        }
        Console.WriteLine("PASS GetHitVarSet rebound velocity preserves axes, coordinate scale and snapshot movement");
    }
}
