using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodTimerChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/explod-clock.def";
        const string target = "chars/hit-confirm/explod-clock-target.def";
        string source = File.ReadAllText(Path.Combine(game, setup.Player1));
        string modern = source.Replace("[Info]", "[Info]\nikemenversion = 1.0");
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/explod-clock.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Explod { id: 80; anim: 0; removetime: -1; supermove: 1; }
                Explod { id: 81; anim: 0; removetime: -1; }
                Explod { id: 82; anim: 0; removetime: -1; supermove: 1; }
                Explod { id: 83; anim: 0; removetime: -1; supermove: 1; }
                Explod { id: 84; anim: 0; removetime: -1; }
                Explod { redirectid: (P2, ID); id: 85; anim: 0; removetime: -1; }
            }
            if InputTime(m) = 2 {
                Explod { id: 80; anim: 0; removetime: -1; supermove: 1; }
            }
            if InputTime(m) = 3 {
                Var(28) := 0;
                ModifyExplod { id: 80; removetime: (Var(28) := Var(28) + 2);
                    pausemovetime: ExplodVar(80, 0, bindtime) + 1; bindtime: 2; ignorehitpause: 0; }
                ModifyExplod { id: 81; bindtime: 0; removetime: -1; pausemovetime: -1; supermove: 1; }
                ModifyExplod { id: 82; supermovetime: 2; supermove: 1; }
                ModifyExplod { id: 84; removeonchangestate: 1; }
                ModifyExplod { redirectid: (P2, ID); id: 85; removetime: 2; }
                ModifyExplod { id: 999; bindtime: (Var(28) := 99); }
                DisplayToClipboard { text: "%d:%d:%d:%d:%d:%d:%d:%d:%d:%d:%d";
                    params: ExplodVar(80, 0, time), ExplodVar(80, 0, bindtime), ExplodVar(80, 0, removetime),
                        ExplodVar(80, 1, removetime), ExplodVar(80, 0, pausemovetime), ExplodVar(80, 0, ignorehitpause),
                        ExplodVar(81, 0, bindtime), ExplodVar(81, 0, removetime), ExplodVar(81, 0, pausemovetime),
                        (P2, ExplodVar(85, 0, removetime)), Var(28); }
                SuperPause { time: 5; movetime: 0; anim: -1; unhittable: 0; p2defmul: 1; }
                ChangeState { value: 0; ctrl: 1; }
            }
            """);

        foreach (bool ikemen in new[] { true, false })
        {
            // The opposite version on P2 distinguishes the recipient's timer rules from the caller's.
            File.WriteAllText(Path.Combine(game, actor), (ikemen ? modern : source)
                .Replace("st4 = round.cns", "st4 = round.cns\nst5 = explod-clock.zss"));
            File.WriteAllText(Path.Combine(game, target), ikemen ? source : modern);
            var match = (setup with { Player1 = actor, Player2 = target }).Load(game).Start(783);
            Step(match);
            Step(match);
            var changed = Step(match);
            string expected = ikemen ? "2:4:4:3:7:0:0:-1:-1:2:2" : "2:2:2:2:3:0:0:-1:-1:4:2";
            if (changed.Player1.DebugClipboard is not [var actual] || actual != expected ||
                changed.Explods.Any(e => e.Id == 84) || changed.Explods.Count(e => e.Id == 80) != (ikemen ? 2 : 1))
                throw new Exception($"Wrong ModifyExplod deadlines/state removal (Ikemen={ikemen}): " +
                    $"{string.Join(", ", changed.Player1.DebugClipboard ?? [])}; {Rows(changed)}");
            var snapshot = match.CaptureSnapshot();
            foreach (var run in new[] { match, snapshot.Restore() })
            {
                for (int tick = 3; tick <= 6; tick++)
                {
                    var frame = Step(run);
                    if (frame.Explods.Count(e => e.Id == 80) != (ikemen && tick == 3 ? 2 : 0) ||
                        frame.Explods.Single(e => e.Id == 81).Age != tick ||
                        frame.Explods.Single(e => e.Id == 82).Age != Math.Min(tick, ikemen ? 4 : 3) ||
                        frame.Explods.Single(e => e.Id == 83).Age != tick)
                        throw new Exception($"Wrong Explod lifetime or SuperPause at {tick} (Ikemen={ikemen}): {Rows(frame)}");
                }
            }
        }
        Console.WriteLine("PASS ModifyExplod per-age timers, versioned redirect, state removal, SuperPause and snapshot");

        static CombatFrame Step(FightingMatch match) => match.Step(new(match.NextFrame, InputBits.M, default));
        static string Rows(CombatFrame frame) => string.Join(", ", frame.Explods.Select(e => $"{e.Id}@{e.Age}"));
    }
}
