using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodPaletteChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/explod-palette.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = explod-palette.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/explod-palette.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Var(28) := 0;
                Explod { id: 84 + Var(28); anim: 0; removetime: -1;
                    remappal: (Var(28) := Var(28) + 1),2; }
                Explod { id: 86; anim: 0; ownpal: 1; removetime: -1; }
                Explod { id: 87; anim: 0; ownpal: 1; remappal: 1,2; removetime: -1; }
            }
            if InputTime(m) = 2 {
                RemapPal { source: -1,0; dest: 1,2; }
                ModifyExplod { id: 86; remappal: (Var(28) := 1),2; }
                ModifyExplod { id: 999; remappal: 1,(Var(28) := Var(28) + 1); sprpriority: (Var(28) := 99); }
            }
            if InputTime(m) = 3 {
                ModifyExplod { id: 86; remappal: 1,2; sprpriority: ExplodVar(86,0,drawpal.index); }
                ModifyExplod { id: 87; remappal: 8,999; sprpriority: -2; }
                ModifyExplod { id: 85; remappal: -1,0; sprpriority: -3; }
            }
            if InputTime(m) > 0 {
                DisplayToClipboard { text: "%d:%d %d:%d %d:%d %d"; params:
                    ExplodVar(85,0,drawpal.group), ExplodVar(85,0,drawpal.index),
                    ExplodVar(86,0,drawpal.group), ExplodVar(86,0,drawpal.index),
                    ExplodVar(87,0,drawpal.group), ExplodVar(87,0,drawpal.index), Var(28); }
            }
            """);
        var match = (setup with { Player1 = actor }).Load(game).Start(783);
        var initial = Step(match, "0:0 0:0 1:2 1");
        var forced = initial[2].PaletteRemap;
        if (forced is not { Indices.Count: > 0 } || initial[0].PaletteRemap is { Indices.Count: > 0 } ||
            initial[1].PaletteRemap is { Indices.Count: > 0 })
            throw new Exception("Spawn remap must force only ownpal effects with a valid destination.");

        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
        {
            var shared = Step(run, "1:2 0:0 1:2 2");
            if (!Equals(shared[0].PaletteRemap, forced) || shared[1].PaletteRemap is { Indices.Count: > 0 })
                throw new Exception("Owner edit leaked to ownpal, or a selector-only ModifyExplod applied.");
            var changed = Step(run, "1:2 1:2 1:2 2");
            if (changed[1].Priority != 2 || !Equals(changed[0].PaletteRemap, forced) ||
                !Equals(changed[2].PaletteRemap, forced) || changed[1].PaletteRemap is not { Indices.Count: > 0 })
                throw new Exception("Explod palette should be visible before evaluating the first payload.");
        }
        Console.WriteLine("PASS Explod shared/own remap, selector ordering, drawpal and snapshot");

        static ExplodFrame[] Step(FightingMatch match, string expected)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.M, default));
            var effects = frame.Explods.Where(e => e.Id is >= 85 and <= 87).OrderBy(e => e.Id).ToArray();
            if (effects.Length != 3 || frame.Player1.DebugClipboard is not [var line] || line != expected)
                throw new Exception($"Expected three Explods and {expected}; got {effects.Length}, " +
                    $"{frame.Player1.DebugClipboard?.FirstOrDefault()}.");
            return effects;
        }
    }
}
