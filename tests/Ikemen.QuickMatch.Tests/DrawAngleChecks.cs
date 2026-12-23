using Ikemen.Core.Combat;

internal static class DrawAngleChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string fighter = Path.Combine(folder, "draw-angle.def");
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = draw-angle.cns"));
        File.WriteAllText(Path.Combine(game, folder, "draw-angle.cns"), """
            [Statedef -4]
            [State -4, Advance probe]
            type = VarAdd
            trigger1 = RoundState = 2
            v = 58
            value = 1

            [State -4, Store only]
            type = AngleSet
            trigger1 = var(58) = 1
            value = 10
            xangle = 20
            yangle = 30

            [State -4, Record poses]
            type = AfterImage
            trigger1 = var(58) = 1
            time = 12
            length = 6
            timegap = 1
            framegap = 1

            [State -4, Activate the stored angles]
            type = AngleDraw
            trigger1 = var(58) = 2
            scale = 2, 3

            [State -4, Compound the scale]
            type = AngleDraw
            trigger1 = var(58) = 2
            scale = 0.5

            [State -4, Add to the activated angles]
            type = AngleAdd
            trigger1 = var(58) = 2
            value = 2
            yangle = -8

            [State -4, Multiply and clear the omitted X angle]
            type = AngleMul
            trigger1 = var(58) = 2
            value = 2
            yangle = -1

            [State -4, Accumulate while inactive]
            type = AngleAdd
            trigger1 = var(58) = 3
            xangle = 9

            [State -4, Reactivate after an inactive tick]
            type = AngleDraw
            trigger1 = var(58) = 4

            [State -4, Redirect using expressions from the caller]
            type = AngleDraw
            trigger1 = var(58) = 4
            redirectid = EnemyNear, ID
            value = var(58) * 10
            xangle = 15
            yangle = 25

            [State -4, Reset omitted angles]
            type = AngleSet
            trigger1 = var(58) = 5
            yangle = 7

            [State -4, Reset all angles]
            type = AngleSet
            trigger1 = var(58) = 6

            [State -4, Replace an individual axis]
            type = AngleDraw
            trigger1 = var(58) = 5
            xangle = 45

            [State -4, Present the cleared angles]
            type = AngleDraw
            trigger1 = var(58) = 6
            """);

        var baseline = setup.Load(game).Start(783);
        var match = (setup with { Player1 = fighter }).Load(game).Start(783);
        var expected = new FighterDrawAngles?[] { null, new(24, 0, -22), null, new(24, 9, -22), new(0, 45, 7), null };
        FightingMatchSnapshot? saved = null;
        for (int i = 0; i < expected.Length; i++)
        {
            var frame = match.Step(new(match.NextFrame, default, default));
            var neutral = baseline.Step(new(baseline.NextFrame, default, default));
            if (frame.Player1.DrawAngles != expected[i] || frame.Player1.CollisionTransform != neutral.Player1.CollisionTransform
                || frame.Player1.SizeBox != neutral.Player1.SizeBox || frame.Player1.Position != neutral.Player1.Position
                || frame.Player1.Velocity != neutral.Player1.Velocity)
                throw new InvalidOperationException($"Unexpected draw angle or combat state on probe tick {i}: {frame.Player1.DrawAngles}.");
            if (i == 1 && frame.Player1.DrawScale != new FighterDrawScale(1, 3))
                throw new InvalidOperationException("AngleDraw must compound its scale and retain an omitted Y scale.");
            if (i == 2)
            {
                saved = match.CaptureSnapshot();
                if (frame.Player1.AfterImages?.Any(pose => pose.DrawAngles == expected[1]) != true)
                    throw new InvalidOperationException("The afterimage must retain the angle from its recorded pose.");
            }
            if (i == 3)
            {
                var replay = saved!.Restore();
                var restored = replay.Step(new(replay.NextFrame, default, default));
                var redirected = new FighterDrawAngles(40 * frame.Player2.Facing, 15, 25 * frame.Player2.Facing);
                if (frame.Player2.DrawAngles != redirected || restored.Player2.DrawAngles != redirected
                    || restored.Player1.DrawAngles != expected[i])
                    throw new InvalidOperationException("Redirected or snapshotted angles differ from the active drawing pose.");
            }
        }
        Console.WriteLine("PASS draw-angle controller order, redirection, snapshot recovery, afterimages and collision separation");
    }
}
