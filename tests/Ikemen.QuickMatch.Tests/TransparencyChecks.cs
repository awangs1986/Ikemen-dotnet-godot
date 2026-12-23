using Ikemen.Core;
using Ikemen.Core.Animation;
using Ikemen.Core.Combat;

internal static class TransparencyChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        CheckStageCastSections(game, original);
        const string first = "chars/hit-confirm/trans-probe.def";
        const string second = "chars/hit-confirm/trans-legacy-probe.def";
        string source = File.ReadAllText(Path.Combine(game, original.Player1));
        File.WriteAllText(Path.Combine(game, first), source
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = trans-probe.zss"));
        File.WriteAllText(Path.Combine(game, second), source
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = trans-probe.cns"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/trans-probe.zss"), """
            [StateDef -4]
            if InputTime(m) = 1 {
                Map(TransAlpha) := 120;
                Trans { trans: add1; }
                Trans { trans: none; alpha: -2, 300; }
                Trans { trans: addalpha; redirectid: (P2, ID); alpha: Map(TransAlpha), 136; }
                Trans { trans: subadd; redirectid: -999; alpha: (var(25) := 1), 13; }
            } else if InputTime(m) = 2 {
                Trans { trans: subadd; alpha: 25; }
                Trans { trans: default; alpha: 11, 22; }
            }
            DisplayToClipboard { text: "%d %d %d %d %d"; params: Var(25),
                Alpha source, Alpha dest, (P2, Alpha source), (P2, Alpha dest); }
            """);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/trans-probe.cns"), """
            [Statedef -4]

            [State -4, Legacy subtraction]
            type = Trans
            trigger1 = InputTime(m) = 1
            trans = sub
            alpha = 25, 40
            ignorehitpause = 1

            [State -4, Read stored alpha]
            type = DisplayToClipboard
            trigger1 = 1
            text = "%d %d"
            params = Alpha source, Alpha dest
            """);

        var match = (original with { Player1 = first, Player2 = second }).Load(game).Start(783);
        var frame = match.Step(new(match.NextFrame, InputBits.M, default));
        Expect(frame.Player1.Transparency, new(AirBlend.Opaque, 0, 255), "same-frame precedence and clamping");
        Expect(frame.Player2.Transparency, new(AirBlend.Add, 120, 136), "redirect and caller evaluation");
        if (frame.Player1.DebugClipboard is not ["0 0 255 120 136"])
            throw new Exception("Alpha did not retain clamped raw values on each subject, or Trans evaluated a failed redirect.");
        var reflection = StageReflection.Disabled.Blend(frame.Player2.DrawTransparency, 0, 255);
        if (frame.Player2.DrawTransparency.NormalizedDestinationAlpha != 135 || reflection != new StageReflectionBlend(120, 135, false))
            throw new Exception("Trans lost raw weights before body/reflection normalization.");

        var snapshot = match.CaptureSnapshot();
        CheckFollowing(match);
        CheckFollowing(snapshot.Restore());
        Console.WriteLine("PASS Trans redirects raw blend weights, restores AIR and isolates match snapshots");
    }

    private static void CheckStageCastSections(string game, MatchSetup original)
    {
        const string stage = "stages/cast-csv.def", config = "reference/cast-ja.ini";
        string stageFile = Path.Combine(game, stage);
        string baseStage = File.ReadAllText(Path.Combine(game, original.Stage)).Replace("[Shadow]", "[unused shadow]");
        File.WriteAllText(Path.Combine(game, config),
            File.ReadAllText(Path.Combine(game, original.Config)).Replace("Language = en", "Language = ja"));
        foreach (var (color, offset, fade, rgb, x, y, end, begin) in new
                 (string, string, string, int, float, float, int, int)[]
        {
            ("40,50,60", "1.25,2.5", "10,30", 0x28323C, 1.25f, 2.5f, 10, 30),
            ("40 ,50,60", "1.25 ,2.5", "10 ,30", 0x280000, 1.25f, 0, 10, 0),
            ("40,, 60", ",2.5", ",30", 0x28003C, 0, 2.5f, 0, 30),
            ("40junk,50,60", "1.25tail,2.5", "10tail,30", 0x28323C, 1.25f, 2.5f, 10, 30)
        })
        {
            string fields = $"intensity = 155\ncolor = {color}\noffset = {offset}\nwindow = {offset},5,-6\nfade.range = {fade}\n";
            File.WriteAllText(stageFile, baseStage + "\n[Reflection]\n" + fields + "[Shadow]\n" + fields
                + "[ja.Reflection]\nintensity = 97\ncolor = 2,3,4\n");
            var baseCast = (original with { Stage = stage }).Load(game).Stage;
            var localCast = (original with { Stage = stage, Config = config }).Load(game).Stage;
            if (baseCast.Reflection is not { Intensity: 155 } reflection ||
                (reflection.Color, reflection.OffsetX, reflection.OffsetY, reflection.FadeEnd, reflection.FadeBegin)
                    != (rgb, x, y, end, begin) ||
                (baseCast.Shadow.Color, baseCast.Shadow.OffsetX, baseCast.Shadow.OffsetY,
                    baseCast.Shadow.FadeEnd, baseCast.Shadow.FadeBegin) != (rgb, x, y, (float)end, (float)begin) ||
                localCast.Reflection is not { Intensity: 97, Color: 0x020304, OffsetX: 0, OffsetY: 0, FadeEnd: 0, FadeBegin: 0 } ||
                reflection.Window != baseCast.Shadow.Window ||
                reflection.Window != new FighterSpriteWindow(x, y, offset.Contains(" ,") ? 0 : 5, offset.Contains(" ,") ? 0 : -6) ||
                localCast.Reflection.Window != default || localCast.Shadow != baseCast.Shadow)
                throw new Exception($"Stage tuples or locale fallback differ on {color} ({reflectionDescription(baseCast, localCast)}).");
        }
        Console.WriteLine("PASS stage shadow/reflection tuples stop at original delimiters and localized reflection replaces only its group");

        static string reflectionDescription(MatchStage baseCast, MatchStage localCast) =>
            $"base {baseCast.Reflection}; shadow {baseCast.Shadow}; local {localCast.Reflection}";
    }

    private static void CheckFollowing(FightingMatch match)
    {
        var frame = match.Step(new(match.NextFrame, InputBits.M, InputBits.M));
        Expect(frame.Player1.Transparency, new(null, 11, 22), "explicit default");
        var air = frame.Player1.Presented?.GetVisualPose().Display ?? AirDisplay.Default;
        Expect(frame.Player1.DrawTransparency, new(air.Blend, air.SourceAlpha, air.DestinationAlpha), "AIR fallback");
        Expect(frame.Player2.Transparency, new(AirBlend.Subtract, 255, 255), "legacy Sub locks custom alpha");
        if (frame.Player2.DebugClipboard is not ["255 255"])
            throw new Exception("Legacy CNS Alpha must see its own stored subtraction weights.");
        if (frame.Player1.DebugClipboard is not ["0 11 22 255 0"])
            throw new Exception("Alpha must read stored weights even when Trans default uses AIR for drawing; P2 has not run yet.");


        frame = match.Step(new(match.NextFrame, default, default));
        if (frame.Player1.Transparency.HasValue || frame.Player2.Transparency.HasValue)
            throw new Exception("Trans survived a subsequent active tick without reassertion.");
        if (frame.Player1.DebugClipboard is not ["0 255 0 255 0"])
            throw new Exception("Alpha defaults must reset to 255,0 for both subjects on the next active tick.");
    }

    private static void Expect(FighterTransparency? actual, FighterTransparency expected, string context)
    {
        if (actual != expected) throw new Exception($"Trans {context}: expected {expected}, got {actual}.");
    }
}
