using Ikemen.Core;
using Ikemen.Core.Combat;

internal static class ExplodDepthChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/explod-depth.def";
        const string stagePath = "stages/explod-depth.def";
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = explod-depth.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/explod-depth.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Explod { id: 88; anim: 0; postype: none; space: stage; pos: 20,-12,50;
                    sprpriority: 7; hidewithbars: 1; removetime: -1; shadow: 32,32,32; }
                Explod { id: 89; anim: 0; postype: none; space: screen; pos: 20,-12,50;
                    sprpriority: 7; hidewithbars: 0; removetime: -1; }
            }
            if InputTime(m) = 3 {
                ModifyExplod { id: 88; hidewithbars: 0; }
                ModifyExplod { id: 89; hidewithbars: 1; }
            }
            if InputTime(m) = [2,3] { AssertSpecial { flag: NoBarDisplay; } }
            if InputTime(m) > 0 {
                DisplayToClipboard { text: "%.1f:%.1f:%.1f:%d"; params: ExplodVar(88,0,pos x),
                    ExplodVar(88,0,pos y), ExplodVar(88,0,pos z), ExplodVar(88,0,sprpriority); }
            }
            """);
        File.WriteAllText(Path.Combine(game, stagePath), """
            [Info]
            name = Explod Depth
            ikemenversion = 1.0.0
            [Camera]
            boundleft = 0
            boundright = 0
            [PlayerInfo]
            topbound = -100
            botbound = 100
            [StageInfo]
            localcoord = 320,240
            zoffset = 200
            [Scaling]
            topz = 0
            botz = 100
            topscale = 1
            botscale = 2
            depthtoscreen = 0.5
            """);
        var match = (setup with { Player1 = actor, Stage = stagePath }).Load(game).Start(783);
        Check(match, 1);
        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
            for (int tick = 2; tick <= 4; tick++) Check(run, tick);
        Console.WriteLine("PASS Explod authored coordinates, stage-only Z perspective, screen priority and hidewithbars");

        static void Check(FightingMatch match, int tick)
        {
            var frame = match.Step(new(match.NextFrame, InputBits.M, default));
            var stage = frame.Explods.Single(e => e.Id == 88);
            var screen = frame.Explods.Single(e => e.Id == 89);
            if (frame.Player1.DebugClipboard is not ["20.0:-12.0:50.0:7"] ||
                stage.Position != new CombatVector(20, -12, 50) || stage.InScreenSpace ||
                stage.DepthProjection != new FighterDepthProjection(30, 7, 1.5f, 57) || stage.ShadowGround != 25 ||
                !screen.InScreenSpace || screen.DepthProjection is not null || screen.Position != stage.Position ||
                stage.DrawPriority != 57 || screen.DrawPriority != 57)
                throw new Exception($"Unexpected Explod depth sample at {tick}: {stage}; {screen}.");
            if (frame.HideBars != (tick is 2 or 3) || stage.HideWithBars != (tick < 3) ||
                screen.HideWithBars != (tick >= 3) || stage.IsVisible(frame.HideBars) != (tick != 2) ||
                screen.IsVisible(frame.HideBars) != (tick != 3) || stage.Age != tick - 1 || screen.Age != tick - 1)
                throw new Exception($"Bars must suppress only drawing, not advance or remove instances, at {tick}.");
        }
    }
}
