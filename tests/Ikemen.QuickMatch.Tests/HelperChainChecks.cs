using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class HelperChainChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/helper-chain.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = helper-chain.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/helper-chain.zss"), """
            [StateDef -4]
            if !IsHelper {
                if InputTime(m) = 1 {
                    Helper { id: 71; stateno: 8871; }
                    Helper { id: 72; stateno: 8871; }
                    Var(28) := (Helper(71),ID);
                }
                if InputTime(m) = 2 {
                    DestroySelf { redirectid: Var(28); }
                }
                if InputTime(m) = 4 {
                    Helper { id: 71; stateno: 8871; }
                }
                if InputTime(m) > 0 {
                    DisplayToClipboard { text: "%d:%d:%d:%d:%d:%d:%d:%d"; params:
                        NumHelper(71), PlayerIDExist(Var(28)), HelperIndexExist(2),
                        (HelperIndex(1),ID) = Var(28), (HelperIndex(1),HelperVar(id)),
                        (HelperIndex(1),IsHelper(71)), (HelperIndex(1),IsHelper(71,0)),
                        (Helper(0),HelperVar(id)); }
                }
            }
            [StateDef 8871; type: S; movetype: I; physics: N; anim: 0; ctrl: 0;]
            PlayerPush { value: 0; }
            """);
        var match = (setup with { Player1 = actor }).Load(game).Start(783);
        var first = Step(match, "1:1:1:1:71:1:1:71");
        int old = first.Single(h => h.HelperId == 71).Id;
        int survivor = first.Single(h => h.HelperId == 72).Id;
        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
        {
            // The controller still sees chain index 1, but the published
            // fighter sample is taken after pruning.
            var removed = Step(run, "0:0:1:1:71:1:0:72");
            if (removed.Count != 1 || removed[0].Id != survivor)
                throw new Exception("Destroyed helper leaked into the sampled fighter list.");
            var pruned = Step(run, "0:0:0:0:72:0:0:72");
            if (pruned.Single().Id != survivor) throw new Exception("Pruning replaced the survivor.");
            var recreated = Step(run, "1:0:1:0:72:0:0:72");
            if (recreated.Count != 2 || recreated[0].Id != survivor || recreated[1].Id == old || recreated[1].HelperId != 71)
                throw new Exception("Respawning a helper reused its old identity or creation position.");
        }
        Console.WriteLine("PASS HelperIndex follows creation order through DestroySelf, prune, recreation and snapshot");

        static IReadOnlyList<HelperFrame> Step(FightingMatch run, string expected)
        {
            var frame = run.Step(new(run.NextFrame, InputBits.M, default));
            if (frame.Player1.DebugClipboard is not [var actual] || actual != expected || frame.Helpers is null)
                throw new Exception($"Expected chain {expected}, got {frame.Player1.DebugClipboard?.FirstOrDefault()}.");
            return frame.Helpers;
        }
    }
}
