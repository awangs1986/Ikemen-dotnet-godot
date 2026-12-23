using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class SharedTransitionAirChecks
{
    internal static void Run(string game, string fighter)
    {
        var dir = Path.Combine(game, "chars/hit-confirm");
        var fight = Path.Combine(game, "reference");
        const string probe = "chars/hit-confirm/transition-fx.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, fighter))
            .Replace("cns = body.cns", "cns = transition-fx-body.cns")
            .Replace("st1 = body.cns", "st1 = transition-fx-body.cns")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = transition-fx.zss"));
        File.WriteAllText(Path.Combine(dir, "transition-fx-body.cns"), File.ReadAllText(Path.Combine(dir, "body.cns"))
            .Replace("xscale = 1", "xscale = 2").Replace("yscale = 1", "yscale = 3"));
        File.Copy(Path.Combine(dir, "robot.sff"), Path.Combine(fight, "transition-fx.sff"), true);
        File.WriteAllText(Path.Combine(fight, "transition-fx.air"), """
            [Begin Action 11]
            Clsn2Default: 1
            Clsn2[0] = -3,-7,9,1
            0,0,0,0,1
            0,1,0,0,2
            0,2,0,0,-1
            """);
        File.WriteAllText(Path.Combine(fight, "transition-fx.def"), File.ReadAllText(Path.Combine(fight, "fight.def"))
            .Replace("[Files]", "[Files]\nfightfx.air = transition-fx.air\nfightfx.sff = transition-fx.sff")
            + "\n[FightFx]\nscale = 1.5\n");

        foreach (string transition in new[] { "ChangeState", "SelfState" })
        {
            File.WriteAllText(Path.Combine(dir, "transition-fx.zss"), $$"""
                [Statedef -3]
                if GameTime = 6 {
                    ChangeState { value: 1822; }
                }
                if GameTime = 7 {
                    AfterImage { time: 20; length: 8; timegap: 1; framegap: 1; }
                }
                if GameTime = 8 {
                    {{transition}} { value: 1829; anim: f(Var(44) := 11); }
                }
                if GameTime = 9 {
                    LifeSet { value: 50 + (AnimPlayerNo = 0) + 2 * (SpritePlayerNo = 0) +
                        4 * InCustomAnim + 8 * AnimExist(20) + 16 * (Var(44) = 11); }
                }
                if GameTime = 10 {
                    {{transition}} { value: 1829; anim: f20; }
                }
                if GameTime = 12 { ChangeAnim { value: 0; } }
                [Statedef 1822; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
                [Statedef 1829; type: S; movetype: I; physics: N;]
                """);
            var definition = MatchDefinition.Load(game, probe, fighter, "stages/robot-duel.def", "reference/transition-fx.def",
                "reference/config.ini", matchWins: 1);
            var match = definition.Start(783);
            var frames = Enumerable.Range(0, 6).Select(_ => Step(match)).ToArray();
            var entered = frames[4];
            if (entered is not { State: 1829, Action: 11, FightFxArt: true, ForeignSpriteSlot: null, ForeignAnimationSlot: null } ||
                entered.CollisionTransform.ScaleX != 1 || entered.CollisionTransform.ScaleY != 1 ||
                entered.Presented?.Element is not { Group: 0 } || entered.SpriteStageScale != 1.5f ||
                frames[3].CollisionTransform.ScaleX != 2 || frames[3].CollisionTransform.ScaleY != 3 ||
                frames[5].Life != 81)
                throw new InvalidOperationException($"{transition} did not use real shared AIR, owner, or collision scale: {entered}.");
            var fork = match.CaptureSnapshot().Restore();
            foreach (var run in new[] { match, fork })
            {
                var absent = Step(run);
                if (absent is not { FightFxArt: true, Action: 11 })
                    throw new InvalidOperationException($"{transition} fell back to own action for missing f20.");
                Step(run);
                var reset = Step(run);
                if (reset is not { FightFxArt: false, Action: 0 } ||
                    reset.AfterImages?.Any(pose => pose is { FightFxArt: true, AnimationSlot: 0, Action: 11 }) != true)
                    throw new InvalidOperationException($"{transition} lost the shared FX afterimage on own action or snapshot.");
            }
        }
        Console.WriteLine("PASS default shared AIR state transitions preserve collision, owner sentinels and recorded FX trails through rollback");
    }

    private static FighterFrame Step(FightingMatch match) =>
        match.Step(new(match.NextFrame, InputBits.None, InputBits.None)).Player1;
}
