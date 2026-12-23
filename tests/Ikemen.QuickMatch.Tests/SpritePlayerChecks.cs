using Ikemen.Core.Sprites;
using Ikemen.Core.Combat;

internal static class SpritePlayerChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string first = "chars/hit-confirm/sprite-player.def";
        const string donor = "chars/hit-confirm/sprite-donor.def";
        const string attached = "chars/hit-confirm/sprite-stage.def";
        const string stage = "stages/sprite-player.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string definition = File.ReadAllText(Path.Combine(game, setup.Player1));
        string air = File.ReadAllText(Path.Combine(folder, "robot.air"));

        File.WriteAllText(Path.Combine(game, first), definition
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = sprite-player.cns")
            .Replace("anim = robot.air", "anim = sprite-player.air"));
        File.WriteAllText(Path.Combine(game, donor), definition
            .Replace("localcoord = 320,240", "localcoord = 640,480")
            .Replace("anim = robot.air", "anim = sprite-donor.air")
            .Replace("sprite = robot.sff", "sprite = sprite-donor.sff"));
        File.Copy(Path.Combine(folder, "robot.sff"), Path.Combine(folder, "sprite-donor.sff"));
        File.WriteAllText(Path.Combine(game, attached), definition
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = sprite-stage.cns")
            .Replace("anim = robot.air", "anim = sprite-player.air"));
        File.WriteAllText(Path.Combine(game, stage), $"""
            [Info]
            name = Sprite player ownership
            attachedchar = {attached}

            [StageInfo]
            localcoord = 320,240
            """);
        File.WriteAllText(Path.Combine(folder, "sprite-player.air"), air + """

            [Begin Action 7111]
            0,0,5,3,-1
            """);
        File.WriteAllText(Path.Combine(folder, "sprite-donor.air"), air + """

            [Begin Action 7110]
            0,0,7,2,-1
            """);
        File.WriteAllText(Path.Combine(folder, "sprite-stage.cns"), """
            [Statedef -4]
            [State -4, Use the attachment's own AIR and SFF]
            type = ChangeAnim
            trigger1 = RoundState = 2 && Anim != 7111
            value = 7111

            [State -4, Report the attached player slot for both resources]
            type = DisplayToClipboard
            trigger1 = RoundState = 2
            text = "%d %d"
            params = AnimPlayerNo, SpritePlayerNo
            """);
        File.WriteAllText(Path.Combine(folder, "sprite-player.cns"), """
            [Statedef -4]
            [State -4, Count active ticks]
            type = VarAdd
            trigger1 = RoundState = 2
            v = 58
            value = 1

            [State -4, Borrow AIR only]
            type = ChangeAnim
            trigger1 = var(58) = 1
            value = 7110
            animplayerno = 2

            [State -4, Borrow SFF only]
            type = ChangeAnim
            trigger1 = var(58) = 2
            value = s7111
            spriteplayerno = 2

            [State -4, Start the recording]
            type = AfterImage
            trigger1 = var(58) = 2
            time = 16
            length = 6
            timegap = 1
            framegap = 1

            [State -4, Hold the old presentation]
            type = ModifyPlayer
            trigger1 = var(58) = 4
            hitpausetime = 3

            [State -4, Restore own sprites before the new action can draw]
            type = ChangeAnim
            trigger1 = var(58) = 4
            value = 7111
            ignorehitpause = 1
            persistent = 0

            [State -4, Report current rather than presented owners]
            type = DisplayToClipboard
            trigger1 = RoundState = 2
            text = "%d %d"
            params = AnimPlayerNo, SpritePlayerNo
            ignorehitpause = 1

            [State -4, Redirect the caller's legacy owner to P2]
            type = ChangeAnim
            trigger1 = var(58) = 5
            redirectid = (P2, ID)
            readplayerid = ID
            value = 7111

            [State -4, Retain P2's AIR but fall back to its own SFF for missing slot]
            type = ChangeAnim
            trigger1 = var(58) = 6
            redirectid = (P2, ID)
            animplayerno = 2
            spriteplayerno = 8
            readplayerid = ID
            value = 7110
            """);

        var match = (setup with { Player1 = first, Player2 = donor, Stage = stage }).Load(game).Start(783);
        var airOnly = Step(match);
        Expect(airOnly.Player1, 7110, airSlot: 2, spriteSlot: null, "2 1");
        if (airOnly.Player1.SpriteStageScale is not null || airOnly.Player1.SpriteAirOffsetScale != new FighterDrawScale(.5f, .5f))
            throw new Exception("Borrowed AIR must change AIR offsets independently of the sprite scale.");
        var stageActor = airOnly.FindPlayer(9) ?? throw new Exception("Missing stage attachment.");
        Expect(stageActor, 7111, airSlot: null, spriteSlot: null, "9 9");

        var sffOnly = Step(match);
        Expect(sffOnly.Player1, 7111, airSlot: null, spriteSlot: 2, "1 2");
        if (sffOnly.Player1.SpriteStageScale != .5f || sffOnly.Player1.SpriteAirOffsetScale is not null)
            throw new Exception("Borrowed SFF must change the sprite scale independently of AIR offsets.");
        var trail = Step(match);
        ExpectBorrowedTrail(trail.Player1);
        CheckPausedBranch(match);
        Console.WriteLine("PASS independent AIR and SFF owners, attachment, redirect, palette scale, paused draw and trail rollback");
    }

    internal static void CheckSpriteVariables(string game, MatchSetup setup)
    {
        const string fighter = "chars/hit-confirm/spritevar-first.def", donor = "chars/hit-confirm/spritevar-donor.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string authored = File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("anim = robot.air", "anim = spritevar.air");
        File.WriteAllText(Path.Combine(game, fighter), authored
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = spritevar-first.zss"));
        File.WriteAllText(Path.Combine(game, donor), authored
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = spritevar-donor.zss")
            .Replace("localcoord = 320,240", "localcoord = 640,480"));
        File.WriteAllText(Path.Combine(folder, "spritevar.air"), File.ReadAllText(Path.Combine(folder, "robot.air")) + """

            [Begin Action 7130]
            0,0,123,-456,1
            0,1,123,-456,1
            777,1,123,-456,1
            -1,0,123,-456,1
            0,2,123,-456,-1

            [Begin Action 7131]
            0,0,10,20,-1
            """);
        File.WriteAllText(Path.Combine(folder, "spritevar-first.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                Var(58) := Var(58) + 1;
                if Var(58) = 1 {
                    ChangeAnim { value: 7130; }
                    RemapSprite { source: 0,1; dest: 0,2; }
                }
                if Var(58) = 6 { ChangeAnim { value: -2; } }
                DisplayToClipboard {
                    text: "%d %d %.2f %.2f %.2f %.2f %d %.2f";
                    params: SpriteVar(Group), SpriteVar(Image), SpriteVar(Width), SpriteVar(Height),
                        SpriteVar(XOffset), SpriteVar(YOffset), SpriteVar(Image), (P2, SpriteVar(Width));
                }
            }
            """);
        File.WriteAllText(Path.Combine(folder, "spritevar-donor.zss"), """
            [Statedef -4]
            if RoundState = 2 && Anim != 7131 { ChangeAnim { value: 7131; } }
            """);

        var logic = (setup with { Player1 = fighter, Player2 = donor }).Load(game);
        var match = logic.Start(783);
        var archive = IndexedSpriteArchive.Decode(File.ReadAllBytes(Path.Combine(folder, "robot.sff")), "robot.sff");
        var zero = archive.Find(0, 0) ?? throw new InvalidOperationException("Sprite fixture missing 0,0.");
        var two = archive.Find(0, 2) ?? throw new InvalidOperationException("Sprite fixture missing 0,2.");
        var first = Step(match);
        if (first.Player1.DebugClipboard?.SingleOrDefault()?.StartsWith(SpritePrefix(zero), StringComparison.Ordinal) != true)
            throw new InvalidOperationException("SpriteVar did not report the first element's SFF dimensions and origin.");
        var checkpoint = match.CaptureSnapshot();
        CheckNext(match);
        CheckNext(checkpoint.Restore());

        void CheckNext(FightingMatch session)
        {
            Check(SpritePrefix(two) + FormattableString.Invariant($"{zero.Width * .5f:F2}"), "remap at the AIR boundary");
            string missing = string.Join(" ", Enumerable.Repeat("(Undefined)", 7))
                + FormattableString.Invariant($" {zero.Width * .5f:F2}");
            Check(missing, "missing SFF entry");
            Check(missing, "blank AIR entry");
            Check(SpritePrefix(two) + FormattableString.Invariant($"{zero.Width * .5f:F2}"), "valid sprite after blank");
            Check(missing, "empty animation");

            void Check(string expected, string label)
            {
                var frame = Step(session);
                string? actual = frame.Player1.DebugClipboard?.SingleOrDefault();
                if (actual != expected) throw new InvalidOperationException($"SpriteVar {label}: {actual}, expected {expected}.");
            }
        }

        static string SpritePrefix(IndexedSprite sprite) => FormattableString.Invariant(
            $"{sprite.Group} {sprite.Number} {sprite.Width:F2} {sprite.Height:F2} {sprite.AxisX:F2} {sprite.AxisY:F2} {sprite.Number} ");
        Console.WriteLine("PASS SpriteVar reads current SFF fields, remaps, redirect scale, missing sprites and snapshot without advancing AIR");
    }

    private static CombatFrame Step(FightingMatch match) => match.Step(new(match.NextFrame, default, default));

    private static void CheckPausedBranch(FightingMatch match)
    {
        var paused = Step(match);
        Expect(paused.Player1, 7111, airSlot: null, spriteSlot: 2, "1 1");
        if (paused.Player1.HitPauseTime <= 0 || paused.Player1.PausedDrawAction != 7111)
            throw new Exception("Hit pause did not retain the last presented SFF.");
        var checkpoint = match.CaptureSnapshot();
        Continue(match);
        Continue(checkpoint.Restore());

        static void Continue(FightingMatch session)
        {
            CombatFrame? redirected = null, fallback = null;
            for (int tick = 0; tick < 10 && fallback is null; tick++)
            {
                var frame = Step(session);
                if (frame.Player2.Action == 7111) redirected = frame;
                else if (frame.Player2.Action == 7110) fallback = frame;
            }
            if (redirected?.Player2 is not { ForeignAnimationSlot: 1, ForeignSpriteSlot: 1 } ||
                fallback?.Player2 is not { ForeignAnimationSlot: null, ForeignSpriteSlot: null })
                throw new Exception("Redirected ChangeAnim must resolve legacy owners and missing slots against its recipient.");
            Expect(fallback.Player1, 7111, airSlot: null, spriteSlot: null, "1 1");
            ExpectBorrowedTrail(fallback.Player1);
        }
    }

    private static void ExpectBorrowedTrail(FighterFrame fighter)
    {
        if (fighter.AfterImages is not { } images ||
            !images.Any(pose => pose is { AnimationSlot: 1, ForeignSpriteSlot: 2, SpriteStageScale: .5f }))
            throw new Exception("Afterimages must retain the sampled AIR and SFF owners.");
    }

    private static void Expect(FighterFrame fighter, int action, int? airSlot, int? spriteSlot, string triggers)
    {
        if (fighter.Action != action || fighter.ForeignAnimationSlot != airSlot || fighter.ForeignSpriteSlot != spriteSlot ||
            fighter.DebugClipboard is not [var actual] || triggers != actual)
            throw new Exception($"Unexpected action or owners for slot {fighter.Slot}: {fighter.Action}, " +
                $"AIR {fighter.ForeignAnimationSlot}, SFF {fighter.ForeignSpriteSlot}, {fighter.DebugClipboard?.FirstOrDefault()}.");
    }
}
