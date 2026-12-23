using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodProjectionChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/explod-projection.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = explod-projection.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/explod-projection.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Var(28) := 0;
                Var(30) := 0;
                Explod { id: 84; anim: 0; removetime: -1; angle: 11.5; yangle: 12.25; xangle: -20.5;
                    xshear: 0.25; window: -10,-20,15,25; projection: perspective2; focallength: 400;
                    shadow: 22,33,44; vfacing: -1; }
                Explod { id: 84; anim: 0; removetime: -1; reflection: 1; projection: orthographic; }
            }
            if InputTime(m) = 2 {
                ModifyExplod { id: 84; angle: -22.5; yangle: ExplodVar(84,0,angle) + 1;
                    xangle: ExplodVar(84,0,angle y) + 1; xshear: ExplodVar(84,0,angle x) / 10;
                    projection: perspective; focallength: 300 + (Var(28) := Var(28) + 1);
                    window: (Var(30) := Var(30) + 1),-5,30,25; reflection: 0; }
            }
            if InputTime(m) = 3 {
                ModifyExplod { id: 84; index: 1; window: (Var(30) := 99),2,3; reflection: 1; }
            }
            if InputTime(m) > 0 {
                DisplayToClipboard { text: "%.2f:%.2f:%.2f:%.2f:%d:%d";
                    params: ExplodVar(84,0,angle), ExplodVar(84,0,angle x), ExplodVar(84,0,angle y),
                        ExplodVar(84,0,xshear), Var(28), Var(30); }
            }
            """);
        var match = (setup with { Player1 = actor }).Load(game).Start(783);
        var initial = Step(match, "11.50:-20.50:12.25:0.25:0:0");
        if (initial[0].Projection != FighterSpriteProjection.Perspective2 || initial[0].FocalLength != 400 ||
            initial[0].Window != new FighterSpriteWindow(-10, -20, 15, 25) || !initial[0].Reflects ||
            initial[1].Projection != FighterSpriteProjection.Orthographic || !initial[1].Reflects)
            throw new Exception("Explod projection, window, or automatic/explicit reflection was lost.");
        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
        {
            for (int tick = 2; tick <= 3; tick++)
            {
                var effects = Step(run, "-22.50:-20.50:-21.50:-2.05:2:2");
                for (int index = 0; index < effects.Length; index++)
                {
                    var effect = effects[index];
                    if (effect.Angle != -22.5f || effect.XAngle != -20.5f || effect.YAngle != -21.5f ||
                        effect.XShear != -2.05f || effect.Projection != FighterSpriteProjection.Perspective ||
                        effect.FocalLength != 301 + index || effect.Window != new FighterSpriteWindow(index + 1, -5, 30, 25) ||
                        effect.Reflects != (tick == 3 && index == 1))
                        throw new Exception($"Wrong Explod projection packet on tick {tick}: {effect}.");
                }
            }
        }
        Console.WriteLine("PASS Explod angle axes, shear, projection, per-instance clipping, reflection and snapshot");

        static ExplodFrame[] Step(FightingMatch match, string expected)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.M, default));
            var effects = frame.Explods.Where(e => e.Id == 84).OrderBy(e => e.Instance).ToArray();
            if (effects.Length != 2 || frame.Player1.DebugClipboard is not [var line] || line != expected)
                throw new Exception($"Expected two Explods and {expected}; got {effects.Length}, " +
                    $"{frame.Player1.DebugClipboard?.FirstOrDefault()}.");
            return effects;
        }
    }
}
