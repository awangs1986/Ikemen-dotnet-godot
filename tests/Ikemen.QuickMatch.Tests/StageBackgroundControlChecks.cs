using Ikemen.Core;
using Ikemen.Core.Combat;
using Ikemen.Core.Netplay;

internal static class StageBackgroundControlChecks
{
    internal static void Run(string game, MatchSetup original)
    {
        const string stage = "stages/stage-enable.def";
        const string actor = "chars/hit-confirm/stage-enable.def";
        File.WriteAllText(Path.Combine(game, stage), """
            [Info]
            name = Background Enable Probe
            attachedchar = chars/hit-confirm/stage-enable.def
            [BG Left Reflection]
            type = anim
            actionno = 0
            id = 201
            [BG Right Reflection]
            type = anim
            actionno = 0
            id = 202
            [BG Video]
            type = video
            path = gate-video.webm
            layerno = 1
            id = 203
            start = -64, 12
            [Begin Action 0]
            0,0, 0,0, 1
            0,1, 0,0, 1
            [BGCtrlDef Left]
            ctrlid = 201
            looptime = -1
            [BGCtrl Left]
            type = Enable
            time = 0, 99
            value = 1
            sctrlid = 301
            [BGCtrlDef Right]
            ctrlid = 202
            [BGCtrl Right]
            type = Enable
            time = 0, 99
            value = 1
            sctrlid = 302
            [BGCtrlDef Video]
            ctrlid = 203
            [BGCtrl Hide Video]
            type = Visible
            time = 0
            value = 0
            [BGCtrl Show Video]
            type = Visible
            time = 2
            value = 1
            [BGCtrl Disable Video]
            type = Enable
            time = 1
            value = 0
            [BGCtrl Enable Video]
            type = Enable
            time = 3
            value = 1
            """);
        File.WriteAllBytes(Path.Combine(game, "stages/gate-video.webm"), [17]);
        if (ScreenpackBackground.LoadStage(game, stage)?.StageVideos is not
            [{ Placement: { StageLayerIndex: 2, Id: 203, Layer: 1, Start: { X: -64, Y: 12 } },
                Media.Path: "stages/gate-video.webm" }])
            throw new Exception("A stage with no sprite archive must preserve its resolved video and placement.");
        File.WriteAllText(Path.Combine(game, actor), File.ReadAllText(Path.Combine(game, original.Player1))
            .Replace("st4 = round.cns", "st4 = round.cns\nst5 = stage-enable.zss"));
        File.WriteAllText(Path.Combine(game, "chars/hit-confirm/stage-enable.zss"), """
            [StateDef -4]
            Map(ProbeTick) := Map(ProbeTick) + 1;
            if Map(ProbeTick) = 1 { ModifyBGCtrl { ID: 301; value: 0; } }
            if Map(ProbeTick) = 2 { ModifyBGCtrl { ID: 301; value: 1; } }
            if (Player(1), Life) = 42 { ModifyBGCtrl { ID: 301; value: 0; } }
            """);
        var definition = (original with { Stage = stage }).Load(game);
        if (definition.StageAttachments is not [{ Slot: 9, CompileDiagnostic: null }])
            throw new Exception($"The background Enable probe did not compile: {definition.StageAttachments.Single().CompileDiagnostic?.Message}.");
        var match = new RollbackMatch(definition.StartRollback(783, 0, 0), 60);
        var first = match.Advance(new(0, InputBits.None, InputBits.None)).Combat;
        var fork = match.Fork();
        var next = match.Advance(new(1, InputBits.None, InputBits.None)).Combat;
        fork.Match.SetDebugLife(42, 1);
        var replayed = fork.Advance(new(1, InputBits.None, InputBits.None)).Combat;
        var stillDisabled = fork.Advance(new(2, InputBits.None, InputBits.None)).Combat;
        var resumed = match.Advance(new(2, InputBits.None, InputBits.None)).Combat;
        var videoResumed = match.Advance(new(3, InputBits.None, InputBits.None)).Combat;
        Check(first!, enabled: true, leftTicks: 0, rightTicks: 0);
        Check(next!, enabled: false, leftTicks: 0, rightTicks: 1);
        Check(replayed!, enabled: false, leftTicks: 0, rightTicks: 1);
        Check(stillDisabled!, enabled: false, leftTicks: 0, rightTicks: 2);
        Check(resumed!, enabled: true, leftTicks: 1, rightTicks: 2);
        CheckVideo(first!, hidden: true, enabled: true, time: 0);
        CheckVideo(next!, hidden: true, enabled: false, time: 0);
        CheckVideo(stillDisabled!, hidden: false, enabled: false, time: 0);
        CheckVideo(videoResumed!, hidden: false, enabled: true, time: 1);
        Console.WriteLine("PASS ModifyBGCtrl Enable takes effect next stage tick and only pauses the targeted layer's animation");
        Console.WriteLine("PASS stage video resolution, layer placement and snapshot-owned playback follow BGCtrl gates");

        static void Check(CombatFrame frame, bool enabled, int leftTicks, int rightTicks)
        {
            // Read through the same frame payload used by the desktop stage presenter.
            if (frame.StageBackgroundLayers is not { } layers)
                throw new Exception("The stage did not publish the controller state.");
            var left = layers[0];
            var right = layers[1];
            if (left.Enabled != enabled || left.PlaybackTicks != leftTicks || right.Enabled != true || right.PlaybackTicks != rightTicks)
                throw new Exception($"Unexpected Enable state {left} / {right}.");
        }

        static void CheckVideo(CombatFrame frame, bool hidden, bool enabled, int time)
        {
            var video = frame.StageBackgroundLayers![2];
            if ((video.Hidden, video.Enabled, video.PlaybackTicks) != (hidden, enabled, time))
                throw new Exception($"Unexpected stage video state {video}.");
        }
    }
}
