using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodMotionChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/explod-motion.def";
        string source = File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = explod-motion.zss");
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/explod-motion.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Explod { id: 82; anim: 0; postype: p1; facing: -1; vfacing: -1; bindtime: 0;
                    removetime: -1; friction: 0.75,0.5,0.25; sprpriority: 7; layerno: -1; shadow: 12,34,56; }
                Explod { id: 83; anim: 0; postype: p1; removetime: -1; }
            }
            if InputTime(m) = 2 {
                ModifyExplod { id: 82; facing: 1; vfacing: 1; friction: 0.25,ExplodVar(82,0,friction x);
                    sprpriority: 8; ontop: 1; layerno: -3; shadow: 19; }
                ModifyExplod { id: 83; facing: -1; vfacing: -1; }
            }
            if InputTime(m) = 3 {
                ModifyExplod { id: 82; postype: p1; facing: 1; vfacing: 1; friction: 0.5; ontop: 0; }
                ModifyExplod { id: 83; postype: p1; facing: -1; vfacing: -1; }
            }
            if InputTime(m) = 4 {
                ModifyExplod { id: 82; layerno: 4; sprpriority: -6; ontop: 0; }
            }
            if InputTime(m) > 0 {
                DisplayToClipboard { text: "%d:%.2f:%.2f:%.2f:%d:%d";
                    params: ExplodVar(82,0,facing), ExplodVar(82,0,friction x), ExplodVar(82,0,friction y),
                        ExplodVar(82,0,friction z), ExplodVar(82,0,layerno), ExplodVar(82,0,sprpriority); }
            }
            """);
        foreach (bool modern in new[] { false, true })
        {
            File.WriteAllText(Path.Combine(game, actor),
                modern ? source.Replace("[Info]", "[Info]\nikemenversion = 1.0") : source);
            var match = (setup with { Player1 = actor }).Load(game).Start(783);
            int direction = modern ? 1 : -1;
            Check(match, "-1:0.75:0.50:0.25:-1:7", -1, 1, 12, false);
            Check(match, $"{direction}:0.25:0.75:0.00:-1:0", direction, -direction, 19, true);
            var saved = match.CaptureSnapshot();
            foreach (var run in new[] { match, saved.Restore() })
            {
                Check(run, $"{direction}:0.50:0.00:0.00:0:0", direction, -1, 19, false);
                Check(run, $"{direction}:0.50:0.00:0.00:1:-6", direction, -1, 19, false);
            }
        }
        CheckFrozenPrediction(game, setup);
        CheckZeroLifetime(game, setup);
        ExplodHitPauseChecks.Run(game, setup);
        Console.WriteLine("PASS ModifyExplod facing locks, grouped friction, draw layer, priority, shadow and restore");

        static void Check(FightingMatch match, string expected, int facing, int other, int red, bool onTop)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.M, default));
            var first = frame.Explods.Single(e => e.Id == 82);
            var second = frame.Explods.Single(e => e.Id == 83);
            if (frame.Player1.DebugClipboard is not [var text] || text != expected ||
                first.Facing != facing || first.VerticalFacing != facing || first.OnTop != onTop || first.InsertedOnTop ||
                first.ShadowColor != (red << 16 | 34 << 8 | 56) || second.Facing != other || second.VerticalFacing != other)
                throw new Exception($"Expected {expected}, other facing {other}, got " +
                    $"{frame.Player1.DebugClipboard?.FirstOrDefault()} / {first} / {second}.");
        }
    }

    private static void CheckZeroLifetime(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/zero-explod.def";
        var definition = File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = zero-explod.zss");
        File.WriteAllText(Path.Combine(game, actor), definition);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/zero-explod.zss"), """
            [Statedef -4]
            if GameTime = 6 {
                Explod { id: 771; anim: 0; removetime: 0; }
                Explod { id: 771; anim: 0; removetime: 1; }
                Explod { id: 772; anim: 0; removetime: 0; }
                ModifyExplod { id: 772; removetime: 2; }
                Explod { id: 773; anim: 0; removetime: 5; }
                ModifyExplod { id: 773; removetime: 0; }
            }
            if GameTime >= 6 {
                DisplayToClipboard { text: "%d:%d:%d";
                    params: NumExplod(771), NumExplod(772), NumExplod(773); }
            }
            """);
        var match = (setup with { Player1 = actor }).Load(game).Start(783);
        CombatFrame Step(FightingMatch run) => run.Step(new(run.NextFrame, default, default));
        Step(match);
        Step(match);
        var before = match.CaptureSnapshot();
        Verify(match);
        Verify(before.Restore());

        void Verify(FightingMatch run)
        {
            Check(run, 6, "2:1:1", [1, 2]);
            var after = run.CaptureSnapshot();
            foreach (var branch in new[] { run, after.Restore() })
            {
                Check(branch, 7, "1:1:0", [2]);
                Check(branch, 8, "0:1:0", []);
                Check(branch, 9, "0:0:0", []);
            }
        }

        void Check(FightingMatch run, int tick, string query, long[] instances)
        {
            var frame = Step(run);
            if (frame.ScriptGameTime != tick || frame.Player1.DebugClipboard is not [var text] ||
                text != query || !frame.Explods.Select(e => e.Instance).SequenceEqual(instances))
                throw new InvalidDataException($"Explod deadline at {tick}: " +
                    $"query={frame.Player1.DebugClipboard?.FirstOrDefault()} live={string.Join(',', frame.Explods.Select(e => e.Instance))}");
        }
    }

    private static void CheckFrozenPrediction(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/frozen-motion.def";
        var definition = File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = frozen-motion.zss");
        File.WriteAllText(Path.Combine(game, actor), definition);
        foreach (var pause in new[] { "Pause { time: 5; movetime: 5; }",
                                     "SuperPause { time: 5; movetime: 5; anim: -1; unhittable: 0; p2defmul: 1; }" })
        {
            File.WriteAllText(Path.Combine(game, "chars/hit-confirm/frozen-motion.zss"), $$"""
                [Statedef -4]
                if RoundState = 2 && GameTime = 6 {
                    Explod { id: 761; anim: 0; postype: p1; bindtime: 0; removetime: -1;
                        velocity: 2,-3,1; accel: 1,0.5,0.25; }
                    Explod { id: 762; anim: 0; postype: p1; bindtime: 0; removetime: -1;
                        velocity: 1,0; pausemovetime: -1; supermovetime: -1; }
                }
                if RoundState = 2 && GameTime = 7 {
                    {{pause}}
                }
                """);
            var match = (setup with { Player1 = actor }).Load(game).Start(783);
            CombatFrame Step(FightingMatch run) => run.Step(new(run.NextFrame, default, default));
            Step(match);
            Step(match);
            var spawn = Step(match).Explods.Single(e => e.Id == 761);
            var front = Step(match).Explods.Single(e => e.Id == 761);
            var anchor = new CombatVector(spawn.Position.X + 2, spawn.Position.Y - 3, spawn.Position.Z + 1);
            if (front.Position != anchor || front.Age != 1)
                throw new Exception($"Wrong pre-pause movement: {front.Position} vs {anchor}.");
            var before = match.CaptureSnapshot();
            foreach (var first in new[] { match, before.Restore() })
            {
                Verify(first, 8);
                var frozen = first.CaptureSnapshot();
                foreach (var run in new[] { first, frozen.Restore() })
                    for (int tick = 9; tick <= 14; tick++) Verify(run, tick);
            }

            void Verify(FightingMatch run, int tick)
            {
                var frame = Step(run);
                var halted = frame.Explods.Single(e => e.Id == 761);
                var live = frame.Explods.Single(e => e.Id == 762);
                // Prediction is discarded. Acceleration already applied on the
                // first two active ticks is not rewound, or spent while frozen.
                var expected = tick <= 13 ? anchor : new CombatVector(anchor.X + 4, anchor.Y - 2, anchor.Z + 1.5f);
                if (halted.Position != expected || halted.Age != (tick <= 13 ? 2 : 3) ||
                    halted.Instance != spawn.Instance || live.Age != tick - 6 || live.Position.X != spawn.Position.X + tick - 6)
                    throw new Exception($"Explod {pause} tick {tick}: got {halted.Position}@{halted.Age}, " +
                        $"expected {expected}; moving control {live.Position}@{live.Age}.");
            }
        }
        Console.WriteLine("PASS Explod Pause/SuperPause frozen prediction, acceleration and pre/mid-freeze snapshots");
    }
}
