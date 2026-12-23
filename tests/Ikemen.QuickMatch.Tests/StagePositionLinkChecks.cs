using System.Globalization;
using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class StagePositionLinkChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string fighter = "chars/hit-confirm/bg-position-link.def";
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = bg-position-link.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/bg-position-link.zss"), """
            [StateDef -4]
            DisplayToClipboard {
                text: "%.0f %.0f %.0f %.0f %.0f %.0f";
                params: ScreenPos X, ScreenPos Y, CameraPos X, CameraPos Y, Pos X, Pos Y;
            }
            """);
        const string unsupportedStage = "stages/bg-position-unsupported.def";
        const string unsupportedDefinition = """
            [BG one]
            type = normal
            spriteno = 0,0
            [BG two]
            type = normal
            spriteno = 0,1
            positionlink = 1
            [BGCtrl unknown]
            type = Unhandled
            positionlink = 1
            """;
        File.WriteAllText(Path.Combine(game, unsupportedStage), unsupportedDefinition);
        var notices = ScreenpackBackground.LoadStage(game, unsupportedStage, "en").Unsupported;
        if (notices.Count != 1 || !notices[0].Contains("background controllers") ||
            !ScreenpackBackground.Parse(unsupportedDefinition, "bg").Unsupported.Any(n => n.Contains("linked background positions")))
            throw new Exception("Keep warnings for unknown controllers and non-combat linked layers only.");

        var control = Load(0, -1, 80);
        var linked = Load(1, -1, 80);
        var ground = Load(0, 66, 0);
        var both = Load(1, 66, 0);
        var liftedGround = Load(0, 66, 80);
        var liftedBoth = Load(1, 66, 80);
        StageBackgroundPoint[] shifts = [new(), new(), new(2, 2), new(11, 1), new(20, 0), new(13, -1), new(9, 4), new(19, 6)];
        for (int tick = 0; tick < shifts.Length; tick++)
        {
            var plain = Sample(control, tick);
            var current = shifts[tick];
            var previous = tick == 0 ? default : shifts[tick - 1];
            Check(plain, default, default);
            Check(Sample(linked, tick), current, previous);
            Check(Sample(ground, tick), new(0, current.Y), new(0, previous.Y));
            Check(Sample(both, tick), new(current.X, current.Y * 2), new(previous.X, previous.Y * 2));

            // stage.go adds the first linked layer's authored start once at
            // load, not to the per-tick motion. It reaches ScreenPos via the
            // preceding camera update, which has not happened yet on tick 0.
            int initialLift = tick == 0 ? 0 : 80;
            Check(Sample(liftedGround, tick), new(0, current.Y), new(0, previous.Y + initialLift));
            Check(Sample(liftedBoth, tick), new(current.X, current.Y * 2), new(previous.X, previous.Y * 2 + initialLift));

            void Check(CombatFrame sample, StageBackgroundPoint draw, StageBackgroundPoint script)
            {
                int[] expected = Read(plain);
                expected[0] += (int)script.X;
                expected[1] += (int)script.Y;
                if (sample.CameraOffset != draw || !Read(sample).SequenceEqual(expected) ||
                    sample.Player1.ScreenLeft != plain.Player1.ScreenLeft || sample.Player1.ScreenRight != plain.Player1.ScreenRight ||
                    sample.ViewLeft != plain.ViewLeft || sample.ViewRight != plain.ViewRight)
                    throw new Exception($"Stage link tick {tick}: expected {draw}, {string.Join(" ", expected)}; " +
                        $"observed {sample.CameraOffset}, {sample.Player1.DebugClipboard?.FirstOrDefault()}.");
            }
        }
        Console.WriteLine("PASS stage positionlink and zoffsetlink separate sprite motion from next-tick ScreenPos and player clamps");

        static int[] Read(CombatFrame sample) => sample.Player1.DebugClipboard!.Single().Split(' ')
            .Select(value => int.Parse(value, CultureInfo.InvariantCulture)).ToArray();
        static CombatFrame Sample(RollbackMatch match, int tick) =>
            match.Advance(new(tick, InputBits.None, InputBits.None)).Combat ?? throw new Exception("Missing stage link frame");

        RollbackMatch Load(int linked, int ground, int startY)
        {
            string stage = $"stages/bg-position-link-{linked}-{ground}-{startY}.def";
            File.WriteAllText(Path.Combine(game, stage), $"""
                [Info]
                name = Stage link
                [StageInfo]
                localcoord = 320,240
                zoffset = 200
                zoffsetlink = {ground}
                [BG First]
                type = normal
                id = 66
                spriteno = 0,0
                start = 7,{startY}
                [BG Second]
                type = normal
                id = 66
                spriteno = 0,0
                sin.y = 33,4,90
                [BGCtrlDef Link]
                ctrlid = 66
                [BGCtrl Set]
                type = PosSet
                time = 2
                x = 9
                y = 3
                positionlink = {linked}
                [BGCtrl Velocity]
                type = VelSet
                time = 2
                x = 1
                y = -1
                positionlink = {linked}
                [BGCtrl Sine]
                type = SinX
                time = 2
                value = 8,4,-1
                positionlink = {linked}
                [BGCtrl Position nudge]
                type = PosAdd
                time = 6
                x = 2
                y = 3
                positionlink = {linked}
                [BGCtrl Acceleration]
                type = VelAdd
                time = 6
                x = 1
                y = 3
                positionlink = {linked}
                """);
            if (ScreenpackBackground.LoadStage(game, stage, "en").Unsupported.Count != 0)
                throw new Exception("Supported stage links should not emit unsupported-controller warnings.");
            var definition = (original with { Stage = stage, Player1 = fighter }).Load(game);
            if (definition.Stage.GroundLine != 200 + (ground == 66 ? startY : 0))
                throw new Exception("Ground line must include exactly one linked start before dynamic movement.");
            return new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
        }
    }
}
