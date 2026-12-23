using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.States;

internal static class ExplodInterpolationChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string actor = "chars/hit-confirm/ease.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("[Info]", "[Info]\nikemenversion = 1.0")
            .Replace("anim = robot.air", "anim = ease.air")
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = ease.zss"));
        File.WriteAllText(Path.Combine(folder, "ease.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + """

            [Begin Action 8765]
            0,0,10,0,10
            0,0,20,0,10
            0,0,30,0,10
            0,0,40,0,10
            """);
        File.WriteAllText(Path.Combine(folder, "ease.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Explod { id: 87; anim: 8765; animelem: 1; postype: none; bindtime: 0; removetime: -1;
                    scale: 2,3; angle: 10; xangle: 20; yangle: -30; xshear: 0.25; focallength: 320;
                    trans: addalpha; alpha: 200,20; shadow: 30,40,50; ownpal: 1; palfx.time: 6;
                    palfx.add: -10,0,7; palfx.mul: 256,240,128; palfx.color: 128; palfx.hue: -128;
                    interpolation.time: 4; interpolation.animelem: 4; interpolation.scale: 4,1;
                    interpolation.angle: 50,60,-70; interpolation.offset: 16,-8,4; interpolation.xshear: 0.75;
                    interpolation.focallength: 480; interpolation.alpha: 100,120; interpolation.palfx.mul: 128,240;
                    interpolation.palfx.add: 30; interpolation.palfx.color: 256; interpolation.palfx.hue: 128; }
                Explod { id: 88; anim: 8765; postype: none; removetime: 4; interpolation.time: -1;
                    interpolation.scale: 5; interpolation.angle: 40; }
            }
            if InputTime(m) = 2 {
                ModifyExplod { id: 88; interpolation.angle: (Var(31) := 123); }
            }
            if InputTime(m) > 0 {
                DisplayToClipboard { text: "%d:%d:%d|%.1f:%.1f|%.0f:%.0f:%.0f|%.0f:%.0f:%.0f|%.2f:%d";
                    params: ExplodVar(87,0,time),ExplodVar(87,0,animelem),ExplodVar(87,0,animelemtime),
                        ExplodVar(87,0,scale x),ExplodVar(87,0,scale y),ExplodVar(87,0,angle),
                        ExplodVar(87,0,angle x),ExplodVar(87,0,angle y),ExplodVar(87,0,pos x),
                        ExplodVar(87,0,pos y),ExplodVar(87,0,pos z),ExplodVar(87,0,xshear),Var(31); }
            }
            """);
        string[] samples =
        [
            "0:1:0|2.0:3.0|10:20:-30|0:0:0|0.25:0",
            "1:1:0|2.0:3.0|10:20:-30|0:0:0|0.25:0",
            "2:1:0|2.5:2.5|20:30:-40|4:-2:1|0.25:0",
            "3:1:0|3.0:2.0|30:40:-50|8:-4:2|0.25:0",
            "4:2:0|3.5:1.5|40:50:-60|12:-6:3|0.25:0",
            "5:2:1|4.0:1.0|50:60:-70|16:-8:4|0.25:0",
            "6:2:2|4.0:1.0|50:60:-70|16:-8:4|0.25:0",
            "7:2:3|4.0:1.0|50:60:-70|16:-8:4|0.25:0"
        ];
        var match = (setup with { Player1 = actor }).Load(game).Start(783);
        Step(match, 0);
        Step(match, 1);
        var snapshot = match.CaptureSnapshot();
        foreach (var run in new[] { match, snapshot.Restore() })
            for (int age = 2; age < samples.Length; age++) Step(run, age);
        Console.WriteLine("PASS Explod interpolation script/draw phase, AIR, local palette, alpha, duration fallback, ignored Modify targets and rollback");

        void Step(FightingMatch run, int age)
        {
            var frame = run.Step(new(run.NextFrame, InputBits.M, default));
            var e = frame.Explods.Single(effect => effect.Id == 87);
            if (frame.Player1.DebugClipboard is not [var row] || row != samples[age])
                throw new Exception($"Explod interpolation readback age {age}: expected {samples[age]}, got {frame.Player1.DebugClipboard?.FirstOrDefault()}.");
            int n = Math.Min(age, 4), pos = Math.Clamp(age - 1, 0, 4);
            FighterPaletteEffect? tint = age >= 6 ? null : new(new(-10 + 10 * n, 0, 7),
                new(256 - 32 * n, 240, 128), .5f + .125f * n, -.25f + .125f * n, false);
            if (e.Scale != new CombatVector(2 + n * .5f, 3 - n * .5f, 1) || e.Angle != 10 + n * 10 ||
                e.XAngle != 20 + n * 10 || e.YAngle != -30 - n * 10 || e.FocalLength != 320 + n * 40 ||
                e.XShear != .25f + n * .125f || e.Position != new CombatVector(4 * pos, -2 * pos, pos) ||
                e.Transparency?.SourceAlpha != 200 - 25 * n || e.Transparency?.DestinationAlpha != 20 + 25 * n ||
                e.ShadowDestinationAlpha != 20 + 25 * n || e.PaletteEffect != tint)
                throw new Exception($"Wrong interpolation draw at {age}: {e}.");
            var shortLived = frame.Explods.SingleOrDefault(effect => effect.Id == 88);
            if (age < 4 ? shortLived?.Scale.X != 1 + age || shortLived.Angle != 10 * age : shortLived is not null)
                throw new Exception($"Negative duration did not follow removal time at {age}: {shortLived}.");
        }
    }
}
