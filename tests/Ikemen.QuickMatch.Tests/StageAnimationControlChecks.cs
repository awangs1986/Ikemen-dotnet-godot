using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class StageAnimationControlChecks
{
    internal static void Run(string game, MatchSetup setup)
    {
        const string stage = "stages/bg-anim-ctrl.def";
        const string actor = "chars/hit-confirm/bg-anim-ctrl.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Stage animation control
            attachedchar = chars/hit-confirm/bg-anim-ctrl.def
            [BG Left]
            type = normal
            spriteno = 0,0
            id = 66
            [BG Right]
            type = normal
            spriteno = 0,0
            id = 67
            [BGCtrlDef Both]
            ctrlid = 66,67
            [BGCtrl From static]
            type = Anim
            time = 0
            value = 100
            [BGCtrlDef Left]
            ctrlid = 66
            [BGCtrl Restart twice]
            type = Anim
            time = 1,2
            value = 101
            sctrlid = 71
            [BGCtrl Disable]
            type = Enable
            time = 2
            value = 0
            [BGCtrl Resume]
            type = Enable
            time = 4
            value = 1
            [BGCtrl Missing]
            type = Anim
            time = 5
            value = 999
            [Begin Action 100]
            0,0,0,0,1
            0,1,0,0,1
            [Begin Action 101]
            1,0,0,0,1
            1,1,0,0,1
            [Begin Action 102]
            2,0,0,0,1
            2,1,0,0,1
            """);
        var backdrop = ScreenpackBackground.LoadStage(game, stage, "en");
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, setup.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = bg-anim-ctrl.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/bg-anim-ctrl.zss"), """
            [Statedef -4]
            if StageTime = 1 && (Player(1), Life) = 42 {
                ModifyBGCtrl { id: 71; value: 102; }
            }
            DisplayToClipboard { text: "%d:%d:%d"; params: StageTime,
                StageBGVar(66,0,actionno), StageBGVar(67,0,actionno); }
            """);
        var definition = (setup with { Stage = stage }).Load(game);
        var session = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
        Check(session, 0, 100);
        var fork = session.Fork();
        fork.Match.SetDebugLife(42, 1);
        foreach (var run in new[] { session, fork })
        {
            Check(run, 1, 101);
            int action = run == fork ? 102 : 101;
            for (int tick = 2; tick <= 5; tick++) Check(run, tick, action);
        }
        Console.WriteLine("PASS BGCtrl Anim loads AIR on static layers, restarts before playback, freezes and branches by sctrlid");

        void Check(RollbackMatch run, int tick, int action)
        {
            var frame = run.Advance(new(tick, default, default)).Combat!;
            string expected = $"{tick}:{action}:100";
            if (frame.FindPlayer(9)?.DebugClipboard is not [var message] || message != expected ||
                frame.StageBackgroundLayers is not { } layers || layers[0].ActionNumber != action ||
                layers[0].AnimationTicks != Math.Max(0, tick - 4) || layers[0].Enabled != (tick is not (2 or 3)) ||
                layers[1].ActionNumber != 100 || layers[1].AnimationTicks != tick)
                throw new Exception($"BGCtrl Anim expected {expected}, got {frame.FindPlayer(9)?.DebugClipboard?.FirstOrDefault()}, " +
                    $"{frame.StageBackgroundLayers?[0]} / {frame.StageBackgroundLayers?[1]}.");
            var cursor = backdrop.CreateAnimation(backdrop.Layers[0] with { ActionNumber = layers[0].ActionNumber })
                ?? throw new Exception("Static stage did not expose the scheduled AIR action to its presenter.");
            for (int step = 0; step < layers[0].AnimationTicks; step++) cursor.Advance();
            if (cursor.Current is not { } sample || sample.Group != action - 100 || sample.Number != (tick == 5 ? 1 : 0))
                throw new Exception($"BGCtrl Anim presenter tick {tick}: {cursor.Current}.");
        }
    }
}
