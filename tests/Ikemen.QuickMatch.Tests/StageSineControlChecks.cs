using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class StageSineControlChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        CheckLinkedAdditionOrder(game, original);
        const string stage = "stages/bg-sine-ctrl.def";
        const string actor = "chars/hit-confirm/bg-sine-ctrl.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Background oscillation
            attachedchar = chars/hit-confirm/bg-sine-ctrl.def
            [StageInfo]
            hires = 1
            localcoord = 320,240
            [BG Independent]
            type = normal
            spriteno = 0,0
            id = 66
            velocity = 1,-1
            sin.x = 4,4,90
            [BG Linked]
            type = normal
            spriteno = 0,0
            id = 67
            positionlink = 1
            velocity = 0,0
            sin.y = 2,4,0
            [BGCtrlDef Waves]
            ctrlid = 66
            [BGCtrl Horizontal]
            type = SinX
            time = 2,2,6
            value = 8,4,-1
            sctrlid = 71
            [BGCtrl Vertical]
            type = SinY
            time = 3
            value = 6,4,1
            [BGCtrl Stop phase]
            type = Enable
            time = 5
            value = 0
            [BGCtrl Resume phase]
            type = Enable
            time = 6
            value = 1
            [BGCtrl Fractional radius truncates to zero in v0]
            type = SinX
            time = 11
            value = 0.75,4,1
            """);
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = bg-sine-ctrl.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/bg-sine-ctrl.zss"), """
            [StateDef -4]
            if StageTime = 7 {
                ModifyBGCtrl { id: 71; value: 7,8,2; }
                if (Player(1), Life) != 42 {
                    ModifyBGCtrl { id: 71; x: 12; }
                }
            }
            DisplayToClipboard {
                text: "%d|%.1f:%.1f";
                params: StageTime, StageBGVar(66,0,pos.x), StageBGVar(66,0,pos.y);
            }
            """);
        var setup = (original with { Stage = stage }).Load(game);
        var match = new RollbackMatch(setup.StartRollback(783, 0, 0), 60);
        Check(match, 0, 4, 0);
        Check(match, 1, 0, 0);
        Check(match, 2, -8, 0);
        Check(match, 3, 0, 6);
        Check(match, 4, 8, 0);
        Check(match, 5, 0, -6);
        Check(match, 6, 0, -6);
        var fork = match.Fork();
        fork.Match.SetDebugLife(42, 1);
        Check(fork, 7, -8, 0);
        Check(fork, 8, 8, 6);  // v[0] is not the floating-point radius
        Check(match, 7, -8, 0);
        Check(match, 8, 12, 6);
        Check(match, 9, 8.485281f, 0);
        Check(match, 10, 0, -6);
        Check(match, 11, 0, 0);
        Check(match, 12, 0, 6);
        Console.WriteLine("PASS SinX/Y phase, linked offsets, disabled sampling, script edits and rollback");

        static void Check(RollbackMatch match, int tick, float x, float y)
        {
            var sample = match.Advance(new(tick, InputBits.None, InputBits.None)).Combat;
            float linkedY = (tick % 4) switch { 1 => 2, 3 => -2, _ => 0 };
            string expected = $"{tick}|{tick + 1}.0:-{tick + 1}.0";
            if (sample?.FindPlayer(9)?.DebugClipboard is not [var row] || row != expected ||
                sample?.StageBackgroundLayers is not { } layers ||
                layers[0].LinearOffset != new StageBackgroundPoint(tick + 1, -tick - 1) ||
                layers[0].Enabled != (tick != 5) || !Near(layers[0].SineOffset, x, y) ||
                layers[1].LinearOffset != new StageBackgroundPoint(0, 0) ||
                !Near(layers[1].SineOffset, x / 2, linkedY + y / 2))
                throw new Exception($"SinX/Y tick {tick}: expected {expected} + ({x},{y}); got " +
                    $"{sample?.FindPlayer(9)?.DebugClipboard?.FirstOrDefault()} / " +
                    $"{sample?.StageBackgroundLayers?[0]} / {sample?.StageBackgroundLayers?[1]}.");
        }

        static bool Near(StageBackgroundPoint? sample, float x, float y) =>
            sample is { } point && MathF.Abs(point.X - x) < .0001f && MathF.Abs(point.Y - y) < .0001f;
    }

    private static void CheckLinkedAdditionOrder(string game, MatchSetup original)
    {
        const string stage = "stages/bg-linked-order.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Ordered stage sine motion
            [StageInfo]
            localcoord = 320,240
            zoffset = 210
            zoffsetlink = 67
            [BG Parent]
            type = normal
            spriteno = 0,0
            id = 66
            [BG Child]
            type = normal
            spriteno = 0,0
            id = 67
            positionlink = 1
            velocity = 1.75,-1.25
            [BGCtrlDef Parent]
            ctrlid = 66
            [BGCtrl Parent X]
            type = SinX
            time = 0
            value = 9,7,1
            [BGCtrl Parent Y]
            type = SinY
            time = 0
            value = 6,7,4
            [BGCtrlDef Child]
            ctrlid = 67
            [BGCtrl Child X]
            type = SinX
            time = 0
            value = 5,9,3
            [BGCtrl Child Y]
            type = SinY
            time = 0
            value = 11,13,3
            """);
        var setup = (original with { Stage = stage }).Load(game);
        var match = new RollbackMatch(setup.StartRollback(783, 0, 0), 60);
        // Stage.action adds the parent's sine to the already sampled local offset.
        // Adding both waves before adding the linear term yields 7.066496 instead.
        Check(match, 0, 7.0664954f);
        var fork = match.Fork();
        Check(match, 1, 1.9356108f);
        Check(fork, 1, 1.9356108f);
        Console.WriteLine("PASS linked sine movement preserves float32 ordering in ZOffsetLink and rollback");

        static void Check(RollbackMatch simulation, int tick, float expected)
        {
            var frame = simulation.Advance(new(tick, InputBits.None, InputBits.None)).Combat;
            if (frame?.CameraOffset.Y != expected || frame.StageBackgroundLayers is not { } layers ||
                layers[1].LinearOffset != new StageBackgroundPoint((tick + 1) * 1.75f, (tick + 1) * -1.25f))
                throw new Exception($"Linked sine ground Y at {tick}: expected {expected}, saw {frame?.CameraOffset.Y}.");
        }
    }
}
