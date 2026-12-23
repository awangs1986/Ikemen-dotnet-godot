using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodHitPauseChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/stop.def";
        var definition = File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = stop.zss");
        File.WriteAllText(Path.Combine(game, actor), definition);

        FightingMatch Start(string script)
        {
            File.WriteAllText(Path.Combine(game, "chars/hit-confirm/stop.zss"), script);
            return (setup with { Player1 = actor, Player2 = actor }).Load(game).Start(783);
        }

        const string common = """
            [Statedef -4]
            if RoundState = 2 && GameTime = 6 {
                PosSet { x: 11 * (2 * TeamSide - 3); }
                if TeamSide = 1 {
                    Explod { id: 71; anim: 0; bindtime: 0; removetime: -1; vel: 1,0;
                        ignorehitpause: 0; pausemovetime: -1; supermovetime: -1; }
                    Explod { id: 72; anim: 0; bindtime: 0; removetime: -1; vel: 1,0;
                        ignorehitpause: 1; pausemovetime: -1; supermovetime: -1; }
                    Explod { id: 73; anim: 0; bindtime: 0; removetime: -1; vel: 1,0; ignorehitpause: 1; }
                }
            }

            """;
        var main = Start(common + """
            if TeamSide = 1 && GameTime = 7 { ChangeState { value: 200; ctrl: 0; } }
            """);
        // Earliest contact, last pause, first recovery. Neither the original
        // run nor a restored prefix may inherit a sample from another pass.
        Probe(main, (frame, t) =>
        {
            var held = frame.Explods.Single(e => e.Id == 71);
            var live = frame.Explods.Single(e => e.Id == 72);
            int age = t < 10 ? t - 6 : t <= 13 ? 4 : t - 9;
            int x = t < 10 ? t - 6 : t <= 13 ? 3 : t - 10;
            if (frame.Contacts.Count != (t == 9 ? 1 : 0) ||
                frame.Player1.ScriptStart?.HitPauseTime != (t is >= 10 and <= 12 ? 13 - t : 0) ||
                held.Age != age || held.Position.X != x || live.Age != t - 6 || live.Position.X != t - 6)
                throw new Exception($"Hit stop tick {t}: contact {frame.Contacts.Count} " +
                    $"pre {frame.Player1.ScriptStart?.HitPauseTime} post {frame.Player1.HitPauseTime}, " +
                    $"stopped {held.Position.X}@{held.Age}, live {live.Position.X}@{live.Age}.");
        });

        foreach (var timer in new[] { "Pause { time: 3; movetime: 0; }",
                                    "SuperPause { time: 3; movetime: 0; anim: -1; unhittable: 0; p2defmul: 1; }" })
        {
            var overlap = Start(common + $$"""
                if GameTime = 8 && TeamSide = 1 {
                    {{timer}}
                    ModifyPlayer { hitpausetime: 3; }
                }
                """);
            Probe(overlap, (frame, t) =>
            {
                var held = frame.Explods.Single(e => e.Id == 71);
                var live = frame.Explods.Single(e => e.Id == 72);
                var ordinary = frame.Explods.Single(e => e.Id == 73);
                // HitPause is authored by the owner during tick 8; a world
                // pause then suspends its countdown for ticks 9..11.
                int age = t < 8 ? t - 6 : t <= 14 ? 2 : t - 12;
                int simple = t < 9 ? t - 6 : t <= 12 ? 3 : t - 9;
                if (held.Age != age || live.Age != t - 6 || ordinary.Age != simple ||
                    frame.Player1.HitPauseTime != (t is >= 8 and <= 11 ? 2 : t == 12 ? 1 : 0))
                    throw new Exception($"{timer} tick {t}: post {frame.Player1.HitPauseTime}, " +
                        $"held {held.Age}, live {live.Age}, ordinary {ordinary.Age}.");
            });
        }

        var retired = Start("""
            [Statedef -4]
            if !IsHelper && GameTime = 6 && TeamSide = 1 {
                Helper { helpertype: player; id: 28; stateno: 1827; }
            }
            [Statedef 1827; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            if Time = 0 {
                Explod { id: 79; anim: 0; bindtime: 0; removetime: -1; vel: 1,0; ignorehitpause: 0; }
            }
            if GameTime = 8 { ModifyPlayer { hitpausetime: 9; } }
            ignoreHitPause if GameTime = 9 { DestroySelf { removeexplods: 0; } }
            """);
        Probe(retired, (frame, t) =>
        {
            var kept = frame.Explods.Single(e => e.Id == 79);
            int age = t <= 8 ? t - 6 : t - 7;
            if (kept.Age != age || (frame.Helpers?.Count ?? 0) != (t < 9 ? 1 : 0))
                throw new Exception($"Retired owner tick {t}: count {frame.Helpers?.Count ?? 0}, kept {kept.Age}.");
        });
        Console.WriteLine("PASS Explod owner action hitpause, overlapping pause, retired owners and restored boundaries");
    }

    private static void Probe(FightingMatch match, Action<CombatFrame, int> check)
    {
        var runs = new List<FightingMatch> { match };
        for (int t = 4; t <= 16; t++)
        {
            if (t is 6 or 8 or 9 or 10 or 12 or 13 or 14)
                runs.Add(match.CaptureSnapshot().Restore());
            foreach (var run in runs)
            {
                var frame = run.Step(new(run.NextFrame, default, default));
                if (frame.ScriptGameTime != t) throw new Exception($"Unexpected clock {frame.ScriptGameTime} at {t}.");
                if (t >= 6) check(frame, t);
            }
        }
    }
}
