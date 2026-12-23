using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class StageCameraChecks
{
    internal static void CheckRuntimeZoom(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/edit-zoom.def";
        const string config = "reference/edit-zoom.ini";
        const string stage = "stages/edit-zoom.def";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, setup.Config!))
            .Replace("ZoomActive = 0", "ZoomActive = 1"));
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = edit-zoom.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/edit-zoom.zss"), """
            [StateDef -4]
            if StageTime = 1 && Life = 42 {
                ModifyStageVar {
                    camera.zoomin: StageVar(camera.zoomout) * 2;
                    camera.startzoom: 0.875; camera.zoomout: 0.5;
                    camera.zoomindelay: 5; camera.zoominspeed: 0.25; camera.zoomoutspeed: 0.125;
                }
            }
            DisplayToClipboard {
                text: "%.3f:%.3f:%.3f:%.0f:%.3f:%.3f:%.4f";
                params: StageVar(camera.startzoom), StageVar(camera.zoomout), StageVar(camera.zoomin),
                    StageVar(camera.zoomindelay), StageVar(camera.zoominspeed), StageVar(camera.zoomoutspeed), CameraZoom;
            }
            """);
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Editable zoom
            [Camera]
            boundleft = -400
            boundright = 400
            tensionvel = 20
            startzoom = 0.75
            zoomout = 0.625
            zoomin = 1
            zoomindelay = 2
            zoominspeed = 0.5
            zoomoutspeed = 1
            """);
        const string original = "0.750:0.625:1.000:2:0.500:1.000:";
        const string edited = "0.875:0.500:1.000:5:0.250:0.125:";
        var main = (setup with { Stage = stage, Config = config, Player1 = probe }).Load(game).StartLive(783);
        Check(main.StepIntro(), original + "0.7500", .75f);
        var branch = main.Fork();
        branch.SetDebugLife(42, 1);
        // Init arms the authored delay. Reset instead copies a fresh counter
        // (zero), and does not teleport the current scale to the new startzoom.
        Check(branch.StepIntro(), edited + "0.7500", .8125f);
        Check(branch.Fork().StepIntro(), edited + "0.8125", .859375f);
        Check(main.StepIntro(), original + "0.7500", .75f);
        Check(main.StepIntro(), original + "0.7500", .875f);
        Console.WriteLine("PASS live camera delay, weighted approach and ModifyStageVar zoom reset are isolated across forks");

        static void Check(CombatFrame frame, string expected, float scale)
        {
            if (frame.Player1.DebugClipboard is not [var row] || row != expected || Math.Abs(frame.CameraScale - scale) > .00001f)
                throw new Exception($"Expected zoom {expected} -> {scale}; got {frame.Player1.DebugClipboard?.FirstOrDefault()} -> {frame.CameraScale}.");
        }
    }

    internal static void CheckRuntimeVertical(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/edit-vertical.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = edit-vertical.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/edit-vertical.zss"), """
            [StateDef -4]
            if StageTime = 1 {
                ModifyStageVar {
                    camera.boundhigh: -35; camera.boundlow: -5;
                    camera.verticalfollow: 0.375; camera.floortension: 7;
                    camera.tensionhigh: 15; camera.tensionlow: StageVar(camera.tensionhigh) - 6;
                    camera.ytension.enable: 0; camera.yscrollspeed: 0.75; camera.lowestcap: 1;
                }
            }
            if StageTime = 3 && Life = 42 { ModifyStageVar { camera.ytension.enable: 1; } }
            if StageTime = 4 { ModifyStageVar { camera.boundhigh: -4; camera.boundlow: -4; } }
            DisplayToClipboard {
                text: "%d:%d:%.3f:%d:%d:%d:%d:%.2f:%d";
                params: StageVar(camera.boundhigh), StageVar(camera.boundlow), StageVar(camera.verticalfollow),
                    StageVar(camera.floortension), StageVar(camera.tensionhigh), StageVar(camera.tensionlow),
                    StageVar(camera.ytension.enable), StageVar(camera.yscrollspeed), StageVar(camera.lowestcap);
            }
            """);
        const string stage = "stages/edit-vertical.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Editable Vertical Camera
            [StageInfo]
            localcoord = 640,480
            zoffset = 400
            [Camera]
            boundhigh = -96
            boundlow = 0
            tensionhigh = 20
            tensionlow = 10
            """);
        var definition = (setup with { Stage = stage, Player1 = probe }).Load(game);
        var main = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
        _ = main.Advance(new(0, InputBits.None, InputBits.None));
        Check(main, 1, enabled: false);
        Check(main, 2, enabled: false);
        var branch = main.Fork();
        branch.Match.SetDebugLife(42, 1);
        Check(branch, 3, enabled: true);
        Check(main, 3, enabled: false);
        Check(branch.Fork(), 4, enabled: true);
        Check(main, 4, enabled: false);
        Console.WriteLine("PASS ModifyStageVar vertical bounds, ordered thresholds, tension toggle and physical camera follow");

        static void Check(RollbackMatch match, int tick, bool enabled)
        {
            var frame = match.Advance(new(tick, InputBits.None, InputBits.None)).Combat
                ?? throw new Exception("Missing vertical-camera tick.");
            string row = (tick < 4 ? "-35:-5" : "-4:-4") + $":0.375:7:15:9:{(enabled ? 1 : 0)}:0.75:1";
            if (frame.Player1.DebugClipboard is not [var actual] || actual != row ||
                (tick < 4 ? frame.CameraY is < -70 or > -10 : frame.CameraY != -8))
                throw new Exception($"Vertical camera tick {tick}: expected {row}, got {frame.Player1.DebugClipboard?.FirstOrDefault()} " +
                    $"at stage y={frame.CameraY}.");
        }
    }

    internal static void CheckRuntimeLimits(string game, MatchSetup setup)
    {
        const string probe = "chars/hit-confirm/active-camera.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = active-camera.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/active-camera.zss"), """
            [StateDef -4]
            if Life = 42 && Map(Changed) = 0 {
                ModifyStageVar {
                    stageinfo.autoturn: 0;
                    bound.screenright: StageVar(bound.screenleft) + 2;
                    bound.screenleft: 11;
                    playerinfo.rightbound: 65.75;
                    playerinfo.leftbound: -60.25;
                    camera.autocenter: 1;
                    camera.tensionvel: StageVar(camera.tension) / 10.0;
                    camera.tension: 23;
                    camera.boundright: 110;
                    camera.boundleft: -120;
                }
                Map(Changed) := 1;
            }
            DisplayToClipboard {
                text: "%d:%d:%d:%.2f:%d:%.2f:%.2f:%d:%d:%d";
                params: StageVar(camera.boundleft), StageVar(camera.boundright), StageVar(camera.tension),
                    StageVar(camera.tensionvel), StageVar(camera.autocenter), StageVar(playerinfo.leftbound),
                    StageVar(playerinfo.rightbound), StageVar(bound.screenleft), StageVar(bound.screenright),
                    StageVar(stageinfo.autoturn);
            }
            """);
        const string stage = "stages/active-camera.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Active Camera
            [StageInfo]
            localcoord = 640,480
            [Camera]
            boundleft = -80
            boundright = 80
            tension = 90
            tensionvel = 1.5
            [Bound]
            screenleft = 14
            screenright = 18
            [PlayerInfo]
            p1startx = -140
            p2startx = 140
            leftbound = -500
            rightbound = 500
            """);
        var definition = (setup with { Stage = stage, Player1 = probe, Player2 = probe }).Load(game);
        var ordinary = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
        const string initial = "-40:40:45:1.50:0:-250.00:250.00:7:9:1";
        const string changed = "-120:110:23:2.30:1:-60.25:65.75:11:13:0";
        Check(ordinary, 0, initial, -70, 70);
        var branch = ordinary.Fork();
        branch.Match.SetDebugLife(42, 1);
        Check(branch, 1, changed, -60.25f, 65.75f);
        Check(branch.Fork(), 2, changed, -60.25f, 65.75f);
        Check(ordinary, 1, initial, -70, 70);
        Check(new RollbackMatch(definition.StartRollback(783, 0, 0), 60), 0, initial, -70, 70);
        Console.WriteLine("PASS ModifyStageVar ordered inputs update shared stage limits and clamps without leaking between matches");

        static void Check(RollbackMatch match, int tick, string row, float left, float right)
        {
            var frame = match.Advance(new(tick, InputBits.None, InputBits.None)).Combat
                ?? throw new Exception("Missing active-camera tick");
            if (frame.Player1.DebugClipboard is not [var a] || frame.Player2.DebugClipboard is not [var b] ||
                a != row || b != row || frame.Player1.Position.X != left || frame.Player2.Position.X != right)
                throw new Exception($"Active camera tick {tick}: expected {row} at {left}/{right}, " +
                    $"got {frame.Player1.DebugClipboard?.FirstOrDefault()} / {frame.Player2.DebugClipboard?.FirstOrDefault()} " +
                    $"at {frame.Player1.Position.X}/{frame.Player2.Position.X}.");
        }
    }

    internal static void CheckCameraFreeze(string game, MatchSetup setup)
    {
        string folder = Path.GetDirectoryName(setup.Player1)!;
        string fighter = Path.Combine(folder, "camera-freeze.def");
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = camera-freeze.zss"));
        File.WriteAllText(Path.Combine(game, folder, "camera-freeze.zss"), """
            [Statedef -4]
            if RoundState = 2 {
                VarAdd { v: 58; value: 1; }
            }
            ScreenBound { value: 0; movecamera: 1, 1; }
            if var(58) = 2 || var(58) = 3 {
                AssertSpecial { flag: camerafreeze; }
            }
            if var(58) >= 2 {
                PosSet { x: -220; }
            }
            DisplayToClipboard { text: "%d"; params: IsAsserted(camerafreeze); }
            """);
        const string stage = "stages/camera-freeze.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Camera Freeze
            [StageInfo]
            localcoord = 320,240
            zoffset = 210
            [Camera]
            boundleft = -350
            boundright = 350
            tension = 45
            [PlayerInfo]
            p1startx = -60
            p2startx = 60
            """);
        var m = (setup with { Player1 = fighter, Stage = stage }).Load(game).Start(783);
        var opening = Next(m);
        var held = Next(m);
        Check(held, true);
        var branch = m.CaptureSnapshot().Restore();
        m.AdvanceCameraPresentation(1, false);
        Check(Next(m), true);
        Check(Next(m), false);
        Check(Next(branch), true);
        Check(Next(branch), false);
        Console.WriteLine("PASS CameraFreeze preserves camera position and scale without stopping fighters or the round clock");

        static CombatFrame Next(FightingMatch m) => m.Step(new(m.NextFrame, default, default));
        void Check(CombatFrame frame, bool freeze)
        {
            if (frame.Player1.Position.X != -220 || frame.Time >= opening.Time ||
                frame.Player1.DebugClipboard is not [var flag] || flag != (freeze ? "1" : "0") ||
                (frame.DrawCamera == opening.DrawCamera) != freeze)
                throw new InvalidOperationException($"CameraFreeze at {frame.Tick}: expected frozen={freeze}, opening {opening.DrawCamera}, actual {frame.DrawCamera}, x {frame.Player1.Position.X}.");
        }
    }

    internal static void CheckVerticalOpening(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/stage-camera-y.def";
        const string stage = "stages/stage-camera-y.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = stage-camera-y.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/stage-camera-y.zss"), """
            [StateDef -4]
            DisplayToClipboard {
                text: "%.0f %.0f";
                params: CameraPos Y, ScreenPos Y;
            }
            """);
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Vertical Camera
            [Camera]
            boundleft = -30
            boundright = 30
            boundhigh = -240
            boundlow = 0
            tensionhigh = 120
            tensionlow = 0
            [PlayerInfo]
            p1startx = -70
            p2startx = 70
            [StageInfo]
            localcoord = 320, 240
            zoffset = 200
            """);
        var match = (original with { Stage = stage, Player1 = probe }).Load(game).StartLive(783);
        var opening = match.StepIntro();
        var saved = match.Fork();
        var next = match.StepIntro();
        var restored = saved.StepIntro();

        // Pinned Go 81c6da71, official Interactive Training Stage with both players grounded.
        Check(opening, "0 0", -120);
        Check(next, "-120 320", 0);
        Check(restored, "-120 320", 0);
        Check(match.StepIntro(), "0 200", 0);
        Console.WriteLine("PASS scripted camera readings retain the preceding presentation frame through opening and fork");

        const string zoomStage = "stages/stage-camera-y-zoom.def";
        const string zoomConfig = "reference/vertical-zoom.ini";
        string originalStage = File.ReadAllText(Path.Combine(game, stage));
        File.WriteAllText(Path.Combine(game, zoomStage), originalStage
            .Replace("tensionlow = 0", "tensionlow = 0\nzoomout = 0.75")
            .Replace("p2startx = 70", "p2startx = 70\np2starty = -450"));
        string config = File.ReadAllText(Path.Combine(game, original.Config!));
        File.WriteAllText(Path.Combine(game, zoomConfig), config.Replace("ZoomActive = 0", "ZoomActive = 1"));
        var zoomed = (original with { Stage = zoomStage, Config = zoomConfig }).Load(game).StartLive(783).StepIntro();
        if (Math.Abs(zoomed.CameraScale - .75f) > .00001f ||
            Math.Abs(zoomed.ViewRight - zoomed.ViewLeft - 320 / .75f) > .0001f)
            throw new Exception($"The vertical extent should reach the authored zoom-out limit. Observed {zoomed.CameraScale}.");
        Console.WriteLine("PASS vertical tension can zoom out the shared horizontal view");

        // In the original fighting view ZoomActive=0 rounds the camera centre
        // but does not turn the stage's authored zoom-out limit into 1.
        if (!config.Contains("ZoomActive = 0", StringComparison.Ordinal))
            throw new Exception("Missing inactive zoom control in the camera fixture.");
        var rounded = (original with { Stage = zoomStage }).Load(game).StartLive(783).StepIntro();
        if (rounded.CameraScale != zoomed.CameraScale ||
            rounded.ViewRight - rounded.ViewLeft != zoomed.ViewRight - zoomed.ViewLeft)
            throw new Exception($"Disabling zoom precision changed tracking. Observed {rounded.CameraScale}.");
        Console.WriteLine("PASS stage zoom limits remain active when ZoomActive is off");

        File.WriteAllText(Path.Combine(game, zoomStage), originalStage
            .Replace("tensionlow = 0", "tensionlow = 0\nzoomout = 0.75"));
        File.AppendAllText(Path.Combine(game, "chars/hit-confirm/stage-camera-y.zss"), """

            if GameTime = 1 {
                PosSet { y: -450; }
                PosFreeze { }
            }
            """);
        var frozen = (original with { Stage = zoomStage, Config = zoomConfig, Player1 = probe }).Load(game).StartLive(783);
        _ = frozen.StepIntro();
        var moved = frozen.StepIntro();
        if (Math.Abs(moved.CameraScale - .9529939f) > .00001f)
            throw new Exception($"PosSet must immediately move the camera target during PosFreeze. Observed {moved.CameraScale}.");
        Console.WriteLine("PASS PosSet moves the vertical camera target during PosFreeze");

        static void Check(CombatFrame frame, string script, float nextY)
        {
            if (frame.Player1.DebugClipboard is not [var line] || line != script || frame.CameraY != nextY)
                throw new Exception($"Expected '{script}' with frame camera {nextY}, got '{frame.Player1.DebugClipboard?.FirstOrDefault()}' with {frame.CameraY}.");
        }
    }

    private static void CheckStageCameraFields(string game, MatchSetup original)
    {
        const string stage = "stages/field-camera.def";
        const string probe = "chars/hit-confirm/field-camera.def";
        const string config = "reference/field-camera.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, original.Config!))
            .Replace("ZoomActive = 0", "ZoomActive = 1"));
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = field-camera.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/field-camera.zss"), """
            [StateDef -4]
            DisplayToClipboard {
                text: "%d";
                params: StageVar(camera.lowestcap);
            }
            """);
        var setup = original with { Stage = stage, Player1 = probe, Config = config };
        foreach (var (cap, expected) in new[] { ("-1", "1"), ("2", "1"), ("1,0", "1"), ("0,1", "0"), ("true", "0"), ("", "0") })
            if (Observe(cap, "bottom").Cap != expected)
                throw new Exception($"lowestcap {cap} must use the first numeric component.");
        var bottom = Observe("1", "bottom").Anchor;
        if (bottom == 0 || bottom != Observe("1", "\"BoTtOm\"").Anchor || Observe("1", "top").Anchor != 0 ||
            Observe("1", "'bottom'").Anchor != 0 || Observe("1", "\" bottom \"").Anchor != 0)
            throw new Exception("Stage camera zoomanchor must remove only paired double quotes.");
        Console.WriteLine("PASS Stage camera DEF numeric cap and quoted bottom correction reach gameplay");

        (string Cap, float Anchor) Observe(string cap, string anchor)
        {
            File.WriteAllText(Path.Combine(game, stage), $"""
                [StageInfo]
                zoffset = 185
                [Camera]
                boundleft = -480
                boundright = 480
                boundhigh = -145
                startzoom = .75
                zoomout = .625
                zoomin = .75
                lowestcap = {cap}
                zoomanchor = {anchor}
                """);
            var battle = new RollbackMatch(setup.Load(game).StartRollback(1729, preMatchTime: 2, connectionTime: 0), 60);
            var frame = battle.Advance(new(0, InputBits.None, InputBits.None)).Combat
                ?? throw new Exception("Missing camera field sample.");
            return (frame.Player1.DebugClipboard!.Single(), frame.CameraZoomAnchorY);
        }
    }

    private static void CheckEmptyStageNumbers(string game, MatchSetup original)
    {
        const string stage = "stages/first-empty.def";
        var setup = original with { Stage = stage };
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            localcoord = 640,480
            autoturn = ,0
            [Camera]
            startzoom = ,0
            zoomout = ,0
            tension = ,2
            tensionvel = ,3
            [PlayerInfo]
            leftbound = ,10
            p1startx = ,20
            [Bound]
            screenright = ,3
            [Shadow]
            intensity = ,127
            xscale = ,4
            offset = ,3
            [Reflection]
            yscale = ,2
            """);
        var def = setup.Load(game);
        var s = def.Stage;
        if (!s.AutoTurn || s.CameraTension != 50 || s.CameraTensionVelocity != 1 ||
            s.LeftBound != -2000 || s.Player1.Position.X != -140 || s.ScreenRight != 30 ||
            s.Shadow.Intensity != 0 || s.Shadow.ScaleX != 1 || s.Shadow.OffsetX != 0 ||
            s.Shadow.OffsetY != 3 || s.Reflection.ScaleY != 1)
            throw new Exception("An empty first stage component must preserve the destination's pre-read value.");
        var match = new RollbackMatch(def.StartRollback(1729, preMatchTime: 2, connectionTime: 0), 60);
        var start = match.Advance(new(0, InputBits.None, InputBits.None)).Combat;
        if (start is null || !float.IsFinite(start.CameraY))
            throw new Exception("An omitted opening zoom must not create a non-finite camera.");
        File.WriteAllText(Path.Combine(game, stage), """
            [StageInfo]
            autoturn = 0,1
            [Camera]
            tension = bad,50
            [Shadow]
            intensity =
            """);
        s = setup.Load(game).Stage;
        if (s.AutoTurn || s.CameraTension != 0 || s.Shadow.Intensity != 128)
            throw new Exception("Present zero/text or a completely empty field cannot be conflated with a comma.");
        Console.WriteLine("PASS Stage DEF omitted scalar, explicit zero, raw presence and preserved tuple component");
    }

    internal static void Run(string game, MatchSetup original)
    {
        CheckEmptyStageNumbers(game, original);
        CheckStageCameraFields(game, original);
        const string probe = "chars/hit-confirm/stage-camera.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = stage-camera.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/stage-camera.zss"), """
            [StateDef -4]
            if RoundNo = 1 && Map(Changed) = 0 {
                Map(LeftBefore) := StageVar(Camera.BoundLeft);
                Map(BackBefore) := StageBackEdgeDist;
                Map(FrontBefore) := StageFrontEdgeDist;
                ModifyStageVar { camera.boundleft: -200; camera.boundright: 200; }
                Map(Changed) := 1;
            }
            if Life = 42 {
                ModifyStageVar { camera.boundright: 100; }
            }
            DisplayToClipboard {
                text: "%.0f %.0f %.0f | %d %d %d %d %.8f";
                params: Map(LeftBefore), Map(BackBefore), Map(FrontBefore), StageVar(Camera.BoundLeft),
                    StageVar(Camera.BoundRight), StageBackEdgeDist, StageFrontEdgeDist, CameraPos X + 0.0;
            }
            """);

        // Pinned Go 81c6da71 sampled on Interactive Training Stage and a 640-wide sibling.
        Check(320, 240, "-30 143 283 | -200 200 313 453 0.00000000", "-30 143 283 | -200 100 313 353 0.00000000");
        Check(640, 480, "-15 178 248 | -200 200 363 433 0.00000000", "-15 178 248 | -200 100 363 333 0.00000000");
        Console.WriteLine("PASS ModifyStageVar updates camera limits in the same script, scales coordinates and preserves isolated forks");
        CheckBoundTargetVelocity(game, original);
        CheckStageBaseScaleBoundaries(game, original);
        CheckCameraTrackingReset(game, original);
        CheckPhysicalStartZoom(game, original);
        CheckScriptedViews(game, original);

        void Check(int width, int height, string expected, string expectedFork)
        {
            string stage = $"stages/stage-camera-{width}.def";
            File.WriteAllText(Path.Combine(game, stage), $"""
                [Info]
                name = Stage Camera {width}
                [Camera]
                boundleft = -30
                boundright = 30
                zoomout = .75
                [Bound]
                screenleft = 30
                screenright = 30
                [PlayerInfo]
                p1startx = -70
                p2startx = 70
                [StageInfo]
                localcoord = {width}, {height}
                """);
            var definition = (original with
            {
                Stage = stage, Player1 = probe, RoundTimeTicks = 24, MatchWins = 2, MaxDraws = 2,
            }).Load(game);
            var match = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
            var first = match.Advance(new(0, InputBits.None, InputBits.None)).Combat;
            var fork = match.Fork();
            var restored = fork.Advance(new(1, InputBits.None, InputBits.None)).Combat;
            if (first?.Player1.DebugClipboard is not [var firstRow] || firstRow != expected ||
                restored?.Player1.DebugClipboard is not [var restoredRow] || restoredRow != expected)
                throw new Exception($"Incorrect {width}-wide StageVar or stage edge values: {first?.Player1.DebugClipboard?.FirstOrDefault()} then {restored?.Player1.DebugClipboard?.FirstOrDefault()}.");
            fork.Match.SetDebugLife(42, 1);
            var changed = fork.Advance(new(2, InputBits.None, InputBits.None)).Combat;
            var originalFrame = match.Advance(new(1, InputBits.None, InputBits.None)).Combat;
            if (changed?.Player1.DebugClipboard is not [var changedRow] || changedRow != expectedFork ||
                originalFrame?.Player1.DebugClipboard is not [var originalRow] || originalRow != expected)
                throw new Exception($"A forked stage camera edit must only change that branch's right boundary: {changed?.Player1.DebugClipboard?.FirstOrDefault()}.");

            for (int tick = 2; tick < 300; tick++)
            {
                var current = match.Advance(new(tick, InputBits.None, InputBits.None) { RoundSkipRequested = true }).Combat;
                if (current is not { Round.Number: 2 }) continue;
                if (current.Player1.DebugClipboard is not [var newRound] || newRound != expected)
                    throw new Exception($"A new round must retain the modified stage limits: {current.Player1.DebugClipboard?.FirstOrDefault()}.");
                return;
            }
            throw new Exception("The stage camera fixture did not reach the second round.");
        }
    }

    private static void CheckPhysicalStartZoom(string game, MatchSetup setup)
    {
        const string config = "reference/physical-startzoom.ini";
        File.WriteAllText(Path.Combine(game, config), File.ReadAllText(Path.Combine(game, setup.Config!))
            .Replace("ZoomActive = 0", "ZoomActive = 1"));
        // Fixed camera.go + system.go: Init sets physical zoom. A delayed approach must
        // see the previous zoom divided by topscale on the very first fighting tick.
        Check("unit", "1", "", 1);
        Check("implicit", "1.5", "", 1.125f);
        Check("explicit", "1.5", "startzoom = 0.875", 1.125f);
        Check("matched", "1.5", "startzoom = 1.5", 1.5f);
        Console.WriteLine("PASS physical opening zoom, delayed approach, frame-one restore and unit-scale control");

        void Check(string tag, string scale, string start, float expected)
        {
            string stage = $"stages/physical-startzoom-{tag}.def";
            File.WriteAllText(Path.Combine(game, stage), $"""
                [Info]
                name = Physical opening zoom
                ikemenversion = 1.0.0
                [Camera]
                boundleft = -240
                boundright = 240
                boundhigh = -190
                verticalfollow = 0.5
                tension = 50
                {start}
                zoomout = 0.75
                zoomin = 1.25
                zoomindelay = 2
                zoominspeed = 0.25
                zoomoutspeed = 0.25
                autocenter = 1
                [PlayerInfo]
                p1startx = -52
                p2startx = 52
                leftbound = -325
                rightbound = 325
                [Bound]
                screenleft = 15
                screenright = 15
                [StageInfo]
                localcoord = 320,240
                zoffset = 210
                [Scaling]
                topz = 0
                botz = 100
                topscale = {scale}
                botscale = {scale}
                """);
            var match = (setup with { Stage = stage, Config = config }).Load(game).StartLive(783);
            var first = match.StepIntro();
            var saved = match.CaptureSnapshot();
            var second = match.StepIntro();
            var replayed = saved.Restore().StepIntro();
            if (first.CameraScale != expected || second.CameraScale != expected || replayed.CameraScale != expected)
                throw new Exception($"Opening zoom {tag}: expected {expected}, got " +
                    $"{first.CameraScale}/{second.CameraScale}/{replayed.CameraScale}.");
        }
    }

    private static void CheckCameraTrackingReset(string game, MatchSetup setup)
    {
        const string stage = "stages/tracking-reset.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Tracking reset
            ikemenversion = 1.0.0
            [Camera]
            boundleft = -240
            boundright = 240
            boundhigh = -190
            verticalfollow = 0.5
            tension = 50
            [PlayerInfo]
            p1startx = -52
            p2startx = 52
            leftbound = -325
            rightbound = 325
            [StageInfo]
            localcoord = 320,240
            zoffset = 210
            autoturn = 0
            [Scaling]
            topz = 0
            botz = 100
            topscale = 1
            botscale = 1
            """);
        const string fighter = "chars/hit-confirm/tracking-reset.def";
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = tracking-reset.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/tracking-reset.zss"), """
            [StateDef -4]
            PlayerPush { value: 0; }
            ScreenBound { value: 0; stagebound: 1; movecamera: 1, 1; }
            if GameTime = 0 && PlayerNo = 1 { Camera { view: Free; pos: -210, -30; } }
            if GameTime >= 1 {
                PosSet { x: ifElse(playerNo = 1, -300, -230) - CameraPos X; y: ifElse(playerNo = 1, -110, -70); }
            }
            if GameTime = 1 && PlayerNo = 1 {
                ModifyStageVar { camera.startzoom: 0.875; scaling.topscale: 2; scaling.botscale: 2; }
                Camera { view: Fighting; }
            }
            DisplayToClipboard { text: "%.2f"; params: CameraZoom; }
            """);
        // Go copies the untracked stage camera but not the old physical scale.
        // Both characters stand on the left: the right boundary starts at zero.
        var m = (setup with { Player1 = fighter, Player2 = fighter, Stage = stage }).Load(game).StartLive(783);
        var opening = m.StepIntro();
        var fork = m.CaptureSnapshot().Restore();
        if (opening.DrawCamera.X != -210 || opening.CameraY != -30)
            throw new Exception($"Unexpected tracking reset fixture {opening.DrawCamera}");
        foreach (var match in new[] { m, fork })
        {
            var changed = match.StepIntro();
            var next = match.StepIntro();
            if (changed.Player1.DebugClipboard is not ["1.00"] || changed.Player2.DebugClipboard is not ["1.00"]
                || changed.CameraScale != 2 || changed.DrawCamera.X != -201.25f || changed.CameraY != -26.524717f
                || next.Player1.DebugClipboard is not ["2.00"] || next.Player2.DebugClipboard is not ["2.00"]
                || next.CameraY != -34.25678f)
                throw new Exception($"Camera state after ModifyStageVar: {changed.DrawCamera} / {next.DrawCamera}; " +
                    $"{changed.Player1.DebugClipboard?.FirstOrDefault()} / {next.Player1.DebugClipboard?.FirstOrDefault()}");
        }
        Console.WriteLine("PASS copied stage camera resets tracking and retains physical zoom through the script pass");
    }

    private static void CheckStageBaseScaleBoundaries(string game, MatchSetup setup)
    {
        const string fighter = "chars/hit-confirm/base-scale-boundaries.def";
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = base-scale-boundaries.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/base-scale-boundaries.zss"), """
            [StateDef -4]
            ScreenBound { value: 1; movecamera: 0, 0; }
            DisplayToClipboard {
                text: "%.0f %.0f %d %d";
                params: ScreenPos X, ScreenPos Y, FrontEdgeDist, BackEdgeDist;
            }
            if Map(BoundaryPhase) = 1 {
                PosSet { x: ifelse(PlayerNo = 1, -155, 155); }
            }
            Map(BoundaryPhase) := Map(BoundaryPhase) + 1;
            """);

        // Go Camera.setScreenPos divides by physical scale before System.action adds the insets.
        Check(1, "140 0 168 132", "180 0 172 128", "140 200 168 132", "180 200 172 128",
            -152, 148, "8 200 300 0", "308 200 300 0");
        Check(2, "140 0 168 132", "180 0 172 128", "60 100 88 52", "100 100 92 48",
            -72, 68, "8 100 140 0", "148 100 140 0");
        Console.WriteLine("PASS physical stage base scale sets screen coordinates, edge distances and both fighter clamps");

        void Check(int baseScale, string initialLeft, string initialRight, string settledLeft, string settledRight,
            float min, float max, string clampedLeft, string clampedRight)
        {
            string stage = $"stages/base-scale-boundaries-{baseScale}.def";
            File.WriteAllText(Path.Combine(game, stage), $"""
                [Info]
                name = Stage Base Scale Boundaries
                ikemenversion = 1.0.0
                [Camera]
                boundleft = 0
                boundright = 0
                [PlayerInfo]
                p1startx = -20
                p2startx = 20
                leftbound = -320
                rightbound = 320
                [Bound]
                screenleft = 8
                screenright = 12
                [StageInfo]
                localcoord = 320,240
                zoffset = 200
                [Scaling]
                topz = 0
                botz = 100
                topscale = {baseScale}
                botscale = {baseScale}
                """);
            var match = (setup with { Player1 = fighter, Player2 = fighter, Stage = stage }).Load(game).StartLive(783);
            CheckRows(Advance(), initialLeft, initialRight);
            var moved = Advance();
            CheckRows(moved, settledLeft, settledRight);
            if (moved.Player1.Position.X != min || moved.Player2.Position.X != max)
                throw new Exception($"Base scale {baseScale} must clamp to {min}, {max}, observed {moved.Player1.Position.X}, {moved.Player2.Position.X}.");
            if (moved.ViewLeft != -160 || moved.ViewRight != 160 || moved.CameraScale != baseScale)
                throw new Exception($"Base scale {baseScale} changed tracking or failed to update physical zoom.");
            CheckRows(Advance(), clampedLeft, clampedRight);

            CombatFrame Advance() => match.IntroPending ? match.StepIntro() : match.Step(new(match.NextFrame, default, default));

            void CheckRows(CombatFrame frame, string left, string right)
            {
                if (frame.Player1.DebugClipboard is not [var p1] || p1 != left ||
                    frame.Player2.DebugClipboard is not [var p2] || p2 != right)
                    throw new Exception($"Base scale {baseScale} expected '{left}' / '{right}', observed " +
                        $"'{frame.Player1.DebugClipboard?.FirstOrDefault()}' / '{frame.Player2.DebugClipboard?.FirstOrDefault()}'.");
            }
        }
    }

    private static void CheckScriptedViews(string game, MatchSetup setup)
    {
        const string fighter = "chars/hit-confirm/scripted-camera.def";
        const string stage = "stages/scripted-camera.def";
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = scripted-camera.zss\nst6 = scripted-camera.cns"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/scripted-camera.cns"), """
            [Statedef -3]
            [State -3, change only x using CNS]
            type = Camera
            trigger1 = PlayerNo = 1 && RoundState = 2 && Map(CameraPhase) = 2
            pos = 220
            """);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/scripted-camera.zss"), """
            [StateDef -4]
            if RoundState = 2 && PlayerNo = 1 {
                if Map(CameraPhase) = 0 {
                    Camera { pos: 200, -10; view: Free; }
                }
                if Map(CameraPhase) = 2 {
                    Camera { pos: 220, 0; }
                }
                if Map(CameraPhase) = 3 {
                    Camera { view: Follow; followid: (P2, ID); pos: 900, 900; }
                }
                if Map(CameraPhase) = 4 {
                    Camera { followid: (P2, ID); }
                }
                if Map(CameraPhase) = 5 {
                    Camera { followid: -1; }
                }
                if Map(CameraPhase) = 6 {
                    Camera { view: Fighting; pos: 900, 900; }
                }
                DisplayToClipboard {
                    text: "%.0f %.0f %.0f";
                    params: CameraPos X, CameraPos Y, ScreenPos X;
                }
                Map(CameraPhase) := Map(CameraPhase) + 1;
            }
            if RoundState = 2 && PlayerNo = 2 && Life = 42 {
                PosSet { x: 40 - CameraPos X; y: -40; }
            }
            """);
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Scripted Views
            [Camera]
            boundleft = -320
            boundright = 320
            boundhigh = -200
            boundlow = 0
            verticalfollow = 0.5
            [PlayerInfo]
            p1startx = -20
            p2startx = 20
            [StageInfo]
            localcoord = 320,240
            zoffset = 200
            """);

        var match = (setup with { Player1 = fighter, Player2 = fighter, Stage = stage }).Load(game).Start(783);
        var free = Advance(match);
        Check(free, 200, -10, "200 -10 140");
        if (free.Player1.Position.X != -20)
            throw new Exception("Free view must not constrain the player to its screen bounds.");
        Check(Advance(match), 220, -10, "200 -10 -60");
        Check(Advance(match), 220, 0, "220 0 -80");
        // Switching to Follow immediately clamps P1 against the previous screen's left edge.
        Check(Advance(match), 75, 0, "900 900 -80");
        Check(Advance(match), 20, 0, "75 0 160");

        // Change the followed actor only on the fork. A retained follow pointer must
        // track that branch's actor even if the script sets a missing ID.
        var fork = match.Fork();
        fork.SetDebugLife(42, 2);
        Check(Advance(fork), 40, -20, "20 0 215");
        Check(Advance(match), 20, 0, "20 0 215");
        Check(Advance(match), 20, 0, "900 900 215");
        Console.WriteLine("PASS Camera uses immediate script position, cached screen position and isolated Free/Follow/Fighting views");

        static CombatFrame Advance(FightingMatch current) => current.Step(new(current.NextFrame, default, default));

        static void Check(CombatFrame frame, float x, float y, string clipboard)
        {
            float center = (frame.ViewLeft + frame.ViewRight) / 2;
            if (center != x || frame.CameraY != y || frame.Player1.DebugClipboard is not [var row] || row != clipboard)
                throw new Exception($"Expected camera ({x}, {y}) with '{clipboard}', observed " +
                    $"({center}, {frame.CameraY}) with '{frame.Player1.DebugClipboard?.FirstOrDefault()}'.");
        }
    }

    private static void CheckBoundTargetVelocity(string game, MatchSetup setup)
    {
        const string stage = "stages/bound-camera.def";
        const string fighter = "chars/hit-confirm/bound-camera.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Camera]
            boundleft = -320
            boundright = 320
            tension = 50
            [PlayerInfo]
            p1startx = -14
            p2startx = 14
            [StageInfo]
            localcoord = 320,240
            """);
        File.WriteAllText(Path.Combine(game, fighter), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = bound-camera.cns"));

        CombatFrame stationary = BindTarget(0);
        CombatFrame moving = BindTarget(7);
        if (moving.Player2.Position != stationary.Player2.Position || moving.Player2.Velocity == stationary.Player2.Velocity)
            throw new Exception("The probe must give the bound target different velocities at the same position.");
        if (moving.ViewLeft != stationary.ViewLeft || moving.ViewRight != stationary.ViewRight)
            throw new Exception($"A bound target's release velocity must not steer the camera: {stationary.ViewLeft} versus {moving.ViewLeft}.");
        Console.WriteLine("PASS a bound target steers the camera with the binder's velocity until release");

        CombatFrame BindTarget(int speed)
        {
            File.WriteAllText(Path.Combine(game, "chars/hit-confirm/bound-camera.cns"), $"""
                [Statedef -3]
                [State -3, begin the throw]
                type = ChangeState
                trigger1 = PlayerNo = 1 && RoundState = 2 && StateNo = 0
                value = 1800

                [Statedef 1800]
                type = S
                movetype = A
                physics = N
                anim = 200
                ctrl = 0
                [State 1800, catch the target]
                type = HitDef
                trigger1 = Time = 2
                attr = S, NT
                hitflag = M
                damage = 1, 0
                pausetime = 0, 0
                p2stateno = 1810
                [State 1800, anchor the target]
                type = TargetBind
                trigger1 = NumTarget > 0 && Time = 5
                time = 2
                pos = 170, 0

                [Statedef 1810]
                type = S
                movetype = H
                physics = N
                anim = 0
                ctrl = 0
                [State 1810, set launch speed while bound]
                type = VelSet
                trigger1 = GetHitVar(isbound)
                x = {speed} * Facing
                """);
            var match = (setup with { Player1 = fighter, Player2 = fighter, Stage = stage }).Load(game).Start(783);
            var states = new List<string>();
            for (int frame = 0; frame < 12; frame++)
            {
                var result = match.Step(new(frame, InputBits.None, InputBits.None));
                if (result.Player2.TargetBinding is not null) return result;
                states.Add($"{result.Player1.State}/{result.Player1.StateTime}:{result.Player2.State}");
            }
            throw new Exception("The camera fixture did not produce a bound target: " + string.Join(", ", states));
        }
    }
}
