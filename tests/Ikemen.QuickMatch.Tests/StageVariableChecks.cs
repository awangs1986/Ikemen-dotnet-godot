using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class StageVariableChecks
{
    internal static void CheckLocalCoordinates(string game, MatchSetup original)
    {
        const string path = "stages/local-coordinates.def";
        foreach (var (value, width, height) in new (string, int, int)[]
        {
            ("", 320, 240), (",480", 320, 480), ("640,", 640, 240),
            ("640 ,480", 640, 240), (" 640, 480", 640, 480),
            ("640px,480px,999", 640, 480), ("640 ignored, 480", 640, 240),
        })
        {
            File.WriteAllText(Path.Combine(game, path), $"[Info]\nname = Coordinates\n[StageInfo]\nlocalcoord = {value}\n");
            var loaded = (original with { Stage = path }).Load(game).Stage;
            if (loaded.Width != width || loaded.Height != height ||
                loaded.Player1.Position.X != -70 * width / 320 ||
                loaded.RightBound != 1000 * width / 320 || loaded.ScreenLeft != 15 * width / 320)
                throw new Exception($"Invalid stage local coordinates or defaults for '{value}': {loaded.Width},{loaded.Height}.");
        }
        foreach (string value in new[] { "0,480", "640,-1" })
        {
            File.WriteAllText(Path.Combine(game, path), $"[Info]\nname = Invalid coordinates\n[StageInfo]\nlocalcoord = {value}\n");
            try
            {
                _ = (original with { Stage = path }).Load(game);
                throw new Exception($"Accepted nonpositive stage dimensions '{value}'.");
            }
            catch (InvalidDataException error) when (error.Message.Contains("positive stage", StringComparison.Ordinal)) { }
        }
        Console.WriteLine("PASS stage localcoord preserves empty slots, prefix parsing and original tuple cutoff before scaling defaults");
    }

    internal static void CheckLocalizedPlacement(string game, MatchSetup original)
    {
        const string stagePath = "stages/localized-placement.def";
        File.WriteAllText(Path.Combine(game, stagePath), """
            [Info]
            name = Localized Placement
            [StageInfo]
            localcoord = 640,480
            [PlayerInfo]
            p1startx = -110
            p1starty = -10
            p2startx = 160
            leftbound = -800
            rightbound = 850
            [Bound]
            screenleft = 41
            screenright = 43
            [fr.PlayerInfo]
            p1startx = -130
            p1startz = 19
            rightbound = 900
            [fr.PlayerInfo]
            p1startx = -999
            [fr.Bound]
            screenleft = 51
            [es.Bound]
            screenright = 61
            """);
        foreach (var (language, p1x, p1y, p1z, p2x, left, right, screenLeft, screenRight) in
            new (string, int, int, int, int, int, int, int, int)[]
            {
                ("en", -110, -10, 0, 160, -800, 850, 41, 43),
                ("fr-CA", -130, 0, 19, 140, -2000, 900, 51, 30),
                ("es", -110, -10, 0, 160, -800, 850, 30, 61),
                ("ja", -110, -10, 0, 160, -800, 850, 41, 43),
            })
        {
            string config = $"reference/localized-placement-{language}.ini";
            var text = File.ReadAllText(Path.Combine(game, original.Config!));
            // Set the active configuration value without inheriting a duplicate Language key.
            var lines = text.Split('\n').Where(line => !line.TrimStart().StartsWith("Language", StringComparison.OrdinalIgnoreCase));
            File.WriteAllText(Path.Combine(game, config), string.Join('\n', lines)
                .Replace("[Config]", $"[Config]\nLanguage = {language}", StringComparison.OrdinalIgnoreCase));
            var stage = (original with { Stage = stagePath, Config = config }).Load(game).Stage;
            if ((stage.Player1.Position.X, stage.Player1.Position.Y, stage.Player1.Position.Z,
                    stage.Player2.Position.X, stage.LeftBound, stage.RightBound, stage.ScreenLeft, stage.ScreenRight)
                != (p1x, p1y, p1z, p2x, left, right, screenLeft, screenRight))
                throw new Exception($"Stage spawn or bounds do not match the original localized placement for {language}: {stage}");
        }
        Console.WriteLine("PASS localized PlayerInfo and Bound select entire stage groups with independent fallbacks");
    }

    internal static void CheckDepthEdits(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/edit-depth.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = edit-depth.zss"));
        // Suppress the mini-duel's intro position reset between the depth clamp and the forked edit.
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/edit-depth.zss"), """
            [StateDef -4]
            AssertSpecial { flag: nointroreset; }
            if StageTime = 1 {
                ModifyStageVar {
                    playerinfo.topbound: -9.5; playerinfo.botbound: 10.25;
                    scaling.topz: -20; scaling.botz: 20; scaling.topscale: 1; scaling.botscale: 1.5;
                }
                PosSet { z: 26; }
            }
            if StageTime = 3 && Life = 42 {
                ModifyStageVar { playerinfo.topbound: 0; playerinfo.botbound: 0; scaling.topscale: 1.5; }
            }
            DisplayToClipboard {
                text: "%.2f:%.2f:%.2f:%.2f:%.2f:%.2f:%.2f:%.2f:%.2f";
                params: StageVar(playerinfo.topbound), StageVar(playerinfo.botbound), StageVar(scaling.topz),
                    StageVar(scaling.botz), StageVar(scaling.topscale), StageVar(scaling.botscale),
                    Pos Z, TopBoundDist, BotBoundDist;
            }
            """);
        const string stage = "stages/edit-depth.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Editable Depth
            [StageInfo]
            localcoord = 640,480
            zoffset = 400
            [PlayerInfo]
            topbound = -80
            botbound = 80
            """);
        var definition = (original with { Stage = stage, Player1 = probe }).Load(game);
        var main = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
        _ = main.Advance(new(0, InputBits.None, InputBits.None));
        const string active = "-9.50:10.25:-20.00:20.00:1.00:1.50:";
        Check(main, 1, active + "26.00:66.00:14.00", 26, 1.575f);
        var branch = main.Fork();
        Check(main, 2, active + "26.00:35.50:-15.75", 10.25f, 1.378125f);
        Check(branch, 2, active + "26.00:35.50:-15.75", 10.25f, 1.378125f);
        branch.Match.SetDebugLife(42, 1);
        const string flat = "0.00:0.00:-20.00:20.00:1.50:1.50:";
        Check(branch, 3, flat + "10.25:19.75:0.00", 10.25f, 1.5f);
        Check(branch, 4, flat + "10.25:10.25:-10.25", 0, 1.5f);
        Check(main, 3, active + "10.25:19.75:0.00", 10.25f, 1.378125f);
        Console.WriteLine("PASS ModifyStageVar separates live scaling from sampled depth bounds, camera scale and fork history");

        static void Check(RollbackMatch match, int tick, string row, float z, float scale)
        {
            var frame = match.Advance(new(tick, InputBits.None, InputBits.None)).Combat
                ?? throw new Exception("Missing stage depth frame.");
            if (frame.Player1.DebugClipboard is not [var line] || line != row || frame.Player1.Position.Z != z ||
                frame.Player1.DepthProjection is not { } draw || Math.Abs(draw.Scale - scale) > 0.00001f || frame.CameraBaseScale != 1)
                throw new Exception($"Depth tick {tick}: expected {row} z={z} scale={scale}, got " +
                    $"{frame.Player1.DebugClipboard?.FirstOrDefault()} z={frame.Player1.Position.Z} " +
                    $"projection={frame.Player1.DepthProjection} camera={frame.CameraBaseScale}.");
        }
    }

    internal static void CheckStartEdits(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/edit-start.def";
        File.WriteAllText(Path.Combine(game, probe), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = edit-start.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/edit-start.zss"), """
            [StateDef -4]
            if RoundNo = 1 && StageTime = 1 {
                ModifyStageVar {
                    playerinfo.p1startx: -91; playerinfo.p1starty: -12; playerinfo.p1startz: 8;
                    playerinfo.p2startx: 93; playerinfo.p2starty: -6; playerinfo.p2startz: -10;
                    playerinfo.p1facing: -1; playerinfo.p2facing: 1;
                    stageinfo.autoturn: 0; stageinfo.resetbg: 0; stageinfo.zoffsetlink: 66;
                }
            }
            if RoundNo = 1 && StageTime = 2 && Life = 42 {
                ModifyStageVar { stageinfo.resetbg: 1; stageinfo.zoffsetlink: -1; }
            }
            DisplayToClipboard {
                text: "%d:%d:%d:%d:%d:%d:%d:%d:%d:%d:%d";
                params: StageVar(playerinfo.p1startx), StageVar(playerinfo.p1starty), StageVar(playerinfo.p1startz),
                    StageVar(playerinfo.p2startx), StageVar(playerinfo.p2starty), StageVar(playerinfo.p2startz),
                    StageVar(playerinfo.p1facing), StageVar(playerinfo.p2facing), StageVar(stageinfo.resetbg),
                    StageVar(stageinfo.zoffsetlink), StageVar(stageinfo.zoffset);
            }
            """);
        const string stage = "stages/edit-start.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Editable Players
            [StageInfo]
            localcoord = 640,480
            zoffset = 400
            resetbg = 1
            [PlayerInfo]
            p1startx = -140
            p2startx = 140
            topbound = -80
            botbound = 80
            [BG Moving]
            type = normal
            id = 66
            spriteno = 0,0
            start = 0,80
            velocity = 0,2
            """);
        var definition = (original with { Stage = stage, Player1 = probe, RoundTimeTicks = 24, MatchWins = 2, MaxDraws = 2 }).Load(game);
        var match = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
        var first = Frame(match, 0);
        var edited = Frame(match, 1);
        const string live = "-45:-6:4:46:-3:-5:0:0:0:66:200";
        if (edited.Player1.DebugClipboard is not [live] || edited.CameraOffset.Y != 0 ||
            edited.Player1.Position.X != first.Player1.Position.X || edited.Player2.Position.X != first.Player2.Position.X)
            throw new Exception($"Stage start edit must not teleport or retroactively move the camera: {edited.Player1.DebugClipboard?.FirstOrDefault()}");
        var rewind = match.Fork();
        rewind.Match.SetDebugLife(42, 1);
        var off = Frame(rewind, 2);
        var on = Frame(match, 2);
        if (off.Player1.DebugClipboard is not ["-45:-6:4:46:-3:-5:0:0:1:-1:200"] ||
            on.Player1.DebugClipboard is not [live] || off.CameraOffset.Y != 6 || on.CameraOffset.Y != 6 ||
            Frame(rewind, 3).CameraOffset.Y != 0 || Frame(match, 3).CameraOffset.Y != 8)
            throw new Exception($"Ground retarget must affect only the next stage pass, got {off.CameraOffset.Y}/{on.CameraOffset.Y}");
        CheckRound(match, false);
        CheckRound(rewind, true);
        Console.WriteLine("PASS ModifyStageVar raw spawn integers, delayed ground links and independent round reset policies");

        static CombatFrame Frame(RollbackMatch run, int tick) =>
            run.Advance(new(tick, InputBits.None, InputBits.None) { RoundSkipRequested = true }).Combat
                ?? throw new Exception("Missing stage start frame.");
        static void CheckRound(RollbackMatch run, bool rewind)
        {
            for (int tick = 4; tick < 300; tick++)
            {
                var frame = Frame(run, tick);
                if (frame.Round.Number != 2) continue;
                if (frame.Player1.Position.X != -45.5f || frame.Player2.Position.X != 46.5f ||
                    frame.Player1.Facing != -1 || frame.Player2.Facing != 1 || (frame.StageAnimationTicks == 1) != rewind)
                    throw new Exception($"Round 2 spawn: {frame.Player1.Position.X}/{frame.Player2.Position.X}, " +
                        $"facing {frame.Player1.Facing}/{frame.Player2.Facing}, stage ticks {frame.StageAnimationTicks}, rewind {rewind}.");
                return;
            }
            throw new Exception("Edited spawn fixture did not reach round two.");
        }
    }

    internal static void CheckProfile(string game, MatchSetup original)
    {
        const string stage = "stages/stage-query.def";
        const string probe = "chars/hit-confirm/stage-query.def";
        const string high = "chars/hit-confirm/stage-query-hi.def";
        string source = File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = stage-query.zss");
        File.WriteAllText(Path.Combine(game, probe), source);
        File.WriteAllText(Path.Combine(game, high), source.Replace("320,240", "1280,720"));
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = "Stage One"
            displayname = "Visible Stage"
            author = "Team A"
            mugenversion = 1.1
            ikemenversion = 1.0.7
            [StageInfo]
            localcoord = 640,480
            zoffset = 406
            [Camera]
            boundhigh = -81
            boundlow = 21
            verticalfollow = .375
            floortension = 13
            tensionhigh = 19
            tensionlow = 11
            zoomindelay = 7.5
            yscrollspeed = .875
            [PlayerInfo]
            p1startx = -141
            p2startx = 143
            p1facing = 1
            p2facing = -1
            leftbound = -777.5
            [Shadow]
            yscale = .625
            ydelta = .25
            color = 11,22,33
            fade.range = -50,-10
            [Reflection]
            color = 40,50,60
            xshear = -0.375
            yscale = .5
            ydelta = .75
            """);
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/stage-query.zss"), """
            [StateDef -4]
            DisplayToClipboard {
                text: "%d%d%d:%d.%d.%d:%d.%d|%d:%d:%d:%d:%d:%d:%.3f:%.1f|%d:%d:%d:%d:%.2f:%d:%d|%d:%d:%d:%.3f:%.3f:%d:%d:%d:%.2f";
                params: (StageVar(info.name) = "STAGE ONE"), (StageVar(info.displayname) = "visible stage"),
                    (StageVar(info.author) != "Else"), StageVar(info.ikemenversion.major), StageVar(info.ikemenversion.minor),
                    StageVar(info.ikemenversion.patch), StageVar(info.mugenversion.major), StageVar(info.mugenversion.minor),
                    StageVar(camera.boundhigh), StageVar(camera.boundlow), StageVar(camera.floortension),
                    StageVar(camera.tensionhigh), StageVar(camera.tensionlow), StageVar(camera.ytension.enable),
                    StageVar(camera.verticalfollow), StageVar(camera.zoomindelay),
                    StageVar(playerinfo.p1startx), StageVar(playerinfo.p2startx), StageVar(playerinfo.p1facing),
                    StageVar(playerinfo.p2facing), StageVar(playerinfo.leftbound), StageVar(stageinfo.zoffset),
                    StageVar(stageinfo.zoffsetlink), StageVar(shadow.color.r), StageVar(shadow.color.g),
                    StageVar(shadow.color.b), StageVar(shadow.yscale), StageVar(shadow.ydelta),
                    StageVar(shadow.fade.range.begin), StageVar(shadow.fade.range.end),
                    StageVar(reflection.color.b), StageVar(reflection.ydelta);
            }
            if StageVar(reflection.xshear) != -0.375 {
                DisplayToClipboard { text: "reflection.xshear mismatch"; }
            }
            """);
        var definition = (original with { Stage = stage, Player1 = probe, Player2 = high }).Load(game);
        var match = new RollbackMatch(definition.StartRollback(783, preMatchTime: 0, connectionTime: 0), 60);
        var first = match.Advance(new(0, InputBits.None, InputBits.None));
        var second = match.Fork().Advance(new(1, InputBits.None, InputBits.None));
        const string normal = "111:1.0.7:1.1|-40:10:6:9:5:1:0.375:7.5|-70:71:0:0:-388.75:203:-1|11:22:33:0.625:0.625:-5:-25:60:0.75";
        const string scaled = "111:1.0.7:1.1|-162:42:26:38:22:1:0.375:7.5|-282:286:2:-2:-1555.00:812:-1|11:22:33:0.625:0.625:-20:-100:60:0.75";
        foreach (var pass in new[] { first, second })
            if (pass.Combat?.Player1.DebugClipboard is not [normal] || pass.Combat.Player2.DebugClipboard is not [scaled])
                throw new Exception($"StageVar profile: {string.Join(" / ", pass.Combat?.Player1.DebugClipboard ?? [])} " +
                    $"and {string.Join(" / ", pass.Combat?.Player2.DebugClipboard ?? [])}.");
        File.AppendAllText(Path.Combine(game, stage), "\n[BG Ground]\ntype = normal\nid = 91\nspriteno = 0,0\nstart = 0,13.5\n");
        string linked = File.ReadAllText(Path.Combine(game, stage))
            .Replace("zoffset = 406", "zoffset = 406\nzoffsetlink = 91\nyscale = 1.5");
        File.WriteAllText(Path.Combine(game, stage), linked);
        if ((original with { Stage = stage }).Load(game).Stage.GroundLine != 426)
            throw new Exception("Linked ground must include exactly one truncated scaled start, not the per-tick motion.");
        Console.WriteLine("PASS StageVar names, versions, camera, spawn, cast conventions, two caller scales and rollback");
    }

    internal static void Run(string game, MatchSetup original)
    {
        const string probe = "chars/hit-confirm/stage-vars.def";
        const string highResolution = "chars/hit-confirm/stage-vars-hires.def";
        string folder = Path.Combine(game, "chars/hit-confirm");
        string source = File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = stage-vars.zss");
        File.WriteAllText(Path.Combine(game, probe), source);
        File.WriteAllText(Path.Combine(game, highResolution), source.Replace("320,240", "1280,720"));
        File.WriteAllText(Path.Combine(folder, "stage-vars.zss"), """
            [StateDef -4]
            DisplayToClipboard {
                text: "%.8f %.8f %d %d | %d %d %.2f %.2f | %d %d %d %.2f %d %d %d | %d %d %d";
                params: StageVar(StageInfo.XScale), StageVar(StageInfo.YScale), StageVar(StageInfo.ResetBG), StageVar(StageInfo.AutoTurn),
                        StageVar(StageInfo.LocalCoord.X), StageVar(StageInfo.LocalCoord.Y), StageVar(StageInfo.XScale) / 2, StageVar(StageInfo.YScale) / 2,
                        StageVar(Camera.BoundLeft), StageVar(Camera.BoundRight), StageVar(Camera.Tension), StageVar(Camera.TensionVel),
                        StageVar(Camera.AutoCenter), StageVar(Camera.CutHigh), StageVar(Camera.CutLow),
                        (Player(2), StageVar(Camera.BoundLeft)), (Player(2), StageVar(Camera.BoundRight)), (Player(2), StageVar(Camera.Tension));
            }
            """);

        // Captured from the original 81c6da71 gameplay interpreter with 320-wide and 1280-wide fighters.
        Check("attached-stock-values", """
            [Camera]
            boundleft = -30
            boundright = 30
            tension = 50
            cuthigh = 60
            cutlow = 0
            [StageInfo]
            zoffset = 200
            localcoord = 320, 240
            xscale = 1
            yscale = 1
            resetbg = 1
            """, ["1.00000000 1.00000000 1 1", "320 240 0.50 0.50", "-30 30 50 1.00 0 60 0", "-30 30 50"],
                 "-120 120 200 1.00 0 60 0");
        const string scaled = """
            [Camera]
            boundleft = -51
            boundright = 55
            tension = 49
            tensionvel = .625
            autocenter = 1
            cuthigh = 17
            cutlow = 9
            [StageInfo]
            zoffset = 200
            localcoord = 640, 480
            yscale = .625
            resetbg = 0
            autoturn = 0
            hires = 1
            """;
        Check("attached-scaled-values", scaled + "\nxscale = .53",
            ["1.05999994 1.25000000 0 0", "640 480 0.53 0.62", "-25 27 24 0.62 1 17 9", "-25 27 24"],
            "-102 110 98 0.62 1 17 9");
        Check("attached-default-scale", scaled,
            ["1.00000000 1.25000000 0 0", "640 480 0.50 0.62", "-25 27 24 0.62 1 17 9", "-25 27 24"],
            "-102 110 98 0.62 1 17 9");
        Console.WriteLine("PASS StageVar uses authored scale, background reset and the caller's camera units after rollback restoration");

        void Check(string name, string stageSettings, string[] expected, string expectedHighResolutionCamera)
        {
            string stagePath = $"stages/{name}.def";
            File.WriteAllText(Path.Combine(game, stagePath), $"[Info]\nname = {name}\nattachedchar = {probe}\n" + stageSettings);
            var definition = (original with { Player1 = probe, Player2 = highResolution, Stage = stagePath }).Load(game);
            var match = new RollbackMatch(definition.StartRollback(783, preMatchTime: 0, connectionTime: 0), 60);
            var opening = match.Advance(new(0, InputBits.None, InputBits.None));
            var restored = match.Fork();
            var replayed = restored.Advance(new(1, InputBits.None, InputBits.None));
            foreach (var frame in new[] { opening, replayed })
            {
                string line = string.Join(" | ", expected);
                if (frame.Combat?.Player1.DebugClipboard is not [var observed] || observed != line ||
                    frame.Combat.FindPlayer(9)?.DebugClipboard is not [var stageActor] || stageActor != line ||
                    frame.Combat.Player2.DebugClipboard is not [var other] ||
                    other.Split(" | ")[2] != expectedHighResolutionCamera)
                    throw new Exception($"Unexpected {name} StageVar values: {string.Join(" / ", frame.Combat?.Player1.DebugClipboard ?? [])}."
                        + $" High resolution: {string.Join(" / ", frame.Combat?.Player2.DebugClipboard ?? [])}.");
            }
        }
    }
}
