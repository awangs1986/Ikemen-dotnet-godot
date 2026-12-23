using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class StageMotionControlChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string stage = "stages/bg-motion-ctrl.def";
        const string actor = "chars/hit-confirm/bg-motion-ctrl.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Movement controllers
            attachedchar = chars/hit-confirm/bg-motion-ctrl.def
            [BG Independent]
            type = normal
            spriteno = 0,0
            id = 66
            start = 20,8
            delta = 0.5,0.75
            velocity = 1,2
            [BG Linked]
            type = normal
            spriteno = 0,0
            id = 67
            positionlink = 1
            start = -4,4
            velocity = ,1.5
            [BGCtrlDef Movement]
            ctrlid = 66
            looptime = 4
            [BGCtrl Initial]
            type = PosSet
            time = 0,0,-1
            x = 10
            y = -4
            [BGCtrl Set]
            type = VelSet
            time = 0,3,-1
            x = 2
            sctrlid = 71
            [BGCtrl Nudge]
            type = PosAdd
            time = 1,1
            x = 3
            [BGCtrl Accelerate]
            type = VelAdd
            time = 1,2
            y = -0.5
            sctrlid = 72
            [BGCtrl Disable]
            type = Enable
            time = 1,1,-1
            value = 0
            """);
        var backdrop = ScreenpackBackground.LoadStage(game, stage, "en");
        if (backdrop.Layers is not [_, { Start: { X: 16, Y: 12 }, Velocity: { X: 1, Y: 1.5f }, Delta: { X: .5f, Y: .75f } }])
            throw new Exception("The linked layer must inherit the original start, velocity and delta before playback.");
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = bg-motion-ctrl.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/bg-motion-ctrl.zss"), """
            [StateDef -4]
            if StageTime = 0 {
                ModifyBGCtrl { id: 71; x: 4.5; }
                ModifyBGCtrl { id: 72; time: 2,3,4; y: 1.5; }
            }
            if StageTime = 1 && (Player(1), Life) = 42 {
                ModifyBGCtrl { id: 71; time: 2; x: -2; }
            }
            DisplayToClipboard {
                text: "%d|%.1f:%.1f:%.1f:%.1f|%.1f:%.1f:%.1f:%.1f";
                params: StageTime, StageBGVar(66,0,pos.x), StageBGVar(66,0,pos.y),
                    StageBGVar(66,0,velocity.x), StageBGVar(66,0,velocity.y),
                    StageBGVar(67,0,start.x), StageBGVar(67,0,start.y),
                    StageBGVar(67,0,velocity.x), StageBGVar(67,0,velocity.y);
            }
            """);
        var authored = (original with { Stage = stage }).Load(game);
        var match = new RollbackMatch(authored.StartRollback(783, 0, 0), 60);
        Check(match, 0, "12.0:-2.0:2.0:2.0", new(12, -2));
        var branch = match.Fork();
        branch.Match.SetDebugLife(42, 1);
        Check(branch, 1, "19.5:0.0:4.5:2.0", new(19.5f, 0));
        Check(branch, 2, "17.5:3.5:-2.0:3.5", new(17.5f, 3.5f));
        Check(match, 1, "19.5:0.0:4.5:2.0", new(19.5f, 0));
        Check(match, 2, "24.0:3.5:4.5:3.5", new(24, 3.5f));
        Check(match, 3, "28.5:8.5:4.5:5.0", new(28.5f, 8.5f));
        Check(match, 4, "33.0:13.5:4.5:5.0", new(33, 13.5f));
        Check(match, 5, "40.5:18.5:4.5:5.0", new(40.5f, 18.5f));
        Console.WriteLine("PASS stage motion controllers run before linear integration, respect scheduling and isolate rollback edits");

        static void Check(RollbackMatch match, int tick, string motion, StageBackgroundPoint draw)
        {
            var sample = match.Advance(new(tick, InputBits.None, InputBits.None)).Combat;
            string wanted = $"{tick}|{motion}|16.0:12.0:1.0:1.5";
            if (sample?.FindPlayer(9)?.DebugClipboard is not [var row] || row != wanted ||
                sample?.StageBackgroundLayers is not { } layers || layers[0].LinearOffset != draw ||
                layers[0].Enabled != (tick == 0) || layers[0].PlaybackTicks != 0 || layers.ContainsKey(1))
                throw new Exception($"Motion control tick {tick}: expected {wanted} / {draw}, got " +
                    $"{sample?.FindPlayer(9)?.DebugClipboard?.FirstOrDefault()} / {sample?.StageBackgroundLayers?[0]}.");
        }
    }
}
